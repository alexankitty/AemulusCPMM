using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class PnachPlugin {
    public const string FileName = "pnach.irx";
    public const string PackageId = "alexankitty.pnach.irx";
    public const string PackageName = "Pnach Mods on PS2 IRX";
    private const string FolderName = "pnach";
    private const string ListName = "pnach.txt";
    private const string BlockStart = "# Aemulus begin";
    private const string BlockEnd = "# Aemulus end";
    private const int MaxFiles = 64;
    private const int MaxListSize = 4093;

    public static bool IsIn(IEnumerable<string> packages, string gameId) => packages.Any(package => File.Exists(FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId, FileName)));

    public static List<string> FindMods(IEnumerable<string> packages, Pcsx2Game game, string gameId, IrxRelease? irxLoader) => packages.Where(package => Takes(package, gameId) && new[] { "cheats", "patches", "cheats_ws" }.Select(folder => FileManagement.ResolveCase(package, folder)).Where(Directory.Exists)
        .SelectMany(folder => FileManagement.FindFiles(folder, "*.pnach")).Any(file => game.Loads(Path.GetFileName(file).ToUpperInvariant()) && File.ReadLines(file).Any(IsForPs2) && (irxLoader == null || !IrxLoader.ConflictsWith(irxLoader, file)))).ToList();

    private static bool Takes(string package, string gameId) => !PackageType.Find(package, gameId).HasPlugins;

    private static bool IsForPs2(string line) => Regex.IsMatch(line, @"^\s*patch\s*=\s*[0-3]\s*,\s*EE\s*,");

    public static void Install(List<string> packages, Pcsx2Game game, string gameId, string hostDir, IrxRelease? irxLoader) {
        var pluginDir = Path.Combine(hostDir, IrxRelease.FolderName, gameId);
        var pnachDir = Path.Combine(pluginDir, FolderName);
        PnachFiles.Clean(new[] { pnachDir });
        var pnaches = new PnachFiles();
        if (IsIn(packages, gameId))
            pnaches.Install(FindMods(packages, game, gameId, irxLoader), game, pnachDir, pnachDir, irxLoader);
        var files = pnaches.Files.Where(game.Loads).Select(file => Path.GetFileName(file)).Reverse().Distinct().Reverse().ToList();
        if (Directory.Exists(pnachDir) && !Directory.EnumerateFileSystemEntries(pnachDir).Any())
            Directory.Delete(pnachDir);
        WriteList(Path.Combine(pluginDir, ListName), files.Concat(pnaches.Labels.Select(entry => $"[{entry.Value}]").Distinct()).ToList());
        if (files.Count > MaxFiles)
            ParallelLogger.Log($"[ERROR] This build has {files.Count} pnach files, but {FileName} only reads {MaxFiles}. Turn off some of the mods that have them.");
    }

    private static void WriteList(string path, List<string> entries) {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        var (start, end) = (lines.IndexOf(BlockStart), lines.IndexOf(BlockEnd));
        if (start >= 0 && end > start)
            lines.RemoveRange(start, end - start + 1);
        if (entries.Count > 0)
            lines.AddRange(entries.Prepend(BlockStart).Append(BlockEnd));
        if (lines.Count == 0) {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
        if (new FileInfo(path).Length > MaxListSize)
            ParallelLogger.Log($"[ERROR] {path} is longer than the {MaxListSize} bytes {FileName} reads, so the last cheats and patches won't work. Turn off some of the mods that have them.");
    }
}
