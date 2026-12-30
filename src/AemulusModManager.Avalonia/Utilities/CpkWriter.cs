using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AemulusModManager.Utilities;

public static class CpkWriter {
    private const int Alignment = 2048;
    private const int SectionHeaderSize = 16;

    private record CpkFile(string Directory, string Name, FileInfo Source, long Position);

    public static void Write(string sourceDir, string cpkPath) {
        var files = new List<CpkFile>();
        long position = 0;
        foreach (var (path, relativePath) in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories)
            .Select(path => (path, Path.GetRelativePath(sourceDir, path).Replace(Path.DirectorySeparatorChar, '/')))
            .OrderBy(file => file.Item2.ToUpperInvariant(), StringComparer.Ordinal)) {
            var source = new FileInfo(path);
            if (source.Length > uint.MaxValue)
                throw new InvalidDataException($"{relativePath} is too large for a CPK.");
            var split = relativePath.LastIndexOf('/');
            files.Add(new CpkFile(split < 0 ? "" : relativePath[..split], relativePath[(split + 1)..], source, position));
            position = Align(position + source.Length);
        }

        var contentSize = position;
        var tocSize = BuildToc(files, 0).Length;
        var contentOffset = Align(Alignment + tocSize);
        var toc = BuildToc(files, contentOffset - Alignment);
        var etoc = BuildEtoc(files);

