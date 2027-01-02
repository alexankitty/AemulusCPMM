using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AemulusModManager.Utilities.Chd;
using AemulusModManager.Utilities.PackageUpdating;

namespace AemulusModManager.Utilities;

public static class Ps3Iso {
    private const int SectorSize = 2048;
    private const uint DescriptorSector = 16;
    private const int RecordSize = 33;
    private const int MaxFiles = 2048;
    private const string ModsFolder = "mods";
    private static readonly byte[] EmulatorSettings = [0x15, 0, 0, 0, 4, 0, 0, 0];

    private record Folder(string Name, uint Sector, uint Size) {
        public List<Folder> Folders { get; } = new();
    }

    public static string FindProblem(string target, string? isoPath) {
        if (!Path.IsPathFullyQualified(target)) return $"{target} isn't a full path";
        if (Directory.Exists(target)) return $"{target} isn't a file";
        if (!Directory.Exists(Path.GetDirectoryName(target))) return $"{Path.GetDirectoryName(target)} not found";
        if (File.Exists(isoPath) && Resolve(target).Equals(Resolve(isoPath), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) return $"{target} is the original ISO";
        return new FileInfo(target) is { Exists: true, Length: > 0 } && !IsBuild(target) ? $"{target} is another file" : "";
    }

    public static void Delete(string target) {
        if (!File.Exists(target) || !IsBuild(target)) return;
        File.Delete(target);
        if (new FileInfo(SettingsPathFor(target)) is { Exists: true } settings && settings.Length == EmulatorSettings.Length && File.ReadAllBytes(settings.FullName).SequenceEqual(EmulatorSettings)) settings.Delete();
    }

    public static string SettingsPathFor(string target) => $"{target}.CONFIG";

    private static string Resolve(string path) => Path.GetFullPath(File.Exists(path) ? File.ResolveLinkTarget(path, true)?.FullName ?? path : path);

    private static bool IsBuild(string path) {
        try {
            using var disc = File.OpenRead(path);
            var descriptor = Read(disc, DescriptorSector, 1);
            return IsDescriptor(descriptor) && HasMods(ReadRoot(disc, descriptor, 0)) || ReadSecondLayer(disc) is { } root && HasMods(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException or OverflowException) {
            return false;
        }
    }

    private static bool HasMods(Folder root) => root.Folders.Any(child => child.Name.Equals(ModsFolder, StringComparison.OrdinalIgnoreCase));

    private static Folder ReadRoot(Stream disc, byte[] descriptor, long start) {
        var root = new Folder("", ReadNumber(descriptor, 158), ReadNumber(descriptor, 166));
        ReadFolders(disc, root, start);
        return root;
    }

    private static Folder? ReadSecondLayer(Stream disc) {
        var layerBreak = (long)ReadNumber(Read(disc, DescriptorSector, 1), 80);
        if ((layerBreak + 1) * SectorSize > disc.Length) return null;
        var descriptor = Read(disc, layerBreak, 1);
        return IsDescriptor(descriptor) ? ReadRoot(disc, descriptor, layerBreak - DescriptorSector) : null;
    }

    private static bool IsDescriptor(byte[] sector) => sector[0] == 1 && Encoding.ASCII.GetString(sector, 1, 5) == "CD001";

    public static long WorkOf(string isoPath) {
        using var disc = DiscFiles.Open(isoPath);
        return disc.Length;
    }

    public static void Build(string isoPath, string modsDir, string gameId, string target, bool withDisk) {
        if (FindProblem(target, isoPath) is not "" and var problem) throw new IOException(problem);
        if (Directory.Exists(Path.Combine(modsDir, IsoFolder.FolderName))) Directory.Delete(Path.Combine(modsDir, IsoFolder.FolderName), true);
        if (Directory.GetFiles(modsDir, "*", SearchOption.AllDirectories).Length is > MaxFiles and var count) throw new IOException($"{count} files, a PS3 ISO fits {MaxFiles}");
        var (game, mods) = (WorkOf(isoPath), BuildProgress.WorkOf(modsDir));
        File.Delete(target);
        CheckDrive(target, game + (withDisk ? 2 : 1) * mods);
        var workDir = WorkDirOf(modsDir);
        if (ChdStream.IsChd(isoPath)) {
            var unpacked = Path.Combine(workDir, "game.iso");
            using var disc = DiscFiles.Open(isoPath);
            using var output = File.Create(unpacked);
            BuildProgress.CopyTo(disc, output);
            isoPath = unpacked;
        }
        RunTool(target, game + mods, workDir, "build", gameId, isoPath, modsDir, target);
        if (!File.Exists(SettingsPathFor(target))) File.WriteAllBytes(SettingsPathFor(target), EmulatorSettings);
    }

    public static void BuildDisk(string modsDir, string gameId, string isoPath) {
        if (Ps3Disk.FindProblem(isoPath) is not "" and var problem) throw new IOException(problem);
        Ps3Disk.KeepSaved(isoPath, modsDir);
        RunTool(Ps3Disk.PathFor(isoPath), BuildProgress.WorkOf(modsDir), WorkDirOf(modsDir), "hdd", gameId, modsDir, Ps3Disk.PathFor(isoPath));
    }

    private static string WorkDirOf(string modsDir) => Directory.CreateDirectory(Path.Combine(modsDir, "..", "work")).FullName;

    private static void RunTool(string target, long size, string workDir, params string[] args) {
        var unfinished = $"{target}.part";
        var errors = new List<string>();
        using var drive = OperatingSystem.IsWindows() ? new TemporaryDrive(workDir) : null;
        var temp = OperatingSystem.IsWindows() ? drive!.Root : workDir;
        var settings = new Dictionary<string, string> { ["IRXME_REBUILT"] = "1", ["TMPDIR"] = temp, ["TMP"] = temp, ["TEMP"] = temp };
        try {
            var code = -1;
            BuildProgress.Watch(unfinished, size, () => code = ExternalTools.Run(ExternalTools.Ps3Tool, args.Prepend("disc"), line => ParallelLogger.Log($"[INFO] Built {line}"), onError: errors.Add, settings: settings));
            if (code != 0) throw new IOException(errors.Count > 0 ? string.Join(' ', errors).Replace("irxme: ", "") : $"{Path.GetFileName(ExternalTools.Ps3Tool)} failed");
        }
        finally {
            File.Delete(unfinished);
        }
    }

    private static void CheckDrive(string target, long size) {
        var folder = Path.GetFullPath(Path.GetDirectoryName(target)!);
        if (DriveInfo.GetDrives().Where(drive => folder.StartsWith(drive.RootDirectory.FullName, StringComparison.Ordinal)).MaxBy(drive => drive.RootDirectory.FullName.Length) is not { IsReady: true } drive) return;
        if (drive.DriveFormat.ToLowerInvariant() is "fat32" or "vfat" or "msdos" && size > uint.MaxValue) throw new IOException($"{drive.Name} is FAT32, which has a 4 GB limit");
        if (drive.AvailableFreeSpace < size) throw new IOException($"needs {StringConverters.FormatSize(size)}, {StringConverters.FormatSize(drive.AvailableFreeSpace)} is free");
    }

    private static void ReadFolders(Stream disc, Folder folder, long start) {
        var records = Read(disc, start + folder.Sector, SectorsOf(folder.Size));
        for (var (offset, index) = (0, 0); offset < folder.Size; index++) {
            if (records[offset] == 0) {
                offset = (offset / SectorSize + 1) * SectorSize;
                continue;
            }
            if (index > 1 && (records[offset + 25] & 2) != 0) {
                var child = new Folder(Encoding.Latin1.GetString(records, offset + RecordSize, records[offset + 32]), ReadNumber(records, offset + 2), ReadNumber(records, offset + 10));
                folder.Folders.Add(child);
                ReadFolders(disc, child, start);
            }
            offset += records[offset];
        }
    }

    private static long SectorsOf(long size) => (size + SectorSize - 1) / SectorSize;

    private static byte[] Read(Stream disc, long sector, long count) {
        var data = new byte[count * SectorSize];
        disc.Position = sector * SectorSize;
        disc.ReadExactly(data);
        return data;
    }

    private static uint ReadNumber(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
}
