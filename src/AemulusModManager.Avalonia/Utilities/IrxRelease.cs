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
    private const string VersionName = "version.txt";

    private static readonly Dictionary<string, string> GameIds = new() {
        ["Persona 3 FES"] = "p3fes",
    };

    public string PatchPath { get; }
    public string PluginDir { get; }
    public string NeutrinoDir { get; }
    public string LauncherPath { get; }
    public bool HasLauncher => File.Exists(LauncherPath);
    public string Version { get; }
    public string PatchName => Path.GetFileName(PatchPath);
    public string PatchLabel { get; }
    public string Serial { get; }
    public string Crc { get; }

    private IrxRelease(string folder) {
        PluginDir = Path.Combine(folder, FolderName);
        NeutrinoDir = Path.Combine(folder, NeutrinoName);
        LauncherPath = Path.Combine(folder, Ps2Launcher.ProgramName);
        PatchPath = Directory.GetFiles(folder, $"*{PatchSuffix}").Single();
        Version = File.Exists(Path.Combine(folder, VersionName)) ? File.ReadAllText(Path.Combine(folder, VersionName)).Trim() : "";
        (PatchLabel, Serial, Crc) = ReadPatch(PatchPath);
        if (PatchLabel == "" || Serial == "" || !uint.TryParse(Crc, NumberStyles.HexNumber, null, out _))
            throw new InvalidDataException($"{PatchName} isn't a loader patch");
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
            ParallelLogger.Log($"[ERROR] The IRX loader in {folder} is broken ({ex.Message})");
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

    public static bool IsConsoleOnly(string archivePath) {
        if (!File.Exists(archivePath) || !IsRelease(archivePath)) return false;
        using var archive = ZipFile.OpenRead(archivePath);
        return !archive.Entries.Any(entry => entry.Name == CoreName);
    }

    private static string FindVersion(ZipArchive archive, string archivePath) {
        if (archive.Entries.FirstOrDefault(entry => entry.FullName == "CHANGELOG.md") is { } changes) {
            using var reader = new StreamReader(changes.Open());
            if (Regex.Match(reader.ReadToEnd(), @"^## v?(\d+(?:\.\d+)+)", RegexOptions.Multiline) is { Success: true } heading) return heading.Groups[1].Value;
        }
        return Regex.Match(Path.GetFileName(archivePath), @"-v?(\d+(?:\.\d+)+)").Groups[1].Value;
    }

    private static void Extract(string archivePath, string gameId, string newFolder) {
        using var archive = ZipFile.OpenRead(archivePath);
        var patches = archive.Entries.Where(entry => Regex.IsMatch(entry.FullName.Replace('\\', '/'), $@"(^|/)patches/[^/]+{Regex.Escape(PatchSuffix)}$")).ToList();
        foreach (var entry in archive.Entries.Where(entry => entry.Name != "" && !entry.FullName.Contains(".."))) {
            var path = entry.FullName.Replace('\\', '/');
            var target = Regex.Match(path, $@"(?:^|/)({NeutrinoName}/.+)$") is { Success: true } neutrino ? neutrino.Groups[1].Value
                : Regex.IsMatch(path, $@"(^|/){FolderName}/{Regex.Escape(gameId)}/[^/]+$") ? $"{FolderName}/{entry.Name}"
                : entry.Name == Ps2Launcher.ProgramName || patches.Contains(entry) && (patches.Count == 1 || IsPatchOf(entry, gameId)) ? entry.Name : null;
            if (target == null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(newFolder, target))!);
            entry.ExtractToFile(Path.Combine(newFolder, target), true);
        }
        if (FindVersion(archive, archivePath) is { Length: > 0 } version) File.WriteAllText(Path.Combine(newFolder, VersionName), version);
    }

    private static bool IsPatchOf(ZipArchiveEntry entry, string gameId) {
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd().Contains($"{FolderName}/{gameId}/{CoreName}");
    }

    private static void KeepOtherParts(string folder, string newFolder, string gameId) {
        var isConsoleOnly = !File.Exists(Path.Combine(newFolder, FolderName, CoreName));
        var (corePath, launcherCorePath) = (Path.Combine(isConsoleOnly ? folder : newFolder, FolderName, CoreName), Path.Combine(isConsoleOnly ? newFolder : folder, NeutrinoName, "modules", $"irxme-{gameId}.irx"));
        if (!File.Exists(corePath) || !File.Exists(launcherCorePath) || !File.ReadAllBytes(corePath).AsSpan().SequenceEqual(File.ReadAllBytes(launcherCorePath))) return;
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Where(file => !File.Exists(Path.Combine(newFolder, Path.GetRelativePath(folder, file))))) {
            var copy = Path.Combine(newFolder, Path.GetRelativePath(folder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }
    }

    public static IrxRelease? Import(IReadOnlyList<string> archives, string gameId, out string problem) {
        problem = "";
        var folder = StoreDir(gameId);
        var newFolder = $"{folder}.new";
        try {
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
            Directory.CreateDirectory(Path.Combine(newFolder, FolderName));
            foreach (var archive in archives) Extract(archive, gameId, newFolder);
            KeepOtherParts(folder, newFolder, gameId);
            if (!File.Exists(Path.Combine(newFolder, FolderName, CoreName)))
                throw new InvalidDataException(File.Exists(Path.Combine(newFolder, Ps2Launcher.ProgramName)) ? "add the pcsx2.zip of the same version first" : $"no {CoreName} for {gameId}");
            if (Directory.GetFiles(newFolder, $"*{PatchSuffix}").Length != 1) throw new InvalidDataException("no PCSX2 patch");
            _ = new IrxRelease(newFolder);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.Move(newFolder, folder);
            ParallelLogger.Log($"[INFO] Added the IRX loader from {string.Join(" and ", archives.Select(Path.GetFileName))}");
            return new IrxRelease(folder);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) {
            problem = $"can't be used: {ex.Message.TrimEnd('.')}";
            ParallelLogger.Log($"[ERROR] {string.Join(" and ", archives.Select(Path.GetFileName))} {problem}");
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
            return null;
        }
    }
}
