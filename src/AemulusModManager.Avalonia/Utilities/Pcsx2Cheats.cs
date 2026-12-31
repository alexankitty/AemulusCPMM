using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record IncompatibleCheat(string Name, string? File, List<DisplayedMetadata> Packages);

public class Pcsx2Cheats {
    private const string Patches = "Patches";
    private const string Cheats = "Cheats";
    private const string Enable = "Enable";
    private const string Disable = "Disable";
    private static readonly Dictionary<string, string> GlobalPatches = new() { ["Widescreen 16:9"] = "EnableWideScreenPatches", ["No-Interlacing"] = "EnableNoInterlacingPatches" };

    private readonly Pcsx2Folder _pcsx2;
    private readonly IniFile _settings;
    private readonly Pcsx2Game _game;
    private readonly HashSet<string> _labels;
    private readonly List<string> _files;

    public Pcsx2Cheats(Pcsx2Folder pcsx2, Pcsx2Game game, string cheatsDir, string patchesDir, IEnumerable<string> packages) {
        (_pcsx2, _game, _settings) = (pcsx2, game, new IniFile(pcsx2.GameSettingsPath(game)));
        var own = packages.SelectMany(package => new[] { "cheats", "patches", "cheats_ws" }.Select(folder => (Folder: folder, Path: FileManagement.ResolveCase(package, folder)))).Where(entry => Directory.Exists(entry.Path)).SelectMany(entry => FileManagement.FindFiles(entry.Path, "*.pnach").Where(game.Loads).Select(file => (entry.Folder, File: file))).ToList();
        var usesCheats = IsOn("EnableCheats") || own.Any(entry => entry.Folder == "cheats");
        var cheats = usesCheats ? FilesIn(cheatsDir) : [];
        var patches = FilesIn(patchesDir);
        var cheatLabels = _settings.GetAll(Cheats, Enable).Intersect(cheats.SelectMany(PnachFiles.LabelsIn)).ToHashSet();
        var patchLabels = _settings.GetAll(Patches, Enable).Concat(GlobalPatches.Where(patch => IsOn(patch.Value)).Select(patch => patch.Key)).Except(_settings.GetAll(Patches, Disable)).ToHashSet();
        _files = cheats.Where(file => IsLoaded(file, cheatLabels)).Concat(patches.Where(file => IsLoaded(file, patchLabels))).Where(file => !IsManaged(file)).ToList();
        _labels = cheatLabels.Concat(patchLabels).Except(own.Select(entry => entry.File).Concat(cheats.Concat(patches).Where(IsManaged)).SelectMany(PnachFiles.LabelsIn)).ToHashSet();
    }

    public List<IncompatibleCheat> FindIncompatible(IEnumerable<DisplayedMetadata> packages) => packages.SelectMany(package => (package.incompatibleCheats ?? []).Select(name => name.Trim()).SelectMany(name => Find(name).Select(found => (Package: package, Found: found))))
        .GroupBy(entry => entry.Found).Select(group => new IncompatibleCheat(group.Key.Name, group.Key.File, group.Select(entry => entry.Package).Distinct().ToList())).ToList();

    public void Remove(List<IncompatibleCheat> cheats) {
        foreach (var file in cheats.Select(cheat => cheat.File).OfType<string>()) {
            var target = Path.Combine(AppPaths.DataDir, "Backup", "PCSX2", Path.GetFileName(Path.GetDirectoryName(file)!), Path.GetFileName(file));
            while (File.Exists(target)) target += ".old";
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(file, target);
            ParallelLogger.Log($"[INFO] Moved {Path.GetFileName(file)} to {target}");
        }
        var labels = cheats.Where(cheat => cheat.File == null).Select(cheat => cheat.Name).ToList();
        foreach (var label in labels) {
            _settings.Remove(Patches, Enable, label);
            _settings.Remove(Cheats, Enable, label);
            if (GlobalPatches.TryGetValue(label, out var key) && IsOn(key)) _settings.Add(Patches, Disable, label);
            ParallelLogger.Log($"[INFO] PCSX2: Turned off {label}");
        }
        if (labels.Count > 0) _settings.Save();
        Pcsx2GameSettings.AskForRestart();
    }

    private IEnumerable<(string Name, string? File)> Find(string name) => name.EndsWith(".pnach", StringComparison.OrdinalIgnoreCase)
        ? _files.Where(file => WithoutSerial(Path.GetFileName(file)).Equals(WithoutSerial(name), StringComparison.OrdinalIgnoreCase)).Select(file => (Path.GetFileName(file), (string?)file))
        : _labels.Where(label => label.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(label => (label, (string?)null));

    private string WithoutSerial(string name) => Regex.Replace(name, $"^{Regex.Escape(_game.Serial)}_", "", RegexOptions.IgnoreCase);

    private bool IsOn(string key) => (_settings.GetAll("EmuCore", key).LastOrDefault() ?? _pcsx2.Settings.GetAll("EmuCore", key).LastOrDefault())?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;

    private List<string> FilesIn(string folder) => Directory.Exists(folder) ? FileManagement.FindFiles(folder, "*.pnach", false).Where(file => _game.Loads(file) && (OperatingSystem.IsWindows() || Path.GetFileName(file).Contains(_game.Crc))).ToList() : [];

    private static bool IsLoaded(string file, HashSet<string> labels) => PnachFiles.HasUnlabelled(file) || PnachFiles.LabelsIn(file).Any(labels.Contains);

    private static bool IsManaged(string file) => PnachFiles.IsInstalled(file) || Path.GetFileName(file).Contains(".IrxLoader", StringComparison.OrdinalIgnoreCase);
}
