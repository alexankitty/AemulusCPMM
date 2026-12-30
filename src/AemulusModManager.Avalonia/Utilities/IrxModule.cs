using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AemulusModManager.Utilities;

public record IrxLibrary(string Name, int Version, int Functions);

public class IrxModule {
    private const uint ImportMagic = 0x41E00000;
    private const uint ExportMagic = 0x41C00000;
    private const uint ReturnInstruction = 0x03E00008;
    private const int TableHeaderSize = 20;
    private const int FixedExports = 4;

    private static readonly HashSet<string> SystemLibraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "atad", "cdvdfsv", "cdvdman", "deci2api", "dev9", "dmacman", "eesync", "excepman", "heaplib", "intrman", "ioman", "iomanx",
        "libsd", "loadcore", "mcman", "mcserv", "modload", "padman", "ps2ip", "reboot", "secrman", "sifcmd", "sifman", "sio2man",
        "smap", "ssbusc", "stdio", "sysclib", "sysmem", "thbase", "thevent", "thfpool", "thmsgbx", "thsemap", "thvpool", "timrman",
        "usbd", "vblank"
    };

    public string FileName { get; }
    public List<IrxLibrary> Exports { get; } = new();
    public List<string> Imports { get; } = new();
    public List<IrxLibrary> ImportTables { get; } = new();

    private readonly string _text;

    public IrxModule(string path) {
        FileName = Path.GetFileName(path);
        var data = File.ReadAllBytes(path);
        _text = Encoding.Latin1.GetString(data);
        for (var offset = 0; offset + TableHeaderSize <= data.Length; offset += 4) {
            var magic = ReadWord(data, offset);
            if ((magic != ImportMagic && magic != ExportMagic) || ReadWord(data, offset + 4) != 0) continue;
            var name = Encoding.ASCII.GetString(data, offset + 12, 8).TrimEnd('\0');
            if (name.Length == 0 || name.Any(letter => letter < ' ' || letter > '~')) continue;
            if (magic == ExportMagic)
                Exports.Add(new IrxLibrary(name, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 8)), CountFunctions(data, offset + TableHeaderSize)));
            else if (!SystemLibraries.Contains(name)) {
                Imports.Add(name);
                ImportTables.Add(new IrxLibrary(name, BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + 8)), FindLastFunction(data, offset + TableHeaderSize) + 1));
            }
        }
    }

    public bool IsNewerThan(IrxModule other) {
        return Exports.Any(library => other.Exports.Any(old => old.Name == library.Name && (library.Version, library.Functions).CompareTo((old.Version, old.Functions)) > 0));
    }

    public bool SharesLibraryWith(IrxModule other) => Exports.Any(library => other.Exports.Any(old => old.Name == library.Name));

    public bool Mentions(IrxModule other) => other != this && other.Exports.Any(library => !SystemLibraries.Contains(library.Name) && Exports.All(own => own.Name != library.Name) && _text.Contains($"\0{library.Name}\0", StringComparison.Ordinal));

    private static uint ReadWord(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    private static int FindLastFunction(byte[] data, int offset) {
        var last = 0;
        for (; offset + 8 <= data.Length && ReadWord(data, offset) == ReturnInstruction; offset += 8)
            last = Math.Max(last, (int)(ReadWord(data, offset + 4) & 0xFFFF));
        return last;
    }

    private static int CountFunctions(byte[] data, int offset) {
        var count = FixedExports;
        while (offset + count * 4 + 4 <= data.Length && ReadWord(data, offset + count * 4) != 0)
            count++;
        return count;
    }
}
