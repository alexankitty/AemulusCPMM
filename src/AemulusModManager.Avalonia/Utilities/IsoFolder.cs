using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace AemulusModManager.Utilities;

public static class IsoFolder {
    private const string FolderName = "aemulus";
    private static readonly string[] GameFolders = { "DATA", "BTL", "BGM", "SND" };

    private record Entry(string Hash, string? Backup);

    private class Manifest {
        public Dictionary<string, Entry> Files { get; set; } = new();
        public List<string> Folders { get; set; } = new();
    }

    private static string ManifestPath(string isoDir) => Path.Combine(isoDir, FolderName, "build.json");

    public static bool HasGameFolders(string dir) => GameFolders.Any(name => Directory.Exists(Path.Combine(dir, name)));

    public static List<string> FindOtherFolders(string isoDir) {
        var files = ReadManifest(isoDir).Files;
        return GameFolders.Where(name => Directory.Exists(Path.Combine(isoDir, name))
            && Directory.EnumerateFiles(Path.Combine(isoDir, name), "*", SearchOption.AllDirectories).Any(file => !files.ContainsKey(NameOf(isoDir, file)))).ToList();
    }

    public static long OldWork(string isoDir) => ReadManifest(isoDir).Files.Keys.Sum(name => BuildProgress.WorkOf(new FileInfo(Path.Combine(isoDir, name))));

    public static void Publish(string buildDir, string isoDir) {
        var isSameDrive = DriveOf(buildDir) == DriveOf(isoDir);
        var oldWork = OldWork(isoDir);
        var newWork = BuildProgress.WorkOf(buildDir);
        BuildProgress.Begin(BuildSteps.Moving, oldWork + (isSameDrive ? newWork : newWork * 2));
        RemoveBuild(isoDir);
        BuildProgress.Reach(oldWork);
        var manifest = new Manifest();
        var sources = Directory.EnumerateFiles(buildDir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Where(file => Path.GetDirectoryName(file) != buildDir || !binMerge.IsDiscFile(file)).ToDictionary(file => NameOf(buildDir, file));
        foreach (var (name, source) in sources.ToList()) {
            var target = Path.Combine(isoDir, name);
            var hash = HashOf(source);
            BuildProgress.Add(BuildProgress.FileWork);
            if (!CanHold(isoDir, target)) {
                ParallelLogger.Log($"[ERROR] Couldn't put {name} in {isoDir} (name is taken)");
                sources.Remove(name);
                continue;
            }
            if (File.Exists(target) && HashOf(target) == hash) {
                sources.Remove(name);
                continue;
            }
            manifest.Files[name] = new Entry(hash, File.Exists(target) ? FindBackupName(isoDir, name) : null);
            for (var folder = Path.GetDirectoryName(target)!; !Directory.Exists(folder); folder = Path.GetDirectoryName(folder)!)
                if (!manifest.Folders.Contains(NameOf(isoDir, folder))) manifest.Folders.Add(NameOf(isoDir, folder));
        }
        BuildProgress.Reach(oldWork + newWork);
        if (manifest.Files.Count == 0) return;

        Directory.CreateDirectory(Path.Combine(isoDir, FolderName));
        File.WriteAllText(ManifestPath(isoDir), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        foreach (var (name, source) in sources) {
            var target = Path.Combine(isoDir, name);
            if (manifest.Files[name].Backup is { } backup) {
                Move(target, Path.Combine(isoDir, backup));
                ParallelLogger.Log($"[INFO] Backed up your {name} to {backup}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            BuildProgress.Move(source, $"{target}.aemulus");
            BuildProgress.Add(BuildProgress.FileWork);
            File.Move($"{target}.aemulus", target);
        }
        ParallelLogger.Log($"[INFO] Put {sources.Count} file(s) in {isoDir}");
    }

    public static void Clear(string isoDir) {
        BuildProgress.Begin(BuildSteps.Removing, OldWork(isoDir));
        RemoveBuild(isoDir);
    }

    private static string DriveOf(string folder) => DriveInfo.GetDrives().Select(drive => drive.Name.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).Where(root => (Path.GetFullPath(folder) + Path.DirectorySeparatorChar).StartsWith(root, StringComparison.OrdinalIgnoreCase)).MaxBy(root => root.Length) ?? "";

    private static void RemoveBuild(string isoDir) {
        if (!File.Exists(ManifestPath(isoDir))) return;
        var manifest = ReadManifest(isoDir);
        foreach (var (name, entry) in manifest.Files) {
            var target = Path.Combine(isoDir, name);
            var backup = entry.Backup == null ? null : Path.Combine(isoDir, entry.Backup);
            if (File.Exists($"{target}.aemulus"))
                File.Delete($"{target}.aemulus");
            if (File.Exists(target) && HashOf(target) == entry.Hash)
                File.Delete(target);
            if (File.Exists(target)) {
                if (backup == null || File.Exists(backup))
                    ParallelLogger.Log($"[INFO] Kept your {name} in {isoDir}{(backup == null ? "" : $". Backup: {entry.Backup}")}");
            }
            else if (File.Exists(backup) && CanHold(isoDir, target))
                Move(backup, target);
            else if (File.Exists(backup))
                ParallelLogger.Log($"[WARNING] Couldn't restore your {name} (name is taken). Backup: {entry.Backup}");
        }
        File.Delete(ManifestPath(isoDir));
        DeleteEmptyFolders(Path.Combine(isoDir, FolderName));
        foreach (var folder in manifest.Folders.Select(name => Path.Combine(isoDir, name)).OrderByDescending(folder => folder.Length).Where(folder => Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()))
            Directory.Delete(folder);
        ParallelLogger.Log($"[INFO] Removed the last build from {isoDir}");
    }

    private static Manifest ReadManifest(string isoDir) {
        if (!File.Exists(ManifestPath(isoDir))) return new Manifest();
        try {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(ManifestPath(isoDir))) ?? new Manifest();
        }
        catch (JsonException ex) {
            ParallelLogger.Log($"[WARNING] Couldn't read {ManifestPath(isoDir)} ({ex.Message})");
            return new Manifest();
        }
    }

    private static bool CanHold(string isoDir, string target) {
        if (Directory.Exists(target)) return false;
        for (var folder = Path.GetDirectoryName(target)!; folder.Length > isoDir.Length; folder = Path.GetDirectoryName(folder)!)
            if (File.Exists(folder)) return false;
        return true;
    }

    private static string FindBackupName(string isoDir, string name) {
        var backup = $"{FolderName}/backup/{name}";
        while (File.Exists(Path.Combine(isoDir, backup)))
            backup += ".old";
        return backup;
    }

    private static void Move(string source, string target) {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(source, target);
    }

    private static void DeleteEmptyFolders(string folder) {
        if (!Directory.Exists(folder)) return;
        foreach (var child in Directory.GetDirectories(folder))
            DeleteEmptyFolders(child);
        if (!Directory.EnumerateFileSystemEntries(folder).Any())
            Directory.Delete(folder);
    }

    private static string NameOf(string folder, string path) => Path.GetRelativePath(folder, path).Replace('\\', '/');

    private static string HashOf(string path) => BuildProgress.HashOf(path, HashAlgorithmName.SHA256);
}
