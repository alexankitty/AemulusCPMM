using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AemulusModManager.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AemulusModManager.Avalonia.ViewModels;

public partial class ConfigWindowViewModel : ObservableObject {
    [ObservableProperty] private string _gameTitle = "";
    [ObservableProperty] private string _outputFolder = "";
    [ObservableProperty] private string _consoleFolder = "";
    [ObservableProperty] private string _exePath = "";
    [ObservableProperty] private string _launcherPath = "";
    [ObservableProperty] private string _cheatsPath = "";
    [ObservableProperty] private string _patchesPath = "";
    [ObservableProperty] private string _pcsx2Path = "";
    [ObservableProperty] private string _defaultCheats = "";
    [ObservableProperty] private string _defaultPatches = "";
    [ObservableProperty] private string _defaultTextures = "";
    [ObservableProperty] private bool _separateFolders;
    [ObservableProperty] private string _texturesPath = "";
    [ObservableProperty] private string _elfPath = "";
    [ObservableProperty] private string _cpkName = "";
    [ObservableProperty] private bool _emptySND;
    [ObservableProperty] private bool _useCpk;
    [ObservableProperty] private bool _createIso;
    [ObservableProperty] private bool _hasIrxLoader;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowOutputFolder))] private bool _buildsBesideIso;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowOutputFolder), nameof(ShowPcsx2Settings), nameof(ShowPcsx2Loader), nameof(ExeHint), nameof(ShowPs3Build), nameof(ShowPs2Folder), nameof(ShowPs3Path))] private bool _buildsForConsole;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ExeHint), nameof(ShowPs2Folder), nameof(ShowPs3Path))] private bool _buildsForPs3;
    [ObservableProperty] private string _ps3Path = "";
    [ObservableProperty] private bool _buildsPs3Disk;
    [ObservableProperty] private bool _buildFinished;
    [ObservableProperty] private bool _buildWarning;
    [ObservableProperty] private bool _updateChangelog;
    [ObservableProperty] private bool _deleteOldVersions;
    [ObservableProperty] private bool _updatesEnabled;
    [ObservableProperty] private bool _updateAll;
    [ObservableProperty] private int _languageIndex;
    [ObservableProperty] private int _cpkFormatIndex;
    [ObservableProperty] private int _versionIndex;

    // Visibility flags per-game
    [ObservableProperty] private bool _showEmptySND;
    [ObservableProperty] private bool _showUseCpk;
    [ObservableProperty] private bool _showLanguage;
    [ObservableProperty] private bool _showExePath;
    [ObservableProperty] private bool _showLauncherPath;
    [ObservableProperty] private bool _showUnpack;
    [ObservableProperty] private bool _showCheatsPath;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPcsx2Settings), nameof(ExeHint), nameof(ShowPs3Build))] private bool _showPcsx2;
    [ObservableProperty] private bool _showPatchesPath;
    [ObservableProperty] private bool _showTexturesPath;
    [ObservableProperty] private bool _showElfPath;
    [ObservableProperty] private bool _showCpkName;
    [ObservableProperty] private bool _showCpkFormat;
    [ObservableProperty] private bool _showVersion;
    [ObservableProperty] private bool _showCreateIso;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPcsx2Loader))] private bool _showIrxLoader;

    public bool ShowOutputFolder => !BuildsBesideIso && !BuildsForConsole;
    public bool ShowPcsx2Settings => ShowPcsx2 && !BuildsForConsole;
    public bool ShowPs3Build => ShowPcsx2 && BuildsForConsole;
    public bool ShowPs2Folder => BuildsForConsole && !BuildsForPs3;
    public bool ShowPs3Path => BuildsForConsole && BuildsForPs3;
    public bool ShowPcsx2Loader => ShowIrxLoader && !BuildsForConsole;
    public string ExeHint => ShowPcsx2Settings ? "Mods are built in the ISO's folder" : ShowPcsx2 ? BuildsForPs3 ? "For the PS3 ISO" : "For Unpack Base Files" : "";
    public string ExeLabel { get; set; } = "Executable Path";
    public string LauncherLabel { get; set; } = "Launcher Path";
    public string CheatsLabel { get; set; } = "Cheats Folder";
    public string TexturesLabel { get; set; } = "Textures Folder";
    public string ElfLabel { get; set; } = "ELF Path";
    public Pcsx2Game Pcsx2Game { get; set; } = Pcsx2Game.Persona3Fes;
    public List<string> Languages { get; set; } = new();
    public List<string> CpkFormats { get; set; } = new();
    public List<string> Versions { get; set; } = new();

    partial void OnHasIrxLoaderChanged(bool value) => BuildsBesideIso = value;

    partial void OnBuildsBesideIsoChanged(bool value) => ShowPcsx2Folders();

    partial void OnBuildsForConsoleChanged(bool value) => ShowPcsx2Folders();

    partial void OnShowPcsx2Changed(bool value) => ShowPcsx2Folders();

    partial void OnSeparateFoldersChanged(bool value) => ShowPcsx2Folders();

    partial void OnPcsx2PathChanged(string value) => ShowPcsx2Folders();

    private record PathField(string Label, string Path, Action<string> Set, bool IsFolder, bool IsShown = true, bool IsWritten = false, bool CanCreate = false);

    private Dictionary<string, string> _knownPaths = new();

    private List<PathField> PathFields => [
        new("Output Folder", OutputFolder, value => OutputFolder = value, true, ShowOutputFolder, true, GameTitle != "Persona 5 Strikers"),
        new("PS2 Folder", ConsoleFolder, value => ConsoleFolder = value, true, ShowPs2Folder, true, true),
        new("Output ISO Path", Ps3Path, value => Ps3Path = value, false, ShowPs3Path, true),
        new(ExeLabel, ExePath, value => ExePath = value, false, ShowExePath),
        new(ElfLabel, ElfPath, value => ElfPath = value, false, ShowElfPath),
        new(LauncherLabel, LauncherPath, value => LauncherPath = value, false, ShowLauncherPath),
        new("PCSX2 Config Folder", Pcsx2Path, value => Pcsx2Path = value, true, ShowPcsx2Settings, true),
        new(CheatsLabel, CheatsPath, value => CheatsPath = value, ShowPcsx2, ShowCheatsPath, true, ShowPcsx2),
        new("Patches Folder", PatchesPath, value => PatchesPath = value, true, ShowPatchesPath, true, true),
        new(TexturesLabel, TexturesPath, value => TexturesPath = value, true, ShowTexturesPath, true, true),
    ];

    public void RememberPaths() => _knownPaths = PathFields.ToDictionary(field => field.Label, field => field.Path);

    public void RestorePaths(IEnumerable<string> labels) {
        foreach (var field in PathFields.Where(field => labels.Contains(field.Label)))
            field.Set(_knownPaths[field.Label]);
    }

    public List<string> FindMissingFolders() => PathFields.Where(field => field.CanCreate && field.IsShown && field.Path != _knownPaths[field.Label]).Select(field => PastedPath.Clean(field.Path))
        .Where(path => Path.IsPathFullyQualified(path) && !Path.Exists(path)).Distinct().ToList();

    public Dictionary<string, string> CheckPaths() {
        var problems = new Dictionary<string, string>();
        foreach (var field in PathFields.Where(field => field.Path != _knownPaths[field.Label])) {
            var path = PastedPath.Clean(field.Path);
            if (field.Label == "PCSX2 Config Folder") path = (Pcsx2Folder.Open(path) ?? Pcsx2Folder.Open(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path))))?.Root ?? path;
            if (field.Label == "Output ISO Path" && path != "" && !Directory.Exists(path) && !path.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) path += ".iso";
            field.Set(path);
            var problem = field.Label != "Output ISO Path" ? PastedPath.FindProblem(path, field.IsFolder, field.IsWritten) : path == "" ? "" : Ps3Iso.FindProblem(path, PastedPath.Clean(ExePath));
            if (problem == "" && path != "" && field.Label == "PCSX2 Config Folder" && Pcsx2Folder.Open(path) == null) problem = $"no inis/PCSX2.ini in {path}";
            if (problem == "" && path != "" && field.Label == "Output Folder" && PastedPath.HoldsHome(path)) problem = $"{path} holds more than mods";
            if (problem != "" && field.IsShown) problems[field.Label] = $"{field.Label}: {problem}";
            else if (problem != "") field.Set(_knownPaths[field.Label]);
        }
        return problems;
    }

    private void ShowPcsx2Folders() {
        if (!ShowPcsx2) return;
        ShowElfPath = ShowOutputFolder;
        ShowLauncherPath = ShowPcsx2Settings;
        ShowCheatsPath = ShowPatchesPath = ShowTexturesPath = ShowPcsx2Settings && SeparateFolders;
        var pcsx2 = Pcsx2Folder.Open(Pcsx2Path);
        DefaultCheats = pcsx2?.Cheats ?? "";
        DefaultPatches = pcsx2?.Patches ?? "";
        DefaultTextures = pcsx2?.TexturesOf(Pcsx2Game) ?? "";
    }
}
