using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AemulusModManager.Utilities;

public static class PspIso {
    private const int SectorSize = 2048;
    private const int FirstPathTable = 18;
    private const int PaddingSectors = 150;
    private const ushort FileAttributes = 0x0D55;
    private const ushort FolderAttributes = 0x8D55;

    private sealed class Entry {
        public string Name = "";
        public string Path = "";
        public bool IsFolder;
        public long Size;
        public uint Sector;
        public int Number;
        public Entry? Parent;
        public DateTime Time;
        public List<Entry> Children = new();
    }

    public static void Create(string folder, string isoPath) {
        var root = Read(folder, null);
        var folders = new List<Entry> { root };
        for (var i = 0; i < folders.Count; i++) {
            folders[i].Number = i + 1;
            folders.AddRange(folders[i].Children.Where(child => child.IsFolder));
        }

        var pathTableSize = folders.Sum(entry => 8 + Even(NameOf(entry).Length));
        var pathTableSectors = SectorsOf(pathTableSize);
        var next = (long)FirstPathTable + pathTableSectors * 2;
        foreach (var entry in folders) {
            entry.Size = SectorsOf(BuildFolder(entry).Length) * SectorSize;
            entry.Sector = Take(ref next, entry.Size);
        }
        var files = folders.SelectMany(entry => entry.Children.Where(child => !child.IsFolder)).ToList();
        foreach (var file in files)
            file.Sector = Take(ref next, file.Size);
        next += PaddingSectors;

        BuildProgress.Begin(BuildSteps.Iso, files.Sum(file => file.Size + BuildProgress.FileWork));
        var temporaryPath = $"{isoPath}.new";
        try {
            using (var output = File.Create(temporaryPath)) {
                WriteAt(output, 16, BuildVolume(root, (uint)next, pathTableSize, pathTableSectors));
                WriteAt(output, 17, [255, .. "CD001"u8, 1]);
                WriteAt(output, FirstPathTable, BuildPathTable(folders, false));
                WriteAt(output, FirstPathTable + pathTableSectors, BuildPathTable(folders, true));
                foreach (var entry in folders)
                    WriteAt(output, entry.Sector, BuildFolder(entry));
                foreach (var file in files) {
                    output.Position = file.Sector * (long)SectorSize;
                    using var input = File.OpenRead(file.Path);
                    BuildProgress.CopyTo(input, output);
                    BuildProgress.Add(BuildProgress.FileWork);
                }
                output.SetLength(next * SectorSize);
            }
            File.Move(temporaryPath, isoPath, true);
        }
        finally {
            File.Delete(temporaryPath);
        }
    }

    private static Entry Read(string path, Entry? parent) {
        var entry = new Entry { Name = Path.GetFileName(path), Path = path, Parent = parent, Time = File.GetLastWriteTime(path), IsFolder = Directory.Exists(path) };
        if (entry.IsFolder)
            entry.Children = Directory.GetFileSystemEntries(path).Select(child => Read(child, entry)).OrderBy(child => child.Name, StringComparer.Ordinal).ToList();
        else
            entry.Size = new FileInfo(path).Length;
        if (entry.Size > uint.MaxValue || Encoding.UTF8.GetByteCount(entry.Name) > 190) throw new IOException($"{path} is too big or its name too long");
        return entry;
    }

    private static uint Take(ref long next, long size) {
        var sector = next;
        next += SectorsOf(size);
        return checked((uint)sector);
    }

    private static int SectorsOf(long size) => (int)((size + SectorSize - 1) / SectorSize);

    private static int Even(int length) => length + length % 2;

    private static byte[] NameOf(Entry entry) => entry.Parent == null ? new byte[1] : Encoding.UTF8.GetBytes(entry.Name);

    private static void WriteAt(FileStream output, long sector, byte[] data) {
        output.Position = sector * SectorSize;
        output.Write(data);
    }

