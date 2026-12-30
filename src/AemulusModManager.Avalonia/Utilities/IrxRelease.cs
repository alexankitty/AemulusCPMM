using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public class IrxRelease {
    public const string FolderName = "irxme";
    public const string CoreName = "irxme.irx";
    public const string NeutrinoName = "neutrino";
    private const string PatchSuffix = ".IrxLoader.pnach";

    private static readonly Dictionary<string, string> GameIds = new() {
        ["Persona 3 FES"] = "p3fes",
    };

    public string PatchPath { get; }
    public string PluginDir { get; }
    public string NeutrinoDir { get; }
    public string LauncherPath { get; }
    public bool HasLauncher => File.Exists(LauncherPath);
    public string PatchName => Path.GetFileName(PatchPath);
    public string PatchLabel { get; }
    public string Serial { get; }
    public string Crc { get; }

    private IrxRelease(string folder) {
        PluginDir = Path.Combine(folder, FolderName);
        NeutrinoDir = Path.Combine(folder, NeutrinoName);
        LauncherPath = Path.Combine(folder, Ps2Launcher.ProgramName);
        PatchPath = Directory.GetFiles(folder, $"*{PatchSuffix}").Single();
        (PatchLabel, Serial, Crc) = ReadPatch(PatchPath);
        if (PatchLabel == "" || Serial == "" || !uint.TryParse(Crc, NumberStyles.HexNumber, null, out _))
            throw new InvalidDataException($"{PatchName} doesn't look like a loader patch.");
    }

    public static (string Label, string Serial, string Crc) ReadPatch(string path) {
        var patch = File.ReadAllText(path);
        var label = Regex.Match(patch, @"^\[(.+)\]", RegexOptions.Multiline).Groups[1].Value.Trim();
        var serial = Regex.Match(patch, @"^gametitle=.*\((\w+-\d{5})\)", RegexOptions.Multiline).Groups[1].Value;
        return (label, serial, Path.GetFileName(path).Split('.')[0]);
    }

    public static string? GameIdOf(string game) => GameIds.GetValueOrDefault(game);

    private static string StoreDir(string gameId) => Path.Combine(AppPaths.DataDir, "IrxLoader", gameId);

    public static IrxRelease? Load(string gameId) {
        var folder = StoreDir(gameId);
        if (!Directory.Exists(folder)) return null;
        try {
            return new IrxRelease(folder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) {
            ParallelLogger.Log($"[ERROR] The IRX loader in {folder} can't be used ({ex.Message}). Please install it again.");
            return null;
        }
    }

    public static bool IsRelease(string archivePath) {
        if (!Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        try {
            using var archive = ZipFile.OpenRead(archivePath);
            return archive.Entries.Any(entry => entry.Name is CoreName or Ps2Launcher.ProgramName) && !archive.Entries.Any(entry => entry.Name.ToLowerInvariant() is "package.xml" or "mod.xml");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
            return false;
        }
    }

    public static IrxRelease? Import(string archivePath, string gameId, out string problem) {
        problem = "";
        var folder = StoreDir(gameId);
        var newFolder = $"{folder}.new";
        try {
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
            Directory.CreateDirectory(Path.Combine(newFolder, FolderName));
            using (var archive = ZipFile.OpenRead(archivePath)) {
                var pluginPattern = $@"(^|/){FolderName}/{Regex.Escape(gameId)}/([^/]+)$";
                foreach (var entry in archive.Entries.Where(entry => entry.Name != "")) {
                    var path = entry.FullName.Replace('\\', '/');
                    var neutrino = Regex.Match(path, $@"(^|/){NeutrinoName}/(modules|config)/(irxme[^/]*)$");
                    if (neutrino.Success) {
                        var target = Path.Combine(newFolder, NeutrinoName, neutrino.Groups[2].Value, neutrino.Groups[3].Value);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        entry.ExtractToFile(target, true);
                    }
                    if (Regex.IsMatch(path, pluginPattern))
                        entry.ExtractToFile(Path.Combine(newFolder, FolderName, Path.GetFileName(path)), true);
                    else if (Regex.IsMatch(path, $@"(^|/)patches/[^/]+{Regex.Escape(PatchSuffix)}$"))
                        entry.ExtractToFile(Path.Combine(newFolder, Path.GetFileName(path)), true);
                    else if (entry.Name == Ps2Launcher.ProgramName)
                        entry.ExtractToFile(Path.Combine(newFolder, entry.Name), true);
                }
            }
            if (!File.Exists(Path.Combine(newFolder, FolderName, CoreName)))
                throw new InvalidDataException(File.Exists(Path.Combine(newFolder, Ps2Launcher.ProgramName)) ? "it's the one for playing without a mod manager. Pick the one for Aemulus from the same release, like ps2-irx-me-for-aemulus.zip" : $"it has no {CoreName} for {gameId}");
            if (Directory.GetFiles(newFolder, $"*{PatchSuffix}").Length != 1) throw new InvalidDataException("it has no loader patch for PCSX2");
            _ = new IrxRelease(newFolder);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.Move(newFolder, folder);
            ParallelLogger.Log($"[INFO] Added the IRX loader from {Path.GetFileName(archivePath)}");
            return new IrxRelease(folder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) {
            problem = $"can't be used as the IRX loader for this game: {ex.Message.TrimEnd('.')}.";
            ParallelLogger.Log($"[ERROR] {Path.GetFileName(archivePath)} {problem}");
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
            return null;
        }
    }
}