        BuildProgress.Begin(BuildSteps.Cpk, files.Sum(file => BuildProgress.WorkOf(file.Source)));
        using var output = File.Create(cpkPath);
        output.Write(BuildHeader(files, contentOffset, contentSize, toc.Length, etoc.Length));
        output.Position = Alignment - 6;
        output.Write("(c)CRI"u8);
        output.Write(toc);
        foreach (var file in files) {
            output.Position = contentOffset + file.Position;
            using var input = file.Source.OpenRead();
            BuildProgress.CopyTo(input, output);
            BuildProgress.Add(BuildProgress.FileWork);
        }
        output.SetLength(contentOffset + contentSize);
        output.Position = output.Length;
        output.Write(etoc);
    }

    private static long Align(long value) => (value + Alignment - 1) / Alignment * Alignment;

    private static ulong ToCpkTime(DateTime time) => (ulong)time.Year << 48 | (ulong)time.Month << 40 | (ulong)time.Day << 32 | (ulong)time.Hour << 24 | (ulong)time.Minute << 16 | (ulong)time.Second << 8;

    private static byte[] BuildHeader(List<CpkFile> files, long contentOffset, long contentSize, int tocSize, int etocSize) {
        var dataSize = (ulong)files.Sum(file => file.Source.Length);
        var table = new UtfTable("CpkHeader");
        table.AddColumn("UpdateDateTime", ToCpkTime(DateTime.Now));
        table.AddColumn("FileSize", (ulong)(contentOffset + contentSize + etocSize));
        table.AddColumn("ContentOffset", (ulong)contentOffset);
        table.AddColumn("ContentSize", (ulong)contentSize);
        table.AddColumn("TocOffset", (ulong)Alignment);
        table.AddColumn("TocSize", (ulong)tocSize);
        table.AddEmptyColumn("TocCrc", typeof(uint));
        table.AddColumn("EtocOffset", (ulong)(contentOffset + contentSize));
        table.AddColumn("EtocSize", (ulong)etocSize);
        foreach (var name in new[] { "Itoc", "Gtoc" }) {
            table.AddEmptyColumn($"{name}Offset", typeof(ulong));
            table.AddEmptyColumn($"{name}Size", typeof(ulong));
            table.AddEmptyColumn($"{name}Crc", typeof(uint));
        }
        table.AddColumn("EnabledPackedSize", dataSize);
        table.AddColumn("EnabledDataSize", dataSize);
        table.AddEmptyColumn("TotalDataSize", typeof(ulong));
        table.AddEmptyColumn("Tocs", typeof(uint));
        table.AddColumn("Files", (uint)files.Count);
        table.AddColumn("Groups", 0u);
        table.AddColumn("Attrs", 0u);
        foreach (var name in new[] { "TotalFiles", "Directories", "Updates" })
            table.AddEmptyColumn(name, typeof(uint));
        table.AddColumn("Version", (ushort)7);
        table.AddColumn("Revision", (ushort)2);
        table.AddColumn("Align", (ushort)Alignment);
        table.AddColumn("Sorted", (ushort)1);
        table.AddEmptyColumn("EID", typeof(ushort));
        table.AddColumn("CpkMode", 1u);
        table.AddColumn("Tvers", "Aemulus");
        table.AddEmptyColumn("Comment", typeof(string));
        table.AddColumn("Codec", 0u);
        table.AddColumn("DpkItoc", 0u);
        return BuildSection("CPK ", table);
    }

    private static byte[] BuildToc(List<CpkFile> files, long contentOffset) {
        var table = new UtfTable("CpkTocInfo");
        table.AddColumn("DirName", files.Select(file => (object)file.Directory).ToArray());
        table.AddColumn("FileName", files.Select(file => (object)file.Name).ToArray());
        table.AddColumn("FileSize", files.Select(file => (object)(uint)file.Source.Length).ToArray());
        table.AddColumn("ExtractSize", files.Select(file => (object)(uint)file.Source.Length).ToArray());
        table.AddColumn("FileOffset", files.Select(file => (object)(ulong)(contentOffset + file.Position)).ToArray());
        table.AddColumn("ID", files.Select((_, index) => (object)(uint)index).ToArray());
        table.AddColumn("UserString", files.Select(_ => (object)UtfTable.NullString).ToArray());
        return BuildSection("TOC ", table);
    }

    private static byte[] BuildEtoc(List<CpkFile> files) {
        var table = new UtfTable("CpkEtocInfo");
        table.AddColumn("UpdateDateTime", files.Select(file => (object)ToCpkTime(file.Source.LastWriteTime)).Append(0ul).ToArray());
        table.AddColumn("LocalDir", files.Select(file => (object)file.Directory).Append("").ToArray());
        return BuildSection("ETOC", table);
    }

    private static byte[] BuildSection(string signature, UtfTable table) {
        var data = table.ToArray();
        var section = new byte[SectionHeaderSize + data.Length];
        Encoding.ASCII.GetBytes(signature, section);
        BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(4), 0xFF);
        BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(8), (uint)data.Length);
        data.CopyTo(section, SectionHeaderSize);
        return section;
    }

    private class UtfTable {
        public const string NullString = "<NULL>";
        private const int HeaderSize = 32;
        private const byte EmptyColumn = 0x10;
        private const byte RowColumn = 0x50;

        private readonly MemoryStream _columns = new();
        private readonly List<object[]> _values = new();
        private readonly MemoryStream _strings = new();
        private readonly Dictionary<string, uint> _stringOffsets = new();
        private readonly uint _name;
        private ushort _columnCount;

        public UtfTable(string name) {
            AddString(NullString);
            _name = AddString(name);
        }

        public void AddEmptyColumn(string name, Type type) => AddDefinition(name, EmptyColumn, type);

        public void AddColumn(string name, params object[] values) {
            AddDefinition(name, RowColumn, values.Length == 0 ? typeof(uint) : values[0].GetType());
            _values.Add(values);
        }

        private void AddDefinition(string name, byte storage, Type type) {
            _columns.WriteByte((byte)(storage | TypeCode(type)));
            WriteValue(_columns, name);
            _columnCount++;
        }

        public byte[] ToArray() {
            var rows = new MemoryStream();
            var rowCount = _values[0].Length;
            for (var row = 0; row < rowCount; row++)
                foreach (var column in _values)
                    WriteValue(rows, column[row]);

            var rowsOffset = HeaderSize + (int)_columns.Length;
            var stringsOffset = rowsOffset + (int)rows.Length;
            var data = new byte[(stringsOffset + _strings.Length + 7) / 8 * 8];
            var rowLength = _values.Sum(column => rowCount == 0 ? 0 : ValueSize(column[0]));

            "@UTF"u8.CopyTo(data);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), (uint)data.Length - 8);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(8), 1);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(10), (ushort)(rowsOffset - 8));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(12), (uint)stringsOffset - 8);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(16), (uint)data.Length - 8);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(20), _name);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(24), _columnCount);
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(26), (ushort)rowLength);
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(28), (uint)rowCount);
            _columns.ToArray().CopyTo(data, HeaderSize);
            rows.ToArray().CopyTo(data, rowsOffset);
            _strings.ToArray().CopyTo(data, stringsOffset);
            return data;
        }

        private uint AddString(string value) {
            if (_stringOffsets.TryGetValue(value, out var offset)) return offset;
            offset = (uint)_strings.Length;
            _strings.Write(Encoding.UTF8.GetBytes(value));
            _strings.WriteByte(0);
            _stringOffsets[value] = offset;
            return offset;
        }

        private static byte TypeCode(Type type) => type == typeof(ushort) ? (byte)0x2 : type == typeof(uint) ? (byte)0x4 : type == typeof(ulong) ? (byte)0x6 : (byte)0xA;

        private static int ValueSize(object value) => value switch { ushort => 2, ulong => 8, _ => 4 };

        private void WriteValue(Stream stream, object value) {
            Span<byte> buffer = stackalloc byte[8];
            switch (value) {
                case ushort number: BinaryPrimitives.WriteUInt16BigEndian(buffer, number); break;
                case uint number: BinaryPrimitives.WriteUInt32BigEndian(buffer, number); break;
                case ulong number: BinaryPrimitives.WriteUInt64BigEndian(buffer, number); break;
                case string text: BinaryPrimitives.WriteUInt32BigEndian(buffer, AddString(text)); break;
            }
            stream.Write(buffer[..ValueSize(value)]);
        }
    }
}