    private static byte[] BuildFolder(Entry folder) {
        var data = new List<byte>();
        foreach (var record in folder.Children.Select(child => BuildRecord(child, NameOf(child))).Prepend(BuildRecord(folder.Parent ?? folder, [1])).Prepend(BuildRecord(folder, [0]))) {
            var left = SectorSize - data.Count % SectorSize;
            if (record.Length > left) data.AddRange(new byte[left]);
            data.AddRange(record);
        }
        return data.ToArray();
    }

    private static byte[] BuildRecord(Entry entry, byte[] name) {
        var nameEnd = 33 + name.Length + (name.Length + 1) % 2;
        var record = new byte[nameEnd + 14];
        record[0] = (byte)record.Length;
        WriteBoth(record, 2, entry.Sector);
        WriteBoth(record, 10, (uint)entry.Size);
        var time = entry.Time;
        new[] { time.Year - 1900, time.Month, time.Day, time.Hour, time.Minute, time.Second }.Select(value => (byte)value).ToArray().CopyTo(record, 18);
        record[25] = (byte)(entry.IsFolder ? 2 : 0);
        WriteBoth(record, 28, (ushort)1);
        record[32] = (byte)name.Length;
        name.CopyTo(record, 33);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(nameEnd + 4), entry.IsFolder ? FolderAttributes : FileAttributes);
        "XA"u8.CopyTo(record.AsSpan(nameEnd + 6));
        return record;
    }

    private static byte[] BuildPathTable(List<Entry> folders, bool isBigEndian) {
        var data = new List<byte>();
        foreach (var folder in folders) {
            var name = NameOf(folder);
            var record = new byte[8 + Even(name.Length)];
            record[0] = (byte)name.Length;
            var parent = (ushort)(folder.Parent?.Number ?? 1);
            if (isBigEndian) {
                BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(2), folder.Sector);
                BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(6), parent);
            }
            else {
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(2), folder.Sector);
                BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(6), parent);
            }
            name.CopyTo(record, 8);
            data.AddRange(record);
        }
        return data.ToArray();
    }

    private static byte[] BuildVolume(Entry root, uint sectors, int pathTableSize, int pathTableSectors) {
        var volume = new byte[SectorSize];
        volume.AsSpan(8, 64).Fill((byte)' ');
        volume.AsSpan(190, 623).Fill((byte)' ');
        volume[0] = 1;
        "CD001"u8.CopyTo(volume.AsSpan(1));
        volume[6] = 1;
        WriteText(volume, 8, "PSP GAME");
        WriteText(volume, 40, "PSP GAME");
        WriteBoth(volume, 80, sectors);
        WriteBoth(volume, 120, (ushort)1);
        WriteBoth(volume, 124, (ushort)1);
        WriteBoth(volume, 128, (ushort)SectorSize);
        WriteBoth(volume, 132, (uint)pathTableSize);
        BinaryPrimitives.WriteUInt32LittleEndian(volume.AsSpan(140), FirstPathTable);
        BinaryPrimitives.WriteUInt32BigEndian(volume.AsSpan(148), (uint)(FirstPathTable + pathTableSectors));
        BuildRecord(root, [0]).AsSpan(0, 34).CopyTo(volume.AsSpan(156));
        volume[156] = 34;
        WriteText(volume, 190, "SSX_PSP");
        WriteText(volume, 446, "SSX");
        WriteText(volume, 574, "PSP GAME");
        var time = DateTime.Now.ToString("yyyyMMddHHmmss00");
        foreach (var offset in new[] { 813, 830, 864 })
            WriteText(volume, offset, time);
        WriteText(volume, 847, new string('0', 16));
        volume[881] = 1;
        "CD-XA001"u8.CopyTo(volume.AsSpan(1024));
        return volume;
    }

    private static void WriteText(byte[] data, int offset, string text) => Encoding.ASCII.GetBytes(text).CopyTo(data, offset);

    private static void WriteBoth(byte[] data, int offset, uint value) {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 4), value);
    }

    private static void WriteBoth(byte[] data, int offset, ushort value) {
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(offset + 2), value);
    }
}
