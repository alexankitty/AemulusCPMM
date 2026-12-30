using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class ConsoleFolder {
    private const int MaxFiles = 1024;
    private const int MaxFolders = 7;
    private const int MaxNamesInLog = 5;

    private static readonly Dictionary<string, string> Pcsx2Folders = new() {
        ["cheats"] = "cheats",
        ["cheats_ws"] = "patches",
        ["patches"] = "patches",
        ["texture_override"] = "textures",
    };

    public static string HostDir(string folder, string gameId) => Path.Combine(folder, "mods", gameId);

    public static bool NeedsPcsx2(string package, string gameId) => File.Exists(FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId, "movies", MovieOverlay.LayerName));

    public static List<string> FindPcsx2Parts(string package) => Pcsx2Folders.Where(entry => HasFiles(FileManagement.ResolveCase(package, entry.Key))).Select(entry => entry.Value).Distinct().ToList();

    public static bool HasOtherParts(string package) => Directory.GetDirectories(package).Any(folder => !Pcsx2Folders.ContainsKey(Path.GetFileName(folder).ToLowerInvariant()) && HasFiles(folder));

    public static void InstallNeutrino(IrxRelease release, string folder) {
        if (!Directory.Exists(release.NeutrinoDir)) {
            ParallelLogger.Log("[WARNING] The IRX loader you added has no files for Neutrino, which starts the game on a PS2. If they aren't on the PS2 yet, click Install/Update IRX Loader in config and pick a release that has a neutrino folder.");
            return;
        }
        foreach (var source in Directory.GetFiles(release.NeutrinoDir, "*", SearchOption.AllDirectories)) {
            var target = Path.Combine(folder, IrxRelease.NeutrinoName, Path.GetRelativePath(release.NeutrinoDir, source));
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(source))) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target, true);
            ParallelLogger.Log($"[INFO] Copied {Path.GetFileName(target)} to {Path.GetDirectoryName(target)}");
        }
    }

    public static void Check(string hostDir) {
        if (!Directory.Exists(hostDir)) return;
        var files = Directory.GetFiles(hostDir, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(hostDir, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        if (files.Count > MaxFiles)
            ParallelLogger.Log($"[ERROR] This build has {files.Count} files, but a PS2 only finds {MaxFiles} of them, so some mods will be incomplete. Turn off mods that replace many files.");
        Warn(files.Where(file => file.Any(letter => letter > '~')), "a PS2 can't find files with special letters in their name or folder");
        Warn(files.Where(file => file.Count(letter => letter == '/') > MaxFolders), $"a PS2 can't find files more than {MaxFolders} folders deep");
        Warn(files.Where(file => new FileInfo(Path.Combine(hostDir, file)).Length > uint.MaxValue), "a PS2 can't read files of 4 GB or more");
    }

    private static void Warn(IEnumerable<string> files, string reason) {
        var names = files.ToList();
        if (names.Count > 0)
            ParallelLogger.Log($"[ERROR] {string.Join(", ", names.Take(MaxNamesInLog))}{(names.Count > MaxNamesInLog ? $" and {names.Count - MaxNamesInLog} more" : "")} won't work, because {reason}");
    }

    private static bool HasFiles(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
}
