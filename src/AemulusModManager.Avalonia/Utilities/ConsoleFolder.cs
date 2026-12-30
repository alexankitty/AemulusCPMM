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

    private static readonly string[] Pcsx2Folders = ["cheats", "cheats_ws", "patches", "texture_override"];

    public static string HostDir(string folder, string gameId) => Path.Combine(folder, "mods", gameId);

    public static bool NeedsPcsx2(string package, string gameId) => File.Exists(FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId, "movies", MovieOverlay.LayerName));

    public static List<string> FindPcsx2Parts(string package, bool usesPnach) => Pcsx2Folders.Where(folder => !(usesPnach && IsPnachFolder(folder)) && HasFiles(FileManagement.ResolveCase(package, folder))).ToList();

    public static bool HasOtherParts(string package, bool usesPnach) => Directory.GetDirectories(package).Any(folder => (!Pcsx2Folders.Contains(Path.GetFileName(folder).ToLowerInvariant()) || usesPnach && IsPnachFolder(Path.GetFileName(folder))) && !FileManagement.IsVersionControl(Path.GetFileName(folder)) && HasFiles(folder));

    public static void Check(string hostDir) {
        if (!Directory.Exists(hostDir)) return;
        var files = Directory.GetFiles(hostDir, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(hostDir, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        if (files.Count > MaxFiles)
            ParallelLogger.Log($"[ERROR] {files.Count} files were built, but a PS2 only finds {MaxFiles}");
        Warn(files.Where(file => file.Any(letter => letter > '~')), "special letters in path");
        Warn(files.Where(file => file.Count(letter => letter == '/') > MaxFolders), $"more than {MaxFolders} folders deep");
        Warn(files.Where(file => new FileInfo(Path.Combine(hostDir, file)).Length > uint.MaxValue), "4 GB or larger");
    }

    private static void Warn(IEnumerable<string> files, string reason) {
        var names = files.ToList();
        if (names.Count > 0)
            ParallelLogger.Log($"[ERROR] Won't work on a PS2 ({reason}): {string.Join(", ", names.Take(MaxNamesInLog))}{(names.Count > MaxNamesInLog ? $" and {names.Count - MaxNamesInLog} more" : "")}");
    }

    private static bool IsPnachFolder(string name) => !name.Equals("texture_override", StringComparison.OrdinalIgnoreCase);

    private static bool HasFiles(string folder) => Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any();
}
