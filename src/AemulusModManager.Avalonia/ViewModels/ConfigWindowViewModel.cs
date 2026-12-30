using System.Collections.Generic;
using AemulusModManager.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AemulusModManager.Avalonia.ViewModels;

public partial class ConfigWindowViewModel : ObservableObject {
    [ObservableProperty] private string _gameTitle = "";
    [ObservableProperty] private string _outputFolder = "";
    [ObservableProperty] private string _exePath = "";
    [ObservableProperty] private string _launcherPath = "";
    [ObservableProperty] private string _cheatsPath = "";
    [ObservableProperty] private string _patchesPath = "";
    [ObservableProperty] private string _pcsx2Path = "";
    [ObservableProperty] private string _defaultCheats = "";
    [ObservableProperty] private string _defaultPatches = "";
    [ObservableProperty] private string _defaultTextures = "";
    [ObservableProperty] private bool _separateFolders;
    [ObservableProperty] private Pcsx2Resolution? _resolution;
    [ObservableProperty] private int _resolutionIndex;
    [ObservableProperty] private string _texturesPath = "";
    [ObservableProperty] private string _elfPath = "";
    [ObservableProperty] private string _cpkName = "";
    [ObservableProperty] private bool _emptySND;
    [ObservableProperty] private bool _useCpk;
    [ObservableProperty] private bool _createIso;
    [ObservableProperty] private bool _advancedLaunchOptions;
    [ObservableProperty] private bool _hasIrxLoader;
    [ObservableProperty] private bool _buildsBesideIso;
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
    [ObservableProperty] private bool _showPcsx2;
    [ObservableProperty] private bool _showPatchesPath;
    [ObservableProperty] private bool _showTexturesPath;
    [ObservableProperty] private bool _showElfPath;
    [ObservableProperty] private bool _showCpkName;
    [ObservableProperty] private bool _showCpkFormat;
    [ObservableProperty] private bool _showVersion;
    [ObservableProperty] private bool _showCreateIso;
    [ObservableProperty] private bool _showAdvancedLaunch;
    [ObservableProperty] private bool _showIrxLoader;

    private string? _resolutionRoot;

    public string ExeHint => ShowPcsx2 ? "With the IRX patch, mods are built in the ISO's folder" : "";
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

    partial void OnBuildsBesideIsoChanged(bool value) => ShowElfPath = ShowPcsx2 && !value;

    partial void OnShowPcsx2Changed(bool value) => ShowPcsx2Folders();

    partial void OnSeparateFoldersChanged(bool value) => ShowPcsx2Folders();

    partial void OnPcsx2PathChanged(string value) => ShowPcsx2Folders();

    partial void OnResolutionChanged(Pcsx2Resolution? value) => ResolutionIndex = value?.Selected ?? -1;

    private void ShowPcsx2Folders() {
        if (!ShowPcsx2) return;
        ShowElfPath = !BuildsBesideIso;
        ShowCheatsPath = ShowPatchesPath = ShowTexturesPath = SeparateFolders;
        var pcsx2 = Pcsx2Folder.Open(Pcsx2Path);
        if (pcsx2 == null || Resolution == null || pcsx2.Root != _resolutionRoot)
            Resolution = pcsx2 == null ? null : new Pcsx2Resolution(pcsx2, Pcsx2Game);
        _resolutionRoot = pcsx2?.Root;
        DefaultCheats = pcsx2?.Cheats ?? "";
        DefaultPatches = pcsx2?.Patches ?? "";
        DefaultTextures = pcsx2?.TexturesOf(Pcsx2Game) ?? "";
    }
}
