using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AemulusModManager.Utilities.PackageUpdating;

namespace AemulusModManager.Utilities;

public static class Ps3Iso {
    private const int SectorSize = 2048;
    private const int RecordSize = 33;
    private const int SystemUseSize = 14;
    private const int MaxNameLength = 200;
    private const long Dvd5Sectors = 2_295_104;
    private const long Dvd9Sectors = 4_173_824;
    private const string ModsFolder = "mods";

    private class Folder(string name, Folder? parent) {
        public string Name { get; } = name;
        public Folder? Parent { get; } = parent;
        public List<Folder> Folders { get; } = new();
        public List<Entry> Files { get; } = new();
        public bool IsNew { get; init; }
        public uint Sector { get; set; }
        public uint Size { get; set; }
        public ushort Number { get; set; }
        public int Depth => Parent == null ? 0 : Parent.Depth + 1;
    }

    private record Entry(string Name, string Path, uint Size) {
        public uint Sector { get; set; }
    }

    public static string FindProblem(string target, string? isoPath) {
        if (!Path.IsPathFullyQualified(target)) return $"{target} isn't a full path";
        if (Directory.Exists(target)) return $"{target} isn't a file";
        if (!Directory.Exists(Path.GetDirectoryName(target))) return $"{Path.GetDirectoryName(target)} not found";
        if (File.Exists(isoPath) && Resolve(target).Equals(Resolve(isoPath), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return $"{target} is the original ISO";
        return new FileInfo(target) is { Exists: true, Length: > 0 } && !IsBuild(target) ? $"{target} is another file" : "";
    }

    public static void Delete(string target) {
        if (File.Exists(target) && IsBuild(target)) File.Delete(target);
    }

    private static string Resolve(string path) => Path.GetFullPath(File.Exists(path) ? File.ResolveLinkTarget(path, true)?.FullName ?? path : path);

    private static bool IsBuild(string path) {
        try {
            using var disc = File.OpenRead(path);
            return HasMods(ReadRoot(disc, path).Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException) {
            return false;
        }
    }

    private static bool HasMods(Folder root) => root.Folders.Any(child => child.Name.Equals(ModsFolder, StringComparison.OrdinalIgnoreCase));

    private static (byte[] Descriptor, Folder Root) ReadRoot(Stream disc, string isoPath) {
        var descriptor = Read(disc, 16, 1);
        if (Encoding.ASCII.GetString(descriptor, 1, 5) != "CD001") throw new IOException($"{isoPath} isn't a game ISO");
        var root = new Folder("", null) { Sector = ReadNumber(descriptor, 158), Size = ReadNumber(descriptor, 166) };
        ReadFolders(disc, root);
        return (descriptor, root);
    }

    public static long WorkOf(string isoPath) {
        using var disc = DiscFiles.Open(isoPath);
        return disc.Length;
    }

    public static void Build(string isoPath, string hostDir, string gameId, string target) {
        if (FindProblem(target, isoPath) is not "" and var problem) throw new IOException(problem);
        using var disc = DiscFiles.Open(isoPath);
        var (descriptor, root) = ReadRoot(disc, isoPath);
        if (HasMods(root)) throw new IOException($"{isoPath} already has mods");

        var mods = new Folder(ModsFolder, root) { IsNew = true };
        var game = new Folder(gameId, mods) { IsNew = true };
        root.Folders.Add(mods);
        mods.Folders.Add(game);
        AddFiles(game, hostDir);
        var folders = Number(root);
        var next = SectorsOf(disc.Length);
        foreach (var entry in folders.Where(entry => entry.IsNew)) {
            entry.Size = (uint)Layout(entry).Length;
            entry.Sector = (uint)next;
            next += SectorsOf(entry.Size);
        }
        var table = PathTable(folders, false, int.MaxValue);
        var tableSectors = SectorsOf(table.Length);
        var tableSector = (uint)next;
        next += tableSectors * 2;
        var files = folders.Where(entry => entry.IsNew).SelectMany(entry => entry.Files).ToList();
        foreach (var file in files) {
            file.Sector = (uint)next;
            next += SectorsOf(file.Size);
        }
        var total = (next + 15) / 16 * 16;
        if (total > Dvd9Sectors) throw new IOException($"{StringConverters.FormatSize(total * SectorSize)} is too large for a DVD9");

        File.Delete(target);
        CheckDrive(target, total * SectorSize);
        var unfinished = $"{target}.part";
        try {
            using (var output = File.Create(unfinished)) {
                disc.Position = 0;
                BuildProgress.CopyTo(disc, output);
                output.SetLength(total * SectorSize);

                var (added, size) = AddToRoot(Read(disc, root.Sector, SectorsOf(root.Size)), root, mods);
                Write(output, root.Sector, added);
                foreach (var child in root.Folders.Where(child => !child.IsNew)) {
                    var records = Read(disc, child.Sector, 1);
                    WriteNumber(records, records[0] + 10, size);
                    Write(output, child.Sector, records);
                }
                root.Size = size;
                foreach (var entry in folders.Where(entry => entry.IsNew))
                    Write(output, entry.Sector, Layout(entry));

                foreach (var (field, isBigEndian) in new[] { (140, false), (144, false), (148, true), (152, true) })
                    if (ReadNumber(descriptor, field, isBigEndian) is > 0 and var sector) Write(output, sector, PathTable(folders, isBigEndian, SectorSize));
                if (table.Length > SectorSize) {
                    Write(output, tableSector, table);
                    Write(output, tableSector + tableSectors, PathTable(folders, true, int.MaxValue));
                    BinaryPrimitives.WriteUInt32LittleEndian(descriptor.AsSpan(140), tableSector);
                    BinaryPrimitives.WriteUInt32BigEndian(descriptor.AsSpan(148), (uint)(tableSector + tableSectors));
                    descriptor.AsSpan(144, 4).Clear();
                    descriptor.AsSpan(152, 4).Clear();
                }
                WriteNumber(descriptor, 80, (uint)total);
                WriteNumber(descriptor, 132, (uint)table.Length);
                WriteNumber(descriptor, 166, size);
                Write(output, 16, descriptor);

                foreach (var file in files) {
                    using var input = File.OpenRead(file.Path);
                    output.Position = (long)file.Sector * SectorSize;
                    BuildProgress.CopyTo(input, output);
                    BuildProgress.Add(BuildProgress.FileWork);
                }
            }
            File.Move(unfinished, target);
        }
        finally {
            File.Delete(unfinished);
        }
        ParallelLogger.Log($"[INFO] Built {target} ({(total > Dvd5Sectors ? "DVD9" : "DVD5")}, {StringConverters.FormatSize(total * SectorSize)})");
    }

    private static void CheckDrive(string target, long size) {
        var folder = Path.GetFullPath(Path.GetDirectoryName(target)!);
        if (DriveInfo.GetDrives().Where(drive => folder.StartsWith(drive.RootDirectory.FullName, StringComparison.Ordinal)).MaxBy(drive => drive.RootDirectory.FullName.Length) is not { IsReady: true } drive) return;
        if (drive.DriveFormat.ToLowerInvariant() is "fat32" or "vfat" or "msdos" && size > uint.MaxValue) throw new IOException($"{drive.Name} is FAT32, which has a 4 GB limit");
        if (drive.AvailableFreeSpace < size) throw new IOException($"needs {StringConverters.FormatSize(size)}, {StringConverters.FormatSize(drive.AvailableFreeSpace)} is free");
    }

    private static void ReadFolders(Stream disc, Folder folder) {
        var records = Read(disc, folder.Sector, SectorsOf(folder.Size));
        for (var (offset, index) = (0, 0); offset < folder.Size; index++) {
            if (records[offset] == 0) {
                offset = (offset / SectorSize + 1) * SectorSize;
                continue;
            }
            if (index > 1 && (records[offset + 25] & 2) != 0) {
                var child = new Folder(Encoding.Latin1.GetString(records, offset + RecordSize, records[offset + 32]), folder) { Sector = ReadNumber(records, offset + 2), Size = ReadNumber(records, offset + 10) };
                folder.Folders.Add(child);
                ReadFolders(disc, child);
            }
            offset += records[offset];
        }
    }

    private static void AddFiles(Folder folder, string source) {
        foreach (var child in Directory.GetDirectories(source).Where(child => folder.Depth > 2 || Path.GetFileName(child) != IsoFolder.FolderName)) {
            var entry = new Folder(NameOf(child), folder) { IsNew = true };
            AddFiles(entry, child);
            if (entry.Files.Count + entry.Folders.Count > 0) folder.Folders.Add(entry);
        }
        foreach (var file in new DirectoryInfo(source).GetFiles()) {
            if (file.Length > uint.MaxValue) throw new IOException($"{file.Name} is 4 GB or larger");
            folder.Files.Add(new Entry($"{NameOf(file.Name)}{(file.Name.Contains('.') ? "" : ".")};1", file.FullName, (uint)file.Length));
        }
        folder.Files.Sort((first, second) => string.CompareOrdinal(first.Name, second.Name));
    }

    private static string NameOf(string path) => Path.GetFileName(path) is var name && Encoding.UTF8.GetByteCount(name) <= MaxNameLength ? name : throw new IOException($"{name} is too long");

    private static List<Folder> Number(Folder root) {
        var folders = new List<Folder> { root };
        for (var index = 0; index < folders.Count; index++) {
            folders[index].Number = (ushort)(index + 1);
            folders[index].Folders.Sort((first, second) => string.CompareOrdinal(first.Name, second.Name));
            folders.AddRange(folders[index].Folders);
        }
        return folders;
    }

    private static byte[] Layout(Folder folder) {
        var records = new List<byte[]> { Record([0], folder.Sector, folder.Size, true), Record([1], folder.Parent!.Sector, folder.Parent.Size, true) };
        records.AddRange(folder.Folders.Select(child => (child.Name, Data: Record(Encoding.UTF8.GetBytes(child.Name), child.Sector, child.Size, true)))
            .Concat(folder.Files.Select(file => (file.Name, Data: Record(Encoding.UTF8.GetBytes(file.Name), file.Sector, file.Size, false)))).OrderBy(record => record.Name, StringComparer.Ordinal).Select(record => record.Data));
        var layout = new List<byte>();
        foreach (var record in records) {
            var room = SectorSize - layout.Count % SectorSize;
            if (record.Length > room) layout.AddRange(new byte[room]);
            layout.AddRange(record);
        }
        layout.AddRange(new byte[(SectorSize - layout.Count % SectorSize) % SectorSize]);
        return layout.ToArray();
    }

    private static (byte[] Records, uint Size) AddToRoot(byte[] records, Folder root, Folder mods) {
        var record = Record(Encoding.UTF8.GetBytes(mods.Name), mods.Sector, mods.Size, true);
        var end = 0;
        for (var offset = 0; offset < root.Size; offset = records[offset] == 0 ? (offset / SectorSize + 1) * SectorSize : end = offset + records[offset]) ;
        if (SectorSize - end % SectorSize < record.Length || end % SectorSize == 0) throw new IOException("no room for the mods folder");
        record.CopyTo(records, end);
        var size = Math.Max(root.Size, (uint)(end + record.Length));
        WriteNumber(records, 10, size);
        WriteNumber(records, records[0] + 10, size);
        return (records, size);
    }

    private static byte[] Record(byte[] name, uint sector, uint size, bool isFolder) {
        var record = new byte[(RecordSize + name.Length + 1) / 2 * 2 + SystemUseSize];
        record[0] = (byte)record.Length;
        WriteNumber(record, 2, sector);
        WriteNumber(record, 10, size);
        new byte[] { 108, 1, 9, 9, 28, 9, 36 }.CopyTo(record, 18);
        record[25] = (byte)(isFolder ? 2 : 0);
        record[28] = record[31] = 1;
        record[32] = (byte)name.Length;
        name.CopyTo(record, RecordSize);
        return record;
    }

    private static byte[] PathTable(List<Folder> folders, bool isBigEndian, int maxSize) {
        var table = new List<byte>();
        foreach (var folder in folders) {
            var name = folder.Parent == null ? [0] : Encoding.UTF8.GetBytes(folder.Name);
            var entry = new byte[8 + (name.Length + 1) / 2 * 2];
            if (table.Count + entry.Length > maxSize) break;
            entry[0] = (byte)name.Length;
            if (isBigEndian) {
                BinaryPrimitives.WriteUInt32BigEndian(entry.AsSpan(2), folder.Sector);
                BinaryPrimitives.WriteUInt16BigEndian(entry.AsSpan(6), folder.Parent?.Number ?? 1);
            }
            else {
                BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(2), folder.Sector);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(6), folder.Parent?.Number ?? 1);
            }
            name.CopyTo(entry, 8);
            table.AddRange(entry);
        }
        return table.ToArray();
    }

    private static long SectorsOf(long size) => (size + SectorSize - 1) / SectorSize;

    private static byte[] Read(Stream disc, long sector, long count) {
        var data = new byte[count * SectorSize];
        disc.Position = sector * SectorSize;
        disc.ReadExactly(data);
        return data;
    }

    private static void Write(Stream output, long sector, byte[] data) {
        output.Position = sector * SectorSize;
        output.Write(data);
        output.Write(new byte[SectorsOf(data.Length) * SectorSize - data.Length]);
    }

    private static uint ReadNumber(byte[] data, int offset, bool isBigEndian = false) => isBigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset)) : BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    private static void WriteNumber(byte[] data, int offset, uint value) {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(offset + 4), value);
    }
}
