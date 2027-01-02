using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.AwbMerging;
using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using AemulusModManager.Avalonia.Utilities;
using FileMerging = AemulusModManager.Avalonia.Utilities.FileMerging;

namespace AemulusModManager.Avalonia.ViewModels;

public partial class MainWindowViewModel : ObservableObject {
    // Serializers
    private readonly XmlSerializer _xsp = new(typeof(Metadata));
    private readonly XmlSerializer _xsm = new(typeof(ModXmlMetadata));
    private readonly XmlSerializer _xp = new(typeof(Packages));

    // State
    public AemulusConfig Config { get; set; } = new();
    private ObservableCollection<Package> _packageList = new();
    private readonly string _exeDir;
    private readonly string _dataDir;
    private readonly string _configPath;

    // Per-game settings (loaded from config)
    public string? ModPath { get; set; }
    public string? GamePath { get; set; }
    public string? LauncherPath { get; set; }
    public string? ElfPath { get; set; }
    public string? CpkLang { get; set; }
    public string? CpkPath { get; set; }
    public string? CheatsPath { get; set; }
    public string? PatchesPath { get; set; }
    public string? Pcsx2Path { get; set; }
    public string? TexturesPath { get; set; }
    public string? ConsolePath { get; set; }
    public string? CpkName { get; set; }
    public string? GameVersion { get; set; }
    public bool EmptySND { get; set; }
    public bool UseCpk { get; set; }
    public bool BuildWarning { get; set; }
    public bool BuildFinished { get; set; }
    public bool UpdateChangelog { get; set; }
    public bool UpdateAll { get; set; }
    public bool UpdatesEnabled { get; set; }
    public bool DeleteOldVersions { get; set; }
    public bool CreateIso { get; set; }

    [ObservableProperty] private string _windowTitle = "Aemulus Package Manager";
    [ObservableProperty] private ObservableCollection<DisplayedMetadata> _displayedPackages = new();
    private List<DisplayedMetadata> _allPackages = new();
    private Dictionary<DisplayedMetadata, HashSet<DisplayedMetadata>> _needed = new();
    private List<DisplayedMetadata> _pinned = new();
    [ObservableProperty] private bool _noPackages;
    [ObservableProperty] private DisplayedMetadata? _selectedPackage;
    [ObservableProperty] private string _selectedGame = "Persona 4 Golden";
    [ObservableProperty]
    private ObservableCollection<string> _gameList = new()
    {
        "Persona 1 (PSP)", "Persona 3 FES", "Persona 3 Portable",
        "Persona 4 Golden", "Persona 4 Golden (Vita)", "Persona 5",
        "Persona 5 Royal (PS4)", "Persona 5 Royal (Switch)",
        "Persona 5 Strikers", "Persona Q", "Persona Q2",
    };
    [ObservableProperty] private ObservableCollection<string> _loadoutItems = new() { "Default", "Add new loadout" };
    [ObservableProperty] private string _selectedLoadout = "Default";
    private string _lastLoadout = "Default";
    private bool _loadoutChanging;
    private bool _starting = true;
    private int _statsRequest;
    private string _neutrinoVersion = "";
    private bool _isLauncherInstalled;
    private const int MaxNamesInQuestion = 5;
    private const int MaxNamesInDelete = 20;
    private const long NeutrinoWork = 200_000_000;
    private const long LaterWork = 2_000_000_000;
    private bool _askedForLoader;
    private bool _checkedLoader;
    private readonly HashSet<string> _addedPackages = new();
    private Task _replacing = Task.CompletedTask;
    private bool _hasIrxLoader;
    private string? IsoDir => File.Exists(GamePath) ? Path.GetDirectoryName(Path.GetFullPath(GamePath)) : null;
    private string? LinkedIso => !BuildsForConsole && _hasIrxLoader && File.Exists(GamePath) && File.ResolveLinkTarget(GamePath, true)?.FullName is { } target && Path.GetDirectoryName(target) != IsoDir ? target : null;
    private string LinkReport => LinkedIso is { } iso ? $"P3F ISO Path is a link. Set it to {iso} for newer PCSX2" : "";
    private string? BuildDir => !BuildsForConsole ? IsoDir : BuildsPs3Iso ? ConsoleFolder.HostDir(Ps3Dir, IrxRelease.GameIdOf(SelectedGame)!) : string.IsNullOrEmpty(ConsolePath) ? null : ConsoleFolder.HostDir(ConsolePath, IrxRelease.GameIdOf(SelectedGame)!);
    private bool BuildsForPs2 => BuildsForConsole && !BuildsPs3Iso;
    private bool BuildsPs3Iso => BuildsForConsole && Config.p3fConfig?.ps3Build == true;
    private string? OutputDir => BuildsPs3Iso ? Path.GetDirectoryName(Ps3Path) : BuildsForConsole ? ConsolePath : _hasIrxLoader ? IsoDir : ModPath;
    private string? HostDir => BuildsForConsole || _hasIrxLoader ? BuildDir : IrxLoader.FindHostDir(ElfPath, GamePath, ModPath);
    private string? BootElf => _hasIrxLoader ? null : ElfPath;
    private string StagingDir => Path.Combine(_dataDir, "Build");
    private string Ps3Dir => Path.Combine(_dataDir, "Ps3Build");
    private string Ps3Path => Config.p3fConfig?.ps3Path ?? "";
    private bool BuildsPs3Disk => Config.p3fConfig?.ps3Disk == true;
    private string _fileStats = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PriorityLabel))] private bool _bottomUpPriority;
    public string PriorityLabel => BottomUpPriority ? "higher priority ▼" : "higher priority ▲";
    [ObservableProperty] private bool _hasPackageSettings;
    [ObservableProperty] private bool _hasIrxSource;
    [ObservableProperty] private bool _hasRebuiltIrx;
    [ObservableProperty] private bool _hasLeftOutFiles;
    [ObservableProperty] private PackageMenu _menu = new([], "");
    public IReadOnlyList<DisplayedMetadata> SelectedPackages { get; set; } = [];
    public Action<IReadOnlyList<DisplayedMetadata>>? SelectPackages;
    public ObservableCollection<LogEntry> ConsoleEntries { get; } = new();
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private List<ModBox> _modBoxes = [];
    [ObservableProperty] private Bitmap? _previewImage;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _showHiddenPackages = false;
    [ObservableProperty] private bool _isBuildEnabled = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanLaunch))] private bool _isUiEnabled = true;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanLaunch))] private bool _buildsForConsole;
    public bool CanLaunch => IsUiEnabled && !BuildsForConsole;
    [ObservableProperty] private bool _isBuilding;
    [ObservableProperty] private string _buildStep = "";
    [ObservableProperty] private double _buildPercent;
    private readonly global::Avalonia.Threading.DispatcherTimer _progressTimer = new(global::Avalonia.Threading.DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
    [ObservableProperty] private string _packageStats = "";
    [ObservableProperty] private global::Avalonia.Media.IBrush _gameAccentColor = global::Avalonia.Media.SolidColorBrush.Parse("#F5E63D");
    private DialogService? _dialogService;
    private FileSystemWatcher? _fileSystemWatcher;
    private readonly HashSet<string> _newPaths = new();
    private readonly Dictionary<string, (int Index, bool WasEnabled)> _deletedPackages = new();
    private bool _isAskingForMods;
    private CancellationTokenSource _cancellationToken = new();
    private bool _updating;
    [ObservableProperty] private bool _darkMode = true;

    // Theme-reactive color properties
    [ObservableProperty] private IBrush _themeBg = SolidColorBrush.Parse("#151515");
    [ObservableProperty] private IBrush _themeSurface = SolidColorBrush.Parse("#202020");
    [ObservableProperty] private IBrush _themeControl = SolidColorBrush.Parse("#303030");
    [ObservableProperty] private IBrush _themeBorder = SolidColorBrush.Parse("#404040");
    [ObservableProperty] private IBrush _themeFg = SolidColorBrush.Parse("#f2f2f2");
    [ObservableProperty] private IBrush _themeMuted = SolidColorBrush.Parse("#9c9c9c");
    [ObservableProperty] private IBrush _themeConsoleBg = SolidColorBrush.Parse("#101010");

    private void ApplyThemeColors() {
        if (DarkMode) {
            ThemeBg = SolidColorBrush.Parse("#151515");
            ThemeSurface = SolidColorBrush.Parse("#202020");
            ThemeControl = SolidColorBrush.Parse("#303030");
            ThemeBorder = SolidColorBrush.Parse("#404040");
            ThemeFg = SolidColorBrush.Parse("#f2f2f2");
            ThemeMuted = SolidColorBrush.Parse("#9c9c9c");
            ThemeConsoleBg = SolidColorBrush.Parse("#101010");
        }
        else {
            ThemeBg = SolidColorBrush.Parse("#f0f0f0");
            ThemeSurface = SolidColorBrush.Parse("#ffffff");
            ThemeControl = SolidColorBrush.Parse("#e0e0e0");
            ThemeBorder = SolidColorBrush.Parse("#cccccc");
            ThemeFg = SolidColorBrush.Parse("#1a1a1a");
            ThemeMuted = SolidColorBrush.Parse("#666666");
            ThemeConsoleBg = SolidColorBrush.Parse("#f8f8f8");
        }
    }
    private static readonly string _appVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0.0";

    public void SetDialogService(DialogService dialogService) {
        _dialogService = dialogService;
    }

    public MainWindowViewModel() {
        _progressTimer.Tick += (_, _) => ShowProgress();
        _exeDir = Utilities.AppPaths.ExeDir;
        _dataDir = Utilities.AppPaths.DataDir;
        _configPath = Utilities.AppPaths.ConfigDir;
        Directory.CreateDirectory(_dataDir);
        Directory.CreateDirectory(_configPath);

        LoadAemulusConfig();
        LoadGameConfig();
        LeftOutFiles.PutBack();
        LoadPackages();
        _starting = false;
        SetupFileSystemWatcher();
        AppendConsole("[INFO] Aemulus Package Manager started (Avalonia cross-platform build)");
        PreviewImage = DarkMode ? _placeholderImage_dark.Value : _placeholderImage_light.Value;
        UpdateGameAccentColor();
    }

    private void SetupFileSystemWatcher() {
        try {
            _fileSystemWatcher = new FileSystemWatcher(_dataDir) {
                Filter = "refresh.aem",
                EnableRaisingEvents = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime
            };
            _fileSystemWatcher.Created += OnRefreshFileCreated;
        }
        catch (Exception ex) {
            AppendConsole($"[WARNING] FileSystemWatcher setup failed: {ex.Message}");
        }
    }

    private async void OnRefreshFileCreated(object sender, FileSystemEventArgs e) {
        var refreshPath = Path.Combine(_dataDir, "refresh.aem");
        if (!File.Exists(refreshPath)) return;

        // Wait for file to be ready
        for (int i = 0; i < 50; i++) {
            try {
                using var fs = File.Open(refreshPath, FileMode.Open, FileAccess.Read, FileShare.None);
                if (fs.Length > 0) break;
            }
            catch (IOException) { await Task.Delay(100); }
        }

        try {
            var game = File.ReadAllText(refreshPath).Trim();
            File.Delete(refreshPath);

            await Task.Run(() => ReplacePackagesXML(game));
            await global::Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(RefreshAfterAdding);
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] FileSystemWatcher handler: {ex.Message}");
        }
    }

    private void ReplacePackagesXML(string? game = null) {
        game ??= SelectedGame;
        var configTemp = Path.Combine(_configPath, "temp");
        if (!Directory.Exists(configTemp)) return;

        foreach (var file in Directory.GetFiles(configTemp)) {
            var destDir = Path.Combine(_configPath, game);
            Directory.CreateDirectory(destDir);
            var dest = Path.Combine(destDir, Path.GetFileName(file));
            try {
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(file, dest);
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to move {file}: {ex.Message}");
            }
        }

        try { Directory.Delete(configTemp, true); } catch { }
    }

    #region Config Loading/Saving

    private void LoadAemulusConfig() {
        var configFile = Path.Combine(_configPath, "Config.xml");
        Directory.CreateDirectory(_configPath);

        if (File.Exists(configFile)) {
            try {
                using var stream = File.OpenRead(configFile);
                var serializer = new XmlSerializer(typeof(AemulusConfig));
                Config = (AemulusConfig?)serializer.Deserialize(stream) ?? new AemulusConfig();
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to load config: {ex.Message}");
                Config = new AemulusConfig();
            }
        }

        BottomUpPriority = Config.bottomUpPriority;
        DarkMode = Config.darkMode;
        ShowHiddenPackages = Config.showHiddenPackages;
        if (!string.IsNullOrEmpty(Config.game))
            SelectedGame = Config.game;

        // Apply theme on startup
        if (Application.Current != null)
            Application.Current.RequestedThemeVariant = DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
        ApplyThemeColors();
    }

    public void UpdateConfig() {
        Config.game = SelectedGame;
        Config.bottomUpPriority = BottomUpPriority;

        Directory.CreateDirectory(_configPath);
        var configFile = Path.Combine(_configPath, "Config.xml");
        try {
            using var stream = File.Create(configFile);
            new XmlSerializer(typeof(AemulusConfig)).Serialize(stream, Config);
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Failed to save config: {ex.Message}");
        }
    }

    private void LoadGameConfig() {
        // Reset optional fields
        CheatsPath = null; PatchesPath = null; Pcsx2Path = null; TexturesPath = null;
        ElfPath = null; CpkName = null; GameVersion = null; ConsolePath = null; BuildsForConsole = false;
        EmptySND = false; UseCpk = false; CreateIso = false;

        switch (SelectedGame) {
            case "Persona 1 (PSP)":
                Config.p1pspConfig ??= new ConfigP1PSP();
                ModPath = Config.p1pspConfig.modDir;
                GamePath = Config.p1pspConfig.isoPath;
                LauncherPath = Config.p1pspConfig.launcherPath;
                TexturesPath = Config.p1pspConfig.texturesPath;
                CheatsPath = Config.p1pspConfig.cheatsPath;
                CreateIso = Config.p1pspConfig.createIso;
                BuildFinished = Config.p1pspConfig.buildFinished;
                BuildWarning = Config.p1pspConfig.buildWarning;
                UpdateChangelog = Config.p1pspConfig.updateChangelog;
                DeleteOldVersions = Config.p1pspConfig.deleteOldVersions;
                UpdatesEnabled = Config.p1pspConfig.updatesEnabled;
                UpdateAll = Config.p1pspConfig.updateAll;
                _lastLoadout = Config.p1pspConfig.lastLoadout ?? "Default";
                break;
            case "Persona 3 FES":
                Config.p3fConfig ??= new ConfigP3F();
                MovePcsx2Paths(Config.p3fConfig);
                ModPath = Config.p3fConfig.modDir;
                GamePath = Config.p3fConfig.isoPath;
                ElfPath = Config.p3fConfig.elfPath;
                LauncherPath = Config.p3fConfig.launcherPath;
                CheatsPath = Config.p3fConfig.cheatsPath;
                PatchesPath = Config.p3fConfig.patchesPath;
                Pcsx2Path = Config.p3fConfig.pcsx2Path;
                TexturesPath = Config.p3fConfig.texturesPath;
                ConsolePath = Config.p3fConfig.consolePath;
                BuildsForConsole = Config.p3fConfig.consoleBuild;
                BuildFinished = Config.p3fConfig.buildFinished;
                BuildWarning = Config.p3fConfig.buildWarning;
                UpdateChangelog = Config.p3fConfig.updateChangelog;
                DeleteOldVersions = Config.p3fConfig.deleteOldVersions;
                UpdatesEnabled = Config.p3fConfig.updatesEnabled;
                UpdateAll = Config.p3fConfig.updateAll;
                _lastLoadout = Config.p3fConfig.lastLoadout ?? "Default";

                break;
            case "Persona 3 Portable":
                Config.p3pConfig ??= new ConfigP3P();
                ModPath = Config.p3pConfig.modDir;
                GamePath = Config.p3pConfig.isoPath;
                LauncherPath = Config.p3pConfig.launcherPath;
                TexturesPath = Config.p3pConfig.texturesPath;
                CheatsPath = Config.p3pConfig.cheatsPath;
                CpkName = Config.p3pConfig.cpkName;
                BuildFinished = Config.p3pConfig.buildFinished;
                BuildWarning = Config.p3pConfig.buildWarning;
                UpdateChangelog = Config.p3pConfig.updateChangelog;
                DeleteOldVersions = Config.p3pConfig.deleteOldVersions;
                UpdatesEnabled = Config.p3pConfig.updatesEnabled;
                UpdateAll = Config.p3pConfig.updateAll;
                _lastLoadout = Config.p3pConfig.lastLoadout ?? "Default";

                break;
            case "Persona 4 Golden":
                Config.p4gConfig ??= new ConfigP4G();
                ModPath = Config.p4gConfig.modDir;
                GamePath = Config.p4gConfig.exePath;
                LauncherPath = Config.p4gConfig.reloadedPath;
                EmptySND = Config.p4gConfig.emptySND;
                UseCpk = Config.p4gConfig.useCpk;
                CpkLang = Config.p4gConfig.cpkLang;
                BuildFinished = Config.p4gConfig.buildFinished;
                BuildWarning = Config.p4gConfig.buildWarning;
                UpdateChangelog = Config.p4gConfig.updateChangelog;
                DeleteOldVersions = Config.p4gConfig.deleteOldVersions;
                UpdatesEnabled = Config.p4gConfig.updatesEnabled;
                UpdateAll = Config.p4gConfig.updateAll;
                _lastLoadout = Config.p4gConfig.lastLoadout ?? "Default";
                break;
            case "Persona 4 Golden (Vita)":
                Config.p4gVitaConfig ??= new ConfigP4GVita();
                ModPath = Config.p4gVitaConfig.modDir;
                CpkName = Config.p4gVitaConfig.cpkName;
                BuildFinished = Config.p4gVitaConfig.buildFinished;
                BuildWarning = Config.p4gVitaConfig.buildWarning;
                UpdateChangelog = Config.p4gVitaConfig.updateChangelog;
                DeleteOldVersions = Config.p4gVitaConfig.deleteOldVersions;
                UpdatesEnabled = Config.p4gVitaConfig.updatesEnabled;
                UpdateAll = Config.p4gVitaConfig.updateAll;
                _lastLoadout = Config.p4gVitaConfig.lastLoadout ?? "Default";

                break;
            case "Persona 5":
                Config.p5Config ??= new ConfigP5();
                ModPath = Config.p5Config.modDir;
                GamePath = Config.p5Config.gamePath;
                LauncherPath = Config.p5Config.launcherPath;
                CpkName = Config.p5Config.CpkName;
                BuildFinished = Config.p5Config.buildFinished;
                BuildWarning = Config.p5Config.buildWarning;
                UpdateChangelog = Config.p5Config.updateChangelog;
                DeleteOldVersions = Config.p5Config.deleteOldVersions;
                UpdatesEnabled = Config.p5Config.updatesEnabled;
                UpdateAll = Config.p5Config.updateAll;
                _lastLoadout = Config.p5Config.lastLoadout ?? "Default";
                break;
            case "Persona 5 Royal (PS4)":
                Config.p5rConfig ??= new ConfigP5R();
                ModPath = Config.p5rConfig.modDir;
                CpkName = Config.p5rConfig.cpkName;
                CpkLang = Config.p5rConfig.language;
                GameVersion = Config.p5rConfig.version;
                BuildFinished = Config.p5rConfig.buildFinished;
                BuildWarning = Config.p5rConfig.buildWarning;
                UpdateChangelog = Config.p5rConfig.updateChangelog;
                DeleteOldVersions = Config.p5rConfig.deleteOldVersions;
                UpdatesEnabled = Config.p5rConfig.updatesEnabled;
                UpdateAll = Config.p5rConfig.updateAll;
                _lastLoadout = Config.p5rConfig.lastLoadout ?? "Default";

                break;
            case "Persona 5 Royal (Switch)":
                Config.p5rSwitchConfig ??= new ConfigP5RSwitch();
                ModPath = Config.p5rSwitchConfig.modDir;
                GamePath = Config.p5rSwitchConfig.gamePath;
                LauncherPath = Config.p5rSwitchConfig.launcherPath;
                CpkLang = Config.p5rSwitchConfig.language;
                BuildFinished = Config.p5rSwitchConfig.buildFinished;
                BuildWarning = Config.p5rSwitchConfig.buildWarning;
                UpdateChangelog = Config.p5rSwitchConfig.updateChangelog;
                DeleteOldVersions = Config.p5rSwitchConfig.deleteOldVersions;
                UpdatesEnabled = Config.p5rSwitchConfig.updatesEnabled;
                UpdateAll = Config.p5rSwitchConfig.updateAll;
                _lastLoadout = Config.p5rSwitchConfig.lastLoadout ?? "Default";
                break;
            case "Persona 5 Strikers":
                Config.p5sConfig ??= new ConfigP5S();
                ModPath = Config.p5sConfig.modDir;
                BuildFinished = Config.p5sConfig.buildFinished;
                BuildWarning = Config.p5sConfig.buildWarning;
                UpdateChangelog = Config.p5sConfig.updateChangelog;
                DeleteOldVersions = Config.p5sConfig.deleteOldVersions;
                UpdatesEnabled = Config.p5sConfig.updatesEnabled;
                UpdateAll = Config.p5sConfig.updateAll;
                _lastLoadout = Config.p5sConfig.lastLoadout ?? "Default";
                break;
            case "Persona Q":
                Config.pqConfig ??= new ConfigPQ();
                ModPath = Config.pqConfig.modDir;
                GamePath = Config.pqConfig.ROMPath;
                LauncherPath = Config.pqConfig.launcherPath;
                BuildFinished = Config.pqConfig.buildFinished;
                BuildWarning = Config.pqConfig.buildWarning;
                UpdateChangelog = Config.pqConfig.updateChangelog;
                DeleteOldVersions = Config.pqConfig.deleteOldVersions;
                UpdatesEnabled = Config.pqConfig.updatesEnabled;
                UpdateAll = Config.pqConfig.updateAll;
                _lastLoadout = Config.pqConfig.lastLoadout ?? "Default";
                break;
            case "Persona Q2":
                Config.pq2Config ??= new ConfigPQ2();
                ModPath = Config.pq2Config.modDir;
                GamePath = Config.pq2Config.ROMPath;
                LauncherPath = Config.pq2Config.launcherPath;
                BuildFinished = Config.pq2Config.buildFinished;
                BuildWarning = Config.pq2Config.buildWarning;
                UpdateChangelog = Config.pq2Config.updateChangelog;
                DeleteOldVersions = Config.pq2Config.deleteOldVersions;
                UpdatesEnabled = Config.pq2Config.updatesEnabled;
                UpdateAll = Config.pq2Config.updateAll;
                _lastLoadout = Config.pq2Config.lastLoadout ?? "Default";
                break;
        }

        IsBuildEnabled = !string.IsNullOrEmpty(ModPath);
    }

    #endregion

    #region Package Management

    private void LoadPackages() {
        var packagesDir = Path.Combine(_dataDir, "Packages", SelectedGame);
        Directory.CreateDirectory(packagesDir);

        // Load loadout list
        var loadouts = new Utilities.Loadouts(SelectedGame).LoadoutItems;
        if (_lastLoadout == loadouts[^1] || !loadouts.Contains(_lastLoadout))
            _lastLoadout = loadouts.Contains("Default") ? "Default" : loadouts[0];
        _loadoutChanging = true;
        if (!loadouts.SequenceEqual(LoadoutItems))
            LoadoutItems = loadouts;
        SelectedLoadout = _lastLoadout;
        _loadoutChanging = false;

        // Load saved package list
        var loadoutFile = Path.Combine(_configPath, SelectedGame, $"{SelectedLoadout}.xml");

        _packageList = new ObservableCollection<Package>();
        _deletedPackages.Clear();
        _addedPackages.Clear();
        if (File.Exists(loadoutFile)) {
            try {
                using var stream = File.OpenRead(loadoutFile);
                var packages = (Packages?)_xp.Deserialize(stream);
                if (packages?.packages != null)
                    _packageList = new ObservableCollection<Package>(packages.packages);
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to load packages: {ex.Message}");
            }
        }

        // Build displayed packages
        RefreshPackageList();
    }

    public void RefreshPackageList() {
        var packagesDir = Path.Combine(_dataDir, "Packages", SelectedGame);
        Directory.CreateDirectory(packagesDir);
        var tempDisplayed = new List<DisplayedMetadata>();

        // Remove deleted packages
        foreach (var package in _packageList.ToList()) {
            if (!Directory.Exists(Path.Combine(packagesDir, package.path))) {
                _packageList.Remove(package);
                continue;
            }

            var xmlPath = FileManagement.ResolveCase(packagesDir, package.path, "Package.xml");
            if (File.Exists(xmlPath)) {
                try {
                    using var stream = File.OpenRead(xmlPath);
                    var metadata = (Metadata?)_xsp.Deserialize(stream);
                    if (metadata != null) {
                        package.id = metadata.id;
                        var dm = InitDisplayedMetadata(metadata);
                        dm.enabled = package.enabled;
                        dm.hidden = package.hidden;
                        dm.path = package.path;
                        tempDisplayed.Add(dm);
                    }
                }
                catch (Exception ex) {
                    AppendConsole($"[ERROR] Invalid Package.xml for {package.path} ({ex.Message})");
                }
            }
            else {
                var dm = new DisplayedMetadata { name = package.path, path = package.path, enabled = package.enabled, hidden = package.hidden };
                tempDisplayed.Add(dm);
            }
        }

        // Add new packages from directory
        var known = new Lazy<HashSet<string>>(FindPathsInLoadouts);
        foreach (var dir in Directory.GetDirectories(packagesDir)) {
            var dirName = Path.GetFileName(dir);
            if (_packageList.Any(x => x.path == dirName))
                continue;

            var xmlPath = FileManagement.ResolveCase(dir, "Package.xml");
            Metadata? metadata = null;
            if (File.Exists(xmlPath)) {
                try {
                    using var stream = File.OpenRead(xmlPath);
                    metadata = (Metadata?)_xsp.Deserialize(stream);
                }
                catch (Exception ex) {
                    AppendConsole($"[ERROR] Invalid Package.xml for {dirName} ({ex.Message})");
                }
            }

            if (metadata == null) {
                metadata = new Metadata { name = dirName, id = dirName.Replace(" ", "").ToLower() };
                // Create Package.xml
                try {
                    // Check for Mod Compendium structure
                    var modXml = FileManagement.ResolveCase(dir, "Mod.xml");
                    if (File.Exists(modXml) && Directory.Exists(FileManagement.ResolveCase(dir, "Data"))) {
                        AppendConsole($"[INFO] Converting {dirName} from Mod Compendium structure...");
                        using var modStream = File.OpenRead(modXml);
                        var modMeta = (ModXmlMetadata?)_xsm.Deserialize(modStream);
                        PackageInstaller.MoveDirectory(FileManagement.ResolveCase(dir, "Data"), dir);
                        if (modMeta != null) {
                            metadata.id = (modMeta.Author?.ToLower().Replace(" ", "") ?? "") + "."
                                        + (modMeta.Title?.ToLower().Replace(" ", "") ?? "");
                            metadata.author = modMeta.Author ?? "";
                            metadata.version = modMeta.Version ?? "";
                            metadata.link = modMeta.Url ?? "";
                            metadata.description = modMeta.Description ?? "";
                        }
                    }

                    if (IrxRelease.GameIdOf(SelectedGame) is { } gameId && !IrxPlugins.FindIn(FileManagement.ResolveCase(dir, IrxRelease.FolderName, gameId)).Any()) metadata.irxSource = IrxBuilder.FindOwnSource(dir);
                    using var writeStream = File.Create(FileManagement.ResolveCase(dir, "Package.xml"));
                    _xsp.Serialize(writeStream, metadata);
                }
                catch (Exception ex) {
                    AppendConsole($"[ERROR] Couldn't create Package.xml for {dirName} ({ex.Message})");
                }
            }

            var newPackage = new Package {
                id = metadata.id,
                path = dirName,
                name = metadata.name,
                link = metadata.link
            };
            var wasDeleted = _deletedPackages.Remove(metadata.id ?? "", out var deleted);
            newPackage.enabled = deleted.WasEnabled;
            if (!PackageInstaller.IsOldCopy(dirName) && !known.Value.Contains(dirName)) _addedPackages.Add(dirName);
            _packageList.Insert(wasDeleted ? Math.Clamp(deleted.Index, 0, _packageList.Count) : _packageList.Count, newPackage);

            var displayedMeta = InitDisplayedMetadata(metadata);
            displayedMeta.enabled = deleted.WasEnabled;
            displayedMeta.path = dirName;
            tempDisplayed.Add(displayedMeta);
        }

        var irxGameId = IrxRelease.GameIdOf(SelectedGame);
        if (irxGameId != null)
            foreach (var package in tempDisplayed)
                package.type = PackageType.Find(Path.Combine(packagesDir, package.path), irxGameId, IrxBuilder.ParseSource(package.irxSource) != null);

        var order = _packageList.Select(package => package.path).ToList();
        _allPackages = tempDisplayed.OrderBy(package => order.IndexOf(package.path)).ToList();
        NoPackages = _allPackages.Count == 0;
        UpdateLoaderState();
        ApplySearch();
        SavePackages();
        UpdateStats();
        _ = AskAboutPackages();
    }

    public DisplayedMetadata InitDisplayedMetadata(Metadata m) {
        var dm = new DisplayedMetadata {
            name = m.name,
            id = m.id,
            author = m.author,
            version = m.version,
            description = m.description,
            link = m.link,
            skippedVersion = m.skippedVersion,
            replaces = m.replaces,
            depends = m.depends,
            optdepends = m.optdepends,
            conflicts = m.conflicts,
            incompatibleCheats = m.incompatibleCheats,
            irxSource = m.irxSource,
            platform = m.platform
        };
        return dm;
    }

    private void SavePackages() {
        var loadoutFile = Path.Combine(_configPath, SelectedGame, $"{SelectedLoadout}.xml");
        Directory.CreateDirectory(Path.Combine(_configPath, SelectedGame));
        try {
            var packages = new Packages { packages = new ObservableCollection<Package>(_packageList) };
            using var stream = File.Create(loadoutFile);
            _xp.Serialize(stream, packages);
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Failed to save packages: {ex.Message}");
        }
        UpdateDependencies();
        ShowStats();
    }

    public void UpdatePackages() {
        SavePackages();
    }

    public void TogglePackageEnabled(DisplayedMetadata package, bool enabled) => TogglePackages([package], enabled);

    public void TogglePackages(IReadOnlyList<DisplayedMetadata> packages, bool enabled) {
        if (!enabled) packages = packages.Union(_allPackages.Where(other => packages.Any(package => NeedEachOther(package, other)))).ToList();
        packages = packages.Where(package => enabled ? package.canToggle : package.neededBy.All(packages.Contains)).ToList();
        foreach (var package in packages)
            package.enabled = enabled;
        var paths = packages.Select(package => package.path).ToHashSet();
        var changed = _packageList.Where(p => paths.Contains(p.path) && p.enabled != enabled).ToList();
        if (changed.Count == 0) return;
        foreach (var p in changed)
            p.enabled = enabled;
        UpdatePackages();
        if (enabled) AskForNeededMods(changed.Select(package => package.path));
    }

    public void MovePackages(IReadOnlyList<DisplayedMetadata> packages, DisplayedMetadata target, bool after) {
        var moved = DisplayedPackages.Where(packages.Contains).Except(_pinned).ToList();
        if (_pinned.Contains(target)) {
            var others = DisplayedPackages.Except(_pinned).Except(moved).ToList();
            if (others.Count == 0) return;
            (target, after) = (BottomUpPriority ? others[0] : others[^1], !BottomUpPriority);
        }
        if (moved.Count == 0 || moved.Contains(target)) return;

        // Avalonia DataGrid does not handle ObservableCollection.Move correctly -
        // use Remove + Insert so it gets separate Remove/Add CollectionChanged events.
        foreach (var list in new IList<DisplayedMetadata>[] { DisplayedPackages, _allPackages }) {
            foreach (var package in moved)
                list.Remove(package);
            var index = list.IndexOf(target) + (after ? 1 : 0);
            foreach (var package in moved)
                list.Insert(index++, package);
        }

        // Rebuild package list order
        var order = _allPackages.Select(p => p.path).ToList();
        _packageList = new ObservableCollection<Package>(_packageList.OrderBy(p => (uint)order.IndexOf(p.path)));
        SavePackages();
        SelectPackages?.Invoke(moved);
    }

    private void MoveSelection(bool toEnd) {
        var others = DisplayedPackages.Except(SelectedPackages).Except(_pinned).ToList();
        if (others.Count > 0) MovePackages(SelectedPackages, toEnd ? others[^1] : others[0], toEnd);
    }

    [RelayCommand]
    private void MoveToTop() => MoveSelection(false);

    [RelayCommand]
    private void MoveToBottom() => MoveSelection(true);

    [RelayCommand]
    private void TurnOn() => TogglePackages(SelectedPackages, true);

    [RelayCommand]
    private void TurnOff() => TogglePackages(SelectedPackages, false);

    #endregion

    #region Commands

    [RelayCommand]
    private void SwapPriority() {
        BottomUpPriority = !BottomUpPriority;
        UpdateConfig();
        AppendConsole($"[INFO] Priority set to {(BottomUpPriority ? "bottom-up" : "top-down")}");
    }

    [RelayCommand]
    private void ChangeGame() {
        _fileStats = "";
        Config.game = SelectedGame;
        UpdateConfig();
        LoadGameConfig();
        LoadPackages();
        UpdateGameAccentColor();
        AppendConsole($"[INFO] Switched to {SelectedGame}");
    }

    partial void OnSelectedGameChanged(string value) {
        if (!_starting) ChangeGame();
    }

    partial void OnSelectedLoadoutChanged(string value) {
        if (_loadoutChanging) return;
        if (value == "Add new loadout") {
            AppendConsole("[INFO] Creating new loadout...");
            _loadoutChanging = true;
            _ = HandleNewLoadoutAsync();

            return;
        }
        if (!string.IsNullOrEmpty(value)) {
            _lastLoadout = value;
            ApplyLastLoadoutConfig();
            UpdateConfig();
            LoadPackages();
            AppendConsole($"[INFO] Switched to loadout {value}");
        }
    }

    private async Task HandleNewLoadoutAsync() {
        // _loadoutChanging is already true from OnSelectedLoadoutChanged
        try {
            if (_dialogService == null) {
                SelectedLoadout = _lastLoadout;
                return;
            }
            var window = new Views.CreateEditLoadoutWindow(_dialogService.DialogWindow, SelectedGame, _lastLoadout, false);
            await window.ShowDialog(_dialogService.OwnerWindow);
            var name = window.ResultName?.Trim() ?? "";
            if (string.IsNullOrEmpty(name)) {
                SelectedLoadout = _lastLoadout;
                return;
            }
            var loadoutFile = Path.Combine(_configPath, SelectedGame, $"{name}.xml");
            // If we got a name but the file doesn't exist, create a clean loadout.
            if (!File.Exists(loadoutFile)) {
                Directory.CreateDirectory(Path.GetDirectoryName(loadoutFile)!);
                var empty = new Packages { packages = new ObservableCollection<Package>() };
                using var stream = File.Create(loadoutFile);
                _xp.Serialize(stream, empty);
            }

            SelectedLoadout = name;
            _lastLoadout = name;
            ApplyLastLoadoutConfig();
            UpdateConfig();
            _loadoutChanging = false;
            LoadPackages();
            AppendConsole($"[INFO] Created loadout {name}");
        }
        finally {
            _loadoutChanging = false;
        }
    }

    private bool IsGameIso(string path) => !string.IsNullOrEmpty(GamePath) && Path.GetFullPath(path).Equals(Path.GetFullPath(GamePath), StringComparison.OrdinalIgnoreCase);

    private static void PatchPspEboot(string folder) {
        var eboot = FileManagement.ResolveCase(folder, "PSP_GAME/SYSDIR/EBOOT.BIN");
        if (!File.Exists(eboot)) return;
        var count = PspEboot.OpenFilesByName(eboot);
        if (count > 0) ParallelLogger.Log($"[INFO] Patched {count} file lookups");
        if (count < 0) ParallelLogger.Log("[WARNING] EBOOT.BIN is encrypted, the game may not start");
    }

    private void CreatePspIso(string modPath) {
        var folder = Path.Combine(modPath, "Persona 1 (PSP)");
        var iso = Path.Combine(modPath, "P1PSP.iso");
        if (!File.Exists(FileManagement.ResolveCase(folder, "UMD_DATA.BIN"))) {
            ParallelLogger.Log("[ERROR] Couldn't create the ISO (no base files). Use Unpack Base Files in config");
            return;
        }
        if (IsGameIso(iso)) {
            ParallelLogger.Log($"[ERROR] Couldn't create the ISO ({iso} is your original)");
            return;
        }
        ParallelLogger.Log($"[INFO] Creating {iso}...");
        PspIso.Create(folder, iso);
        ParallelLogger.Log("[INFO] Finished creating the ISO");
    }

    private async Task<bool> CheckPrebuilds(List<string> packages) {
        var names = ExternalTools.FindModsWithoutWine(packages).Select(mod => Path.GetFileName(mod)).ToList();
        if (names.Count == 0) return true;
        AppendConsole($"[ERROR] Nothing was built. Wine is missing for {string.Join(", ", names)}");
        if (_dialogService != null)
            await _dialogService.ShowNotification($"Nothing was built. Install Wine or turn off:\n- {string.Join("\n- ", names)}", true, "Wine Missing");
        return false;
    }

    private bool MakesCpk => SelectedGame is "Persona 5" or "Persona 5 Royal (Switch)" or "Persona 4 Golden (Vita)" or "Persona Q2" or "Persona Q"
        || SelectedGame == "Persona 5 Royal (PS4)" && Config.p5rConfig?.cpkName != "bind"
        || SelectedGame == "Persona 3 Portable" && Config.p3pConfig?.cpkName != "bind";

    private void PlanBuild(List<string> packages) {
        var game = SelectedGame;
        if (game == "Persona 5 Strikers") {
            BuildProgress.Plan((BuildSteps.Restoring, BuildProgress.FileWork), (BuildSteps.Copying, global::AemulusModManager.Utilities.KT.Merger.WorkOf(packages)), (BuildSteps.FileLists, BuildProgress.ScriptWork));
            return;
        }
        var copied = packages.Sum(package => binMerge.WorkOf(package, game));
        var textures = binMerge.TextureWorkOf(packages);
        if (game == "Persona 1 (PSP)") {
            var original = BuildProgress.WorkOf(Path.Combine(_dataDir, "Original", game));
            BuildProgress.Plan((BuildSteps.Removing, BuildProgress.FileWork), (BuildSteps.Copying, copied), (BuildSteps.Unchanged, original), (BuildSteps.Patches, BinaryPatcher.WorkOf(packages)), (BuildSteps.Textures, textures), (BuildSteps.Iso, CreateIso ? original : 0));
            return;
        }
        var path = GetOutputPath(game);
        var (sounds, archives) = binMerge.FindMergeWork(packages, game);
        var gameId = IrxRelease.GameIdOf(game);
        BuildProgress.Plan(
            (BuildSteps.Scripts, FileMerging.FlowMerger.WorkOf(packages)),
            (BuildSteps.Messages, FileMerging.ScriptCompiler.MergeWorkOf(packages, "*.bmd", game) + FileMerging.ScriptCompiler.MergeWorkOf(packages, "*.pm1", game)),
            (BuildSteps.Removing, binMerge.RestartWorkOf(path, game, CpkLang ?? "")),
            (BuildSteps.Sounds, sounds),
            (BuildSteps.Copying, copied),
            (BuildSteps.Patches, BinaryPatcher.WorkOf(packages)),
            (BuildSteps.TexturePatches, SpdPatcher.WorkOf(packages)),
            (BuildSteps.Archives, archives),
            (BuildSteps.Tables, HasFolder(packages, "tblpatches") ? tblPatch.WorkOf(packages) : 0),
            (BuildSteps.Irx, gameId == null ? 0 : IrxPlugins.WorkOf(packages, gameId, FindLoader())),
            (BuildSteps.Neutrino, BuildsForPs2 ? NeutrinoWork : 0),
            (BuildSteps.Textures, textures),
            (BuildSteps.Movies, game == "Persona 3 Portable" ? binMerge.FmvWorkOf(packages) : 0),
            (BuildSteps.GameCpk, game == "Persona 4 Golden" && HasFolder(packages, "preappfile") ? PreappfileAppend.WorkOf(Path.GetDirectoryName(path)!, CpkLang ?? "") : 0),
            (BuildSteps.Cpk, MakesCpk ? copied : 0),
            (BuildSteps.Moving, _hasIrxLoader ? IsoFolder.OldWork(BuildDir!) + copied : 0),
            (BuildSteps.Iso, BuildsPs3Iso ? Ps3Iso.WorkOf(GamePath!) + (BuildsPs3Disk ? 2 : 1) * copied : 0));
    }

    private void ShowProgress() {
        IsBuilding = BuildProgress.IsRunning;
        BuildStep = BuildProgress.Step;
        BuildPercent = BuildProgress.Percent;
    }

    [RelayCommand]
    private async Task Build() {
        AppendConsole($"[INFO] Building for {SelectedGame}...");
        IsBuildEnabled = false;
        IsUiEnabled = false;
        _progressTimer.Start();
        try {
            UpdateLoaderState();
            if (BuildsForConsole && !await PrepareConsoleBuild()) return;
            await GetNeededMods(_allPackages.Where(IsInUse).Select(package => package.path).ToList(), false);
            await AskAboutConflicts();
            using var leftOut = LeaveOutFiles();
            if (BuildsForConsole) await AskForPnachPlugin();
            else await AskAboutCheats();
            if (_hasIrxLoader && BuildDir == null) {
                AppendConsole("[ERROR] ISO path not set or doesn't exist");
                if (_dialogService != null)
                    await _dialogService.ShowNotification("Set P3F ISO Path in config.", true, "ISO Missing");
                return;
            }
            if (!_hasIrxLoader && (string.IsNullOrEmpty(ModPath) || !Directory.Exists(ModPath))) {
                AppendConsole("[ERROR] Output folder not set or doesn't exist. Please configure it first.");
                return;
            }

            ModPath ??= "";
            if (!await CheckStrikersFolder()) return;

            // Check for base files and unpack if needed
            if (!await EnsureBaseFilesExist())
                return;

            // Build package list (paths to enabled package dirs)
            var packages = new List<string>();
            var game = SelectedGame;
            var assemblyLocation = _dataDir;
            foreach (var m in _packageList.ToList()) {
                if (!IsOn(m)) continue;
                if (m.hidden)
                    ParallelLogger.Log($"[INFO] Skipping {m.path} (hidden)");
                else if (PlatformProblemOf(m) is { Length: > 0 } problem) {
                    if (!BuildsForConsole) ParallelLogger.Log($"[WARNING] Skipping {m.path}: {problem}");
                }
                else if (NeedsLoader(m))
                    ParallelLogger.Log($"[WARNING] Skipping {m.path}: No IRX Patch Present");
                else {
                    packages.Add(Path.Combine(assemblyLocation, "Packages", game, m.path ?? ""));
                    ParallelLogger.Log($"[INFO] Using {m.path} in loadout");
                    if (_allPackages.Any(other => other.path == m.path && other.irxProblem == IrxProblem.NotBuilt)) ParallelLogger.Log($"[WARNING] {m.path}: IRX Not Built");
                    // P4G auto-detect CPK structure
                    if (game == "Persona 4 Golden" && !UseCpk) {
                        var pkgDir = Path.Combine(assemblyLocation, "Packages", game, m.path ?? "");
                        if ((CpkLang != null && Directory.Exists(FileManagement.ResolveCase(pkgDir, Path.GetFileNameWithoutExtension(CpkLang))))
                            || Directory.Exists(FileManagement.ResolveCase(pkgDir, "movie"))
                            || Directory.Exists(FileManagement.ResolveCase(pkgDir, "preappfile"))) {
                            ParallelLogger.Log($"[WARNING] {m.path} is using CPK folder paths, setting Use CPK Structure to true");
                            UseCpk = true;
                        }
                    }
                }
            }
            WarnAboutDependencies();
            _neutrinoVersion = "";
            _isLauncherInstalled = false;
            var consoleReport = BuildsForConsole ? LeaveOutPcsx2Mods(packages) : "";
            if (!await CheckPrebuilds(packages)) return;
            LeaveIsoFolder();
            if (_hasIrxLoader && Directory.Exists(StagingDir))
                Directory.Delete(StagingDir, true);
            ClearPs3Dir();
            if (!BottomUpPriority)
                packages.Reverse();

            if (packages.Count == 0) {
                AppendConsole("[WARNING] No packages enabled in loadout, emptying output folder...");
                var emptyPath = GetOutputPath(game);

                // BuildWarning confirmation
                if (BuildWarning && !_hasIrxLoader && Directory.Exists(emptyPath) && Directory.EnumerateFileSystemEntries(emptyPath).Any()) {
                    if (_dialogService != null) {
                        var yes = await _dialogService.ShowNotification(
                            $"Confirm DELETING THE ENTIRE CONTENTS of {emptyPath} before building?", false);
                        if (!yes) {
                            ParallelLogger.Log("[INFO] Cancelled build");
                            return;
                        }
                    }
                }

                // Delete old CPK/ISO files
                DeleteOldBuildOutputs(game);

                // Empty output folder
                BuildProgress.Plan((BuildSteps.Removing, BuildProgress.FileWork), (BuildSteps.Irx, BuildProgress.FileWork), (BuildSteps.Neutrino, BuildsForPs2 ? NeutrinoWork : 0));
                await Task.Run(() => {
                    if (game == "Persona 5 Strikers")
                        global::AemulusModManager.Utilities.KT.Merger.Restart(emptyPath);
                    else if (game == "Persona Q2" || game == "Persona Q")
                        binMerge.Restart(emptyPath, EmptySND, game, CpkLang ?? "", true);
                    else
                        binMerge.Restart(emptyPath, EmptySND, game, CpkLang ?? "");
                });
                var emptyLoader = await InstallIrxPlugins(packages);
                await Task.Run(() => {
                    InstallPcsx2Files(packages, emptyLoader);
                    InstallPpssppFiles(packages);
                    if (_hasIrxLoader)
                        IsoFolder.Clear(BuildDir!);
                    if (BuildsPs3Iso)
                        Ps3Iso.Delete(Ps3Path);
                });
                BuildProgress.Stop();
                AppendConsole("[INFO] Finished emptying output folder!");
                if (BuildFinished && _dialogService != null)
                    await _dialogService.ShowNotification($"Finished emptying output folder!{NeutrinoReport}{ConsoleReport}{consoleReport}");
                return;
            }

            // BuildWarning confirmation for full build
            var buildPath = GetOutputPath(game);
            if (BuildWarning && !_hasIrxLoader && Directory.Exists(buildPath) && Directory.EnumerateFileSystemEntries(buildPath).Any()) {
                if (_dialogService != null) {
                    var yes = await _dialogService.ShowNotification(
                        $"Confirm DELETING THE ENTIRE CONTENTS of {buildPath} before building?", false);
                    if (!yes) {
                        ParallelLogger.Log("[INFO] Cancelled build");
                        return;
                    }
                }
            }

            AppendConsole($"[INFO] {packages.Count} packages enabled for merge");

            var buildTimer = System.Diagnostics.Stopwatch.StartNew();
            await Task.Run(() => PlanBuild(packages));

            if (game == "Persona 5 Strikers") {
                // P5S uses KT Merger
                await Task.Run(() => {
                    var path = ModPath;
                    global::AemulusModManager.Utilities.KT.Merger.Restart(path);
                    global::AemulusModManager.Utilities.KT.Merger.Merge(packages, path);
                    global::AemulusModManager.Utilities.KT.Merger.Patch(path);
                });
            }
            else if (game == "Persona 1 (PSP)") {
                // P1PSP: simpler path
                await Task.Run(() => {
                    var path = Path.Combine(ModPath, "Persona 1 (PSP)", "PSP_GAME");
                    Directory.CreateDirectory(path);
                    binMerge.Restart(path, EmptySND, game, CpkLang ?? "");
                    binMerge.Unpack(packages, path, UseCpk, CpkLang ?? "", game);
                    // Copy unchanged files from Original
                    var origDir = Path.Combine(assemblyLocation, "Original", "Persona 1 (PSP)");
                    if (Directory.Exists(origDir)) {
                        ParallelLogger.Log("[INFO] Adding unchanged files...");
                        BuildProgress.Begin(BuildSteps.Unchanged, BuildProgress.WorkOf(origDir));
                        foreach (var file in Directory.GetFiles(origDir, "*.*", SearchOption.AllDirectories)) {
                            var relPath = Path.GetRelativePath(origDir, file);
                            BuildProgress.Add(BuildProgress.FileWork);
                            if (relPath == BaseFiles.MarkerName) continue;
                            var binPath = Path.Combine(ModPath, "Persona 1 (PSP)", relPath);
                            Directory.CreateDirectory(Path.GetDirectoryName(binPath)!);
                            if (!File.Exists(binPath))
                                BuildProgress.Copy(file, binPath, false);
                            else BuildProgress.Add(new FileInfo(file).Length);
                        }
                    }
                    if (HasFolder(packages, "binarypatches"))
                        BinaryPatcher.Patch(packages, Path.Combine(ModPath, "Persona 1 (PSP)"), UseCpk, CpkLang ?? "", game);
                    PatchPspEboot(Path.Combine(ModPath, "Persona 1 (PSP)"));
                });
                await Task.Run(() => InstallPpssppFiles(packages));
                if (CreateIso) await Task.Run(() => CreatePspIso(ModPath));
            }
            else {
                // Standard build pipeline for all other games
                var path = GetOutputPath(game);
                Directory.CreateDirectory(path);

                // FlowMerger/BmdMerger/PM1Merger - cross-platform CLI-based script merging
                string? scriptLang = game.Contains("Persona 5 Royal")
                    ? (game == "Persona 5 Royal (Switch)" ? Config.p5rSwitchConfig?.language : Config.p5rConfig?.language)
                    : null;

                using var scripts = new FileMerging.MergedScripts();
                await Task.Run(() => {
                    FileMerging.ScriptCompiler.RestoreBackups(packages);
                    FileMerging.FlowMerger.Merge(packages, game, scriptLang, scripts);
                    FileMerging.BmdMerger.Merge(packages, game, scriptLang, scripts);
                    FileMerging.PM1Merger.Merge(packages, game, scriptLang, scripts);
                });

                await Task.Run(() => {
                    binMerge.Restart(path, EmptySND, game, CpkLang ?? "");
                    var soundFiles = binMerge.StampSoundFiles(path);
                    AwbMerger.Merge(packages, game, path);
                    binMerge.Unpack(packages, path, UseCpk, CpkLang ?? "", game, scripts);

                    if (HasFolder(packages, "binarypatches"))
                        BinaryPatcher.Patch(packages, path, UseCpk, CpkLang ?? "", game);
                    if (HasFolder(packages, "spdpatches"))
                        SpdPatcher.Patch(packages, path, UseCpk, CpkLang ?? "", game);

                    binMerge.Merge(path, game);
                    binMerge.RecordSoundFiles(path, game, soundFiles);
                });

                // TBL patching
                if (HasFolder(packages, "tblpatches")) {
                    var tblLang = CpkLang ?? "";
                    if (game == "Persona 5 Royal (Switch)") {
                        tblLang = (Config.p5rSwitchConfig?.language ?? "English") switch {
                            "English" => "EN",
                            "Spanish" => "ES",
                            "French" => "FR",
                            "German" => "DE",
                            "Italian" => "IT",
                            _ => "EN"
                        };
                    }
                    await Task.Run(() => tblPatch.Patch(packages, path, UseCpk, tblLang, game));
                }

                // Game-specific post-processing
                var irxLoader = await InstallIrxPlugins(packages);
                await Task.Run(() => InstallPcsx2Files(packages, irxLoader));

                if (game == "Persona 3 Portable") {
                    await Task.Run(() => {
                        binMerge.LoadFMVs(packages, Config.p3pConfig?.modDir ?? ModPath);
                        InstallPpssppFiles(packages);
                    });
                }

                if (game == "Persona 4 Golden" && HasFolder(packages, "preappfile")) {
                    await Task.Run(() => {
                        PreappfileAppend.Append(Path.GetDirectoryName(path)!, CpkLang ?? "");
                        PreappfileAppend.Validate(Path.GetDirectoryName(path)!, CpkLang ?? "");
                    });
                }

                // CPK creation for games that need it
                if (MakesCpk)
                    await Task.Run(() => binMerge.MakeCpk(path));

                if (game == "Persona 4 Golden" && File.Exists(Path.Combine(ModPath, "patches", "BGME_Base.patch"))
                    && File.Exists(Path.Combine(ModPath, "patches", "BGME_Main.patch")))
                    ParallelLogger.Log("[WARNING] BGME_Base.patch and BGME_Main.patch found in your patches folder which will result in no music in battles.");
            }

            // P3F uppercase
            if (game == "Persona 3 FES")
                await Task.Run(() => global::AemulusModManager.Utilities.KT.Merger.UpperAll(GetOutputPath(game)));
            if (_hasIrxLoader)
                await PublishToIsoFolder();
            if (BuildsForPs2)
                ConsoleFolder.Check(BuildDir!);
            var ps3Report = BuildsPs3Iso ? await BuildPs3Iso() : "";
            leftOut.Dispose();
            BuildProgress.Stop();

            buildTimer.Stop();
            ParallelLogger.Log($"[INFO] Finished Building in {Math.Round((double)buildTimer.ElapsedMilliseconds / 1000, 2)}s!");

            if (BuildFinished && _dialogService != null)
                await _dialogService.ShowNotification($"Finished Building!{NeutrinoReport}{ConsoleReport}{ps3Report}{consoleReport}\n\n{LinkReport}".TrimEnd());
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Build failed: {ex}");
            ParallelLogger.Log($"[ERROR] {ex.StackTrace}");
        }
        finally {
            _progressTimer.Stop();
            BuildProgress.Stop();
            ShowProgress();
            ClearPs3Dir();
            IsBuildEnabled = true;
            IsUiEnabled = true;
            UpdateDependencies();
        }
    }

    private Pcsx2Folder? FindPcsx2() => Pcsx2Folder.Open(Pcsx2Path) ?? Pcsx2Folder.Find(LauncherPath, CheatsPath);

    private static string FolderOr(string? path, string? defaultPath) => (string.IsNullOrEmpty(path) ? defaultPath : path) ?? "";

    private static void MovePcsx2Paths(ConfigP3F config) {
        var pcsx2 = string.IsNullOrEmpty(config.pcsx2Path) ? Pcsx2Folder.Find(config.launcherPath, config.cheatsPath) : null;
        if (pcsx2 == null) {
            if (string.IsNullOrEmpty(config.pcsx2Path + config.patchesPath) && Path.GetFileName(Path.TrimEndingDirectorySeparator(config.cheatsWSPath)) != "cheats_ws")
                config.patchesPath = config.cheatsWSPath;
            return;
        }
        string DropDefault(string path, string defaultPath) => string.IsNullOrEmpty(path) || Path.GetFullPath(Path.TrimEndingDirectorySeparator(path)) == Path.GetFullPath(defaultPath) ? "" : path;
        config.pcsx2Path = pcsx2.Root;
        config.cheatsPath = DropDefault(config.cheatsPath, pcsx2.Cheats);
        config.texturesPath = DropDefault(config.texturesPath, pcsx2.TexturesOf(Pcsx2Game.Persona3Fes));
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(config.cheatsWSPath)) is not ("" or "cheats_ws") && DropDefault(config.cheatsWSPath, pcsx2.Cheats) != "")
            config.patchesPath = DropDefault(config.cheatsWSPath, pcsx2.Patches);
    }

    private void InstallPcsx2Files(List<string> packages, IrxRelease? irxLoader) {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        if (gameId == null) return;
        if (BuildsForConsole) {
            PnachPlugin.Install(packages, Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes, gameId, HostDir!, irxLoader);
            return;
        }
        var pcsx2 = FindPcsx2();
        var cheatsDir = FolderOr(CheatsPath, pcsx2?.Cheats);
        var patchesDir = FolderOr(PatchesPath, pcsx2?.Patches);
        PnachFiles.Clean(new[] { cheatsDir, patchesDir, Config.p3fConfig?.cheatsWSPath });
        var pcsx2Game = Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes;
        var pnaches = new PnachFiles();
        pnaches.Install(packages, pcsx2Game, cheatsDir, patchesDir, irxLoader);
        var settings = new List<Pcsx2Setting>();
        if (pnaches.HasCheats) settings.Add(Pcsx2GameSettings.Cheats);
        if (pnaches.HasPatches) settings.Add(Pcsx2GameSettings.AutoAspectRatio);
        if (irxLoader == null && (_hasIrxLoader || packages.Count > 0)) settings.Add(Pcsx2GameSettings.HostFs);
        if (pcsx2 != null)
            Pcsx2GameSettings.Apply(pcsx2, pcsx2Game, gameId, settings, pnaches);
        if (pcsx2 != null && irxLoader != null)
            IrxLoader.KeepOn(irxLoader, pcsx2);
        MovieOverlay.Update(HostDir, gameId, LauncherPath, pcsx2, pcsx2Game);
        var texturesDir = FolderOr(TexturesPath, pcsx2?.TexturesOf(pcsx2Game));
        binMerge.LoadTextures(texturesDir == "" ? new List<string>() : packages, texturesDir, SelectedGame);
        if (pnaches.IsIncomplete || HasFolder(packages, "texture_override") && texturesDir == "")
            ParallelLogger.Log("[ERROR] PCSX2 Config Folder not found. Skipped cheats, patches and textures");
    }

    private void KeepHostFsOn() {
        if (FindPcsx2() is not { } pcsx2) return;
        if (FindInstalledLoader() is { } loader) {
            IrxLoader.KeepOn(loader, pcsx2);
            return;
        }
        if (!_hasIrxLoader && !(Directory.Exists(ModPath) && IsoFolder.HasGameFolders(ModPath))) return;
        try {
            Pcsx2GameSettings.Keep(pcsx2, Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes, IrxRelease.GameIdOf(SelectedGame)!, Pcsx2GameSettings.HostFs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't turn on HostFS in {pcsx2.Root} ({ex.Message})");
        }
    }

    private void InstallPpssppFiles(List<string> packages) {
        if (SelectedGame is not ("Persona 1 (PSP)" or "Persona 3 Portable")) return;
        var cheats = SelectedGame == "Persona 1 (PSP)" ? new[] { "ULUS10432.ini" } : new[] { "ULUS10512.ini", "ULES01523.ini" };
        PspCheats.Install(packages, FolderOr(CheatsPath, FindCheatIni(ModPath!, cheats)), SelectedGame);
        var hasTextures = Directory.Exists(TexturesPath);
        binMerge.LoadTextures(hasTextures ? packages : new List<string>(), TexturesPath ?? "", SelectedGame);
        if (!hasTextures && HasFolder(packages, "texture_override"))
            ParallelLogger.Log("[ERROR] Please set up Textures Path in config to copy over textures");
    }

    private IrxRelease? FindInstalledLoader() {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        var release = gameId == null ? null : IrxRelease.Load(gameId);
        var pcsx2 = FindPcsx2();
        return release != null && pcsx2 != null && IrxLoader.IsInstalled(release, pcsx2) ? release : null;
    }

    private async Task<List<string>> GetLoaderArchives(string folder) {
        var problem = "";
        try {
            if (await IrxDownload.FindNewest(Config.p3fConfig?.irxLoaderUrl) is { } download) {
                ParallelLogger.Log($"[INFO] Downloading the IRX loader {download.Version}");
                return await download.Fetch(folder);
            }
            problem = "has no release yet";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException) {
            ParallelLogger.Log($"[WARNING] Couldn't download the IRX loader ({ex.Message})");
            problem = "couldn't be downloaded";
        }
        if (_dialogService == null || !await _dialogService.ShowNotification($"PS2-IRX-ME {problem}.\n\nPick its zip?", false, "IRX Loader")) return new();
        return await _dialogService.ShowOpenFileDialog("Select PS2-IRX-ME Release", "Zip archive", "*.zip") is { } picked ? [picked] : new();
    }

    private async Task CheckForLoaderUpdate() {
        if (_dialogService == null || _checkedLoader || !UpdatesEnabled || IrxRelease.GameIdOf(SelectedGame) == null || FindLoader() is not { } loader) return;
        _checkedLoader = true;
        try {
            if (await IrxDownload.FindNewest(Config.p3fConfig?.irxLoaderUrl) is not { Version: not "" } newest || newest.Version == Config.p3fConfig?.irxLoaderSkipped || loader.Version != "" && !PackageVersion.IsNewer(newest.Version, loader.Version)) return;
            if (await _dialogService.ShowNotification($"A new version of ps2-irx-me is available.\n{(loader.Version == "" ? "Unknown" : loader.Version)} → {newest.Version}\nUpdate?", false, "IRX Loader")) {
                await InstallIrxLoader(true);
                return;
            }
            Config.p3fConfig!.irxLoaderSkipped = newest.Version;
            UpdateConfig();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) {
            ParallelLogger.Log($"[INFO] Couldn't check for a newer IRX loader ({ex.Message})");
        }
    }

    public async Task<bool> InstallIrxLoader(bool replace) {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        if (gameId == null) return false;
        var pcsx2 = BuildsForConsole ? null : FindPcsx2();
        if (pcsx2 == null && !BuildsForConsole) {
            ParallelLogger.Log("[ERROR] PCSX2 Config Folder not found. Set it in config");
            return false;
        }
        var folder = Directory.CreateTempSubdirectory("aemulus-irx-").FullName;
        try {
            var release = replace ? null : IrxRelease.Load(gameId);
            if (release == null) {
                var archives = await GetLoaderArchives(folder);
                if (archives.Count == 0) return false;
                release = IrxRelease.Import(archives, gameId, out var problem);
                if (release == null && _dialogService != null) await _dialogService.ShowNotification($"{Path.GetFileName(archives[0])} {problem}", true, "IRX Loader");
            }
            if (release == null || pcsx2 != null && !IrxLoader.Install(release, pcsx2)) return false;
        }
        finally {
            Directory.Delete(folder, true);
        }
        if (BuildsForConsole) UpdateLoaderState();
        else SetLoaderDeclined(false);
        return true;
    }

    private async Task<string> AddLoader(string archive) {
        if (IrxRelease.GameIdOf(SelectedGame) is not { } gameId) return "is an IRX loader. Add it in Persona 3 FES";
        if (IrxRelease.Import([archive], gameId, out var problem) is not { } release) return problem;
        var pcsx2 = BuildsForConsole ? null : FindPcsx2();
        if (pcsx2 != null && !IrxLoader.Install(release, pcsx2)) return "couldn't be installed. Check log for details";
        if (pcsx2 != null) SetLoaderDeclined(false);
        else UpdateLoaderState();
        if (pcsx2 == null && !BuildsForConsole) return "was added. Set PCSX2 Config Folder in config";
        if (_dialogService != null) await _dialogService.ShowNotification($"{Path.GetFileName(archive)} was installed.", true, "IRX Loader");
        return "";
    }

    public void RemoveIrxLoader() {
        var release = FindInstalledLoader();
        if (release != null)
            IrxLoader.Uninstall(release, FindPcsx2()!);
        SetLoaderDeclined(true);
        LeaveIsoFolder();
    }

    public bool IsLoaderInPcsx2 => FindInstalledLoader() != null;

    private IrxRelease? FindLoader() => BuildsForConsole ? IrxRelease.Load(IrxRelease.GameIdOf(SelectedGame)!) : FindInstalledLoader();

    private bool HasPcsx2Loader() {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        var pcsx2 = FindPcsx2();
        return FindInstalledLoader() != null || gameId != null && pcsx2 != null && IsoDir != null && IrxLoader.IsSetUpByHand(pcsx2, Path.Combine(IsoDir, IrxRelease.FolderName, gameId));
    }

    private bool NeedsLoader(Package package) => _allPackages.Any(other => other.path == package.path && other.needsLoader);

    private string PlatformProblemOf(Package package) => _allPackages.FirstOrDefault(other => other.path == package.path)?.platformProblem ?? "";

    private void UpdateLoaderState() {
        _hasIrxLoader = BuildsForConsole ? FindLoader() != null : HasPcsx2Loader();
        foreach (var package in _allPackages) {
            package.needsLoader = !_hasIrxLoader && package.type?.HasPlugins == true;
            package.platformProblem = IrxRelease.GameIdOf(SelectedGame) == null ? "" : PackagePlatform.FindProblem(package.platform, BuildsForConsole);
        }
        UpdateIrxProblems();
        if (IsUiEnabled)
            IsBuildEnabled = BuildsForConsole || _hasIrxLoader || !string.IsNullOrEmpty(ModPath);
        UpdateDependencies();
        ShowStats();
    }

    private List<DependencyCheck> FindUnmetDependencies(DisplayedMetadata package) => Dependencies.Check(package.depends, package, _allPackages).Where(check => !check.IsMet).ToList();

    private void UpdateIrxProblems() {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        var loader = gameId == null || !_hasIrxLoader ? null : FindLoader();
        foreach (var package in _allPackages) {
            package.irxProblem = loader == null || package.type?.HasPlugins != true ? IrxProblem.None : FindIrxProblem(package, loader, gameId!);
            package.irxWarning = package.irxProblem switch {
                IrxProblem.NeedsNewerLoader => "Needs a newer IRX loader",
                IrxProblem.NeedsRebuild => "Made for an older IRX loader",
                IrxProblem.OtherGame => "IRX is for another game",
                IrxProblem.NotBuilt => "Not built yet",
                _ => "",
            };
        }
    }

    private static IrxProblem FindIrxProblem(DisplayedMetadata package, IrxRelease loader, string gameId, IEnumerable<string> plugins) {
        var worst = IrxProblem.None;
        foreach (var plugin in plugins) {
            var problem = IrxCompatibility.Find(plugin, loader, gameId);
            if (RebuiltIrx.Find(plugin) is { } rebuilt) {
                var rebuiltProblem = IrxCompatibility.Find(rebuilt, loader, gameId);
                if (rebuiltProblem != IrxProblem.None && problem == IrxProblem.None) {
                    RebuiltIrx.Remove(plugin);
                    ParallelLogger.Log($"[INFO] {package.name}: rebuilt {Path.GetFileName(plugin)} is incompatible, using the original");
                }
                else problem = rebuiltProblem;
            }
            if (worst == IrxProblem.None) worst = problem;
        }
        return worst;
    }

    private IrxProblem FindIrxProblem(DisplayedMetadata package, IrxRelease loader, string gameId) => IsUnbuilt(package) ? IrxProblem.NotBuilt : FindIrxProblem(package, loader, gameId, IrxFilesOf(package));

    private string PluginDirOf(DisplayedMetadata package) => FileManagement.ResolveCase(PackageDirOf(package), IrxRelease.FolderName, IrxRelease.GameIdOf(SelectedGame)!);

    private bool IsUnbuilt(DisplayedMetadata package) => IrxBuilder.ParseSource(package.irxSource) != null && (IrxFilesOf(package).Count == 0 || IrxPlugins.FindUnbuilt(PluginDirOf(package)).Count > 0);

    private List<string> IrxFilesOf(DisplayedMetadata package) => IrxRelease.GameIdOf(SelectedGame) is { } gameId ? IrxPlugins.FindIn(PluginDirOf(package)).ToList() : new();

    private async Task ResolveIrxProblem(DisplayedMetadata package) {
        if (_dialogService == null) return;
        if (package.irxProblem == IrxProblem.NeedsNewerLoader) {
            if (await _dialogService.ShowNotification($"{package.name} needs a newer IRX loader.\n\nInstall one?", false, "Outdated IRX Loader")) await InstallIrxLoader(true);
            return;
        }
        if (IrxBuilder.ParseSource(package.irxSource) != null) await RebuildIrxOf(package);
        else await _dialogService.ShowNotification($"{package.name} needs an update for this IRX loader.", true, "Incompatible IRX");
    }

    [RelayCommand]
    private async Task RebuildIrx() {
        if (SelectedPackage != null) await RebuildIrxOf(SelectedPackage);
    }

    [RelayCommand]
    private void UseOriginalIrx() {
        if (SelectedPackage == null) return;
        foreach (var plugin in IrxFilesOf(SelectedPackage))
            RebuiltIrx.Remove(plugin);
        AppendConsole($"[INFO] {SelectedPackage.name} uses its original IRX");
        HasRebuiltIrx = false;
        UpdateLoaderState();
    }

    private async Task RebuildIrxOf(DisplayedMetadata package) {
        if (_dialogService == null || IrxRelease.GameIdOf(SelectedGame) is not { } gameId) return;
        if (IrxBuilder.ParseSource(package.irxSource) is not { } source) {
            await _dialogService.ShowNotification($"Invalid IRX source: {package.irxSource}", true, "Rebuild IRX");
            return;
        }
        if (FindLoader() is not { } loader) {
            await _dialogService.ShowNotification("Install the IRX loader first.", true, "Rebuild IRX");
            return;
        }
        var isUnbuilt = IsUnbuilt(package);
        var title = isUnbuilt ? "Build IRX" : "Rebuild IRX";
        var question = $"{(isUnbuilt ? "Build" : "Rebuild")} {package.name} from {source.Address}? Only if you trust its author.";
        if (!await _dialogService.ShowNotification(question, false, title)) return;

        IsUiEnabled = false;
        IsBuildEnabled = false;
        var workDir = Directory.CreateTempSubdirectory("aemulus-irx-").FullName;
        try {
            var download = source.DownloadUrl == null ? null : await DownloadWithProgress(source.DownloadUrl, Path.Combine(workDir, $"source{Path.GetExtension(source.DownloadUrl)}"), $"{package.name} source");
            var plugins = IrxFilesOf(package);
            var unbuilt = IrxPlugins.FindUnbuilt(PluginDirOf(package));
            var folders = await Task.Run(() => {
                var folder = IrxBuilder.PrepareSource(source, PackageDirOf(package), download, workDir);
                if (unbuilt.Count > 0) return unbuilt.Select(plugin => (Plugin: (string?)plugin, Folder: IrxBuilder.FindSource(plugin, unbuilt.Count == 1, folder, workDir))).ToList();
                if (plugins.Count == 0) return IrxBuilder.FindPlugins(source, folder, workDir).Select(found => (Plugin: (string?)null, Folder: found)).ToList() is { Count: > 0 } all ? all : throw IrxBuilder.NoSource(package.name, folder);
                var used = plugins.Where(plugin => plugins.Count == 1 || IrxBuilder.IsIn(plugin, folder) || IrxCompatibility.Find(plugin, loader, gameId) != IrxProblem.None).DefaultIfEmpty(plugins[0]);
                return used.Select(plugin => (Plugin: (string?)plugin, Folder: IrxBuilder.FindSource(plugin, plugins.Count == 1, folder, workDir))).ToList();
            });
            await Task.Run(() => {
                var built = folders.Select(entry => (Original: entry.Plugin, Built: IrxBuilder.Build(entry.Plugin, entry.Folder, gameId, workDir))).ToList();
                foreach (var (_, file) in built.Where(entry => IrxCompatibility.Find(entry.Built, loader, gameId) != IrxProblem.None))
                    throw new InvalidDataException($"{Path.GetFileName(file)} needs a newer {(IrxCompatibility.Find(file, loader, gameId) == IrxProblem.NeedsRebuild ? "Aemulus" : "IRX loader")}");
                foreach (var (original, file) in built.Where(entry => !isUnbuilt))
                    RebuiltIrx.Add(original!, file);
                if (isUnbuilt) IrxBuilder.AddTo(PluginDirOf(package), built.Select((entry, index) => (entry.Built, folders[index].Folder)));
                IrxBuilder.RemoveOldCompiler();
            });
            AppendConsole($"[INFO] {(isUnbuilt ? "Built" : "Rebuilt")} {package.name}'s IRX");
            if (isUnbuilt) RefreshPackageList();
            await _dialogService.ShowNotification($"{package.name} was {(isUnbuilt ? "built" : "rebuilt")}.", true, title);
        }
        catch (OperationCanceledException) {
            AppendConsole("[INFO] Cancelled rebuilding the IRX");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException) {
            AppendConsole($"[ERROR] Couldn't build {package.name}'s IRX ({ex.Message})");
            await _dialogService.ShowNotification($"{package.name} couldn't be built: {ex.Message}", true, title);
        }
        finally {
            Directory.Delete(workDir, true);
            IsUiEnabled = true;
            HasRebuiltIrx = SelectedPackage != null && IrxFilesOf(SelectedPackage).Any(plugin => RebuiltIrx.Find(plugin) != null);
            UpdateLoaderState();
        }
    }

    private async Task<string> DownloadWithProgress(string url, string path, string name) {
        using var cancellation = new CancellationTokenSource();
        using var client = new HttpClient();
        var box = _dialogService!.CreateProgressBox(cancellation);
        box.Title = $"{name} Download";
        AppendConsole($"[INFO] Downloading {url}");
        await _dialogService.UpdateProgress(box, 0, $"Downloading {name}", "");
        await _dialogService.ShowProgressBox(box);
        try {
            await using var file = File.Create(path);
            var progress = new Progress<DownloadProgress>(value => _ = _dialogService.UpdateProgress(box, value.Percentage, $"Downloading {name}...", $"{Math.Round(value.Percentage * 100)}% of {AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(value.TotalBytes)}"));
            await client.DownloadAsync(url, file, name, progress, cancellation.Token);
            return path;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) {
            throw new HttpRequestException("download timed out");
        }
        finally {
            await _dialogService.CloseProgressBox(box);
        }
    }

    private bool IsOn(Package package) => package.enabled || _allPackages.Any(other => other.path == package.path && other.enabled);

    private static bool IsInUse(DisplayedMetadata package) => package.enabled && !package.hidden && !package.isUnusable;

    private List<Conflict> FindAllConflicts() => Dependencies.FindConflicts(_allPackages.Where(IsInUse).ToList(), PackageDirOf);

    private List<Conflict> FindConflicts() {
        var conflicts = FindAllConflicts();
        var leftOut = FindLeftOut(conflicts);
        return conflicts.Where(conflict => !leftOut.Any(other => other.Covers(conflict))).ToList();
    }

    private List<Conflict> FindLeftOut(List<Conflict> conflicts) => conflicts.Where(conflict => conflict.CanLeaveOut && FindAnswer(conflict)?.leaveOut == true).ToList();

    private ConflictAnswer? FindAnswer(Conflict conflict) {
        var wanted = MakeAnswer(conflict, true);
        return Config.conflictAnswers.FirstOrDefault(answer => (answer.game, answer.package, answer.other, answer.file, answer.fix) == (wanted.game, wanted.package, wanted.other, wanted.file, wanted.fix));
    }

    private ConflictAnswer MakeAnswer(Conflict conflict, bool leaveOut) => new() { game = SelectedGame, package = Dependencies.KeyOf(conflict.Package), other = Dependencies.KeyOf(conflict.Other), file = (conflict.File ?? "").Replace('\\', '/').ToLowerInvariant(), fix = conflict.Fix == Conflict.Disable ? Conflict.Disable : null, leaveOut = leaveOut };

    private void SaveAnswers(List<Conflict> conflicts, bool leaveOut) {
        foreach (var conflict in conflicts) {
            if (FindAnswer(conflict) is { } old) Config.conflictAnswers.Remove(old);
            Config.conflictAnswers.Add(MakeAnswer(conflict, leaveOut));
        }
        UpdateConfig();
        UpdateDependencies();
    }

    private async Task AskAboutConflicts() {
        if (_dialogService == null) return;
        List<Conflict> FindUnanswered(bool canLeaveOut) => FindConflicts().Where(conflict => conflict.File != null && conflict.CanLeaveOut == canLeaveOut && FindAnswer(conflict) == null).ToList();
        var disabling = FindUnanswered(false);
        if (disabling.Count > 0 && !await AskToTurnOff(disabling)) SaveAnswers(disabling, false);
        var conflicts = FindUnanswered(true);
        if (conflicts.Count > 0) SaveAnswers(conflicts, await AskToLeaveOut(conflicts));
    }

    private async Task<bool> AskToLeaveOut(List<Conflict> conflicts) {
        var files = conflicts.GroupBy(conflict => (conflict.Other, conflict.File)).Select(group => $"{group.Key.File} in {group.Key.Other.name} conflicts with {JoinNames(group.Select(conflict => conflict.Package.name).Distinct().ToList())}{string.Concat(group.Select(conflict => conflict.Reason.TrimEnd('.')).Where(reason => reason != "").Distinct().Select(reason => $"\n{reason}"))}").ToList();
        return await _dialogService!.ShowNotification($"{string.Join("\n\n", files)}\n\nLeave {(files.Count == 1 ? "it" : "them")} out while both are on?", false, "File Conflict");
    }

    private async Task AskAboutCheats() {
        var used = _allPackages.Where(IsInUse).ToList();
        if (_dialogService == null || IrxRelease.GameIdOf(SelectedGame) == null || used.All(package => (package.incompatibleCheats ?? []).Count == 0) || FindPcsx2() is not { } pcsx2) return;
        ConflictAnswer MakeAnswer(IncompatibleCheat cheat, DisplayedMetadata package) => new() { game = SelectedGame, package = Dependencies.KeyOf(package), other = "PCSX2", file = cheat.Name.ToLowerInvariant() };
        bool IsKept(IncompatibleCheat cheat) => cheat.Packages.Select(package => MakeAnswer(cheat, package)).All(wanted => Config.conflictAnswers.Any(answer => (answer.game, answer.package, answer.other, answer.file) == (wanted.game, wanted.package, wanted.other, wanted.file)));
        string Describe(IncompatibleCheat cheat) => $"{cheat.Name} in PCSX2 is incompatible with {JoinNames(cheat.Packages.Select(package => package.name).ToList())}";
        try {
            var installed = new Pcsx2Cheats(pcsx2, Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes, FolderOr(CheatsPath, pcsx2.Cheats), FolderOr(PatchesPath, pcsx2.Patches), used.Select(PackageDirOf));
            var found = installed.FindIncompatible(used);
            foreach (var cheat in found.Where(IsKept)) ParallelLogger.Log($"[WARNING] {Describe(cheat)}");
            var cheats = found.Where(cheat => !IsKept(cheat)).ToList();
            if (cheats.Count == 0) return;
            var (files, labels) = (cheats.Where(cheat => cheat.File != null).Select(cheat => cheat.Name).Distinct().ToList(), cheats.Where(cheat => cheat.File == null).Select(cheat => cheat.Name).ToList());
            var question = labels.Count == 0 ? "Remove?" : files.Count == 0 ? "Turn off?" : $"Remove {JoinNames(files)} and turn off {JoinNames(labels)}?";
            var problems = cheats.Select(Describe).Distinct().ToList();
            var message = problems.Count == 1 ? $"{problems[0]}. {question}" : $"{string.Join('\n', problems)}\n\n{question}";
            if (await _dialogService.ShowNotification(message, false, problems.Count == 1 ? "Incompatible Cheat" : "Incompatible Cheats")) {
                installed.Remove(cheats);
                return;
            }
            Config.conflictAnswers.AddRange(cheats.SelectMany(cheat => cheat.Packages.Select(package => MakeAnswer(cheat, package))));
            UpdateConfig();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't change the cheats in PCSX2 ({ex.Message})");
        }
    }

    private static string JoinNames(List<string> names) => names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";

    private LeftOutFiles LeaveOutFiles() {
        var leftOut = FindLeftOut(FindAllConflicts());
        foreach (var group in leftOut.GroupBy(conflict => (conflict.Other, conflict.File)))
            ParallelLogger.Log($"[INFO] Left out {group.Key.File} from {group.Key.Other.name} (conflicts with {JoinNames(group.Select(conflict => conflict.Package.name).ToList())})");
        return LeftOutFiles.Take(leftOut.Select(conflict => (PackageDirOf(conflict.Other), conflict.File!)).Distinct());
    }

    [RelayCommand]
    private void UseLeftOutFiles() {
        var leftOut = FindLeftOut(FindAllConflicts()).Where(conflict => conflict.Other == SelectedPackage).ToList();
        if (leftOut.Count == 0) return;
        SaveAnswers(leftOut, false);
        AppendConsole($"[INFO] {SelectedPackage!.name} uses all its files");
    }

    private bool NeedEachOther(DisplayedMetadata package, DisplayedMetadata other) => package != other && _needed.TryGetValue(package, out var needed) && needed.Contains(other) && _needed[other].Contains(package);

    private void UpdateNeeded() {
        var chosen = _packageList.Where(package => package.enabled).Select(package => package.path).ToHashSet();
        _needed = Dependencies.FindNeeded(_allPackages, _allPackages.Where(package => chosen.Contains(package.path)).ToHashSet());
        foreach (var package in _allPackages) {
            package.neededBy = _needed.Where(entry => entry.Value.Contains(package) && !_needed[package].Contains(entry.Key)).Select(entry => entry.Key).ToList();
            package.enabled = chosen.Contains(package.path) || _needed.ContainsKey(package);
        }
        ArrangeList();
    }

    private List<DisplayedMetadata> ArrangePackages() {
        var pinned = new List<DisplayedMetadata>();
        var used = _allPackages.Where(IsInUse).ToList();
        void Pin(DisplayedMetadata package) {
            if (package.type != PackageType.Irx || !package.isNeeded || pinned.Contains(package)) return;
            foreach (var needed in Dependencies.FindAllNeeded(package, used, true).Where(other => !Dependencies.FindAllNeeded(other, used, true).Contains(package)))
                Pin(needed);
            pinned.Add(package);
        }
        foreach (var package in BottomUpPriority ? _allPackages : Enumerable.Reverse(_allPackages))
            Pin(package);
        _pinned = pinned;
        var others = _allPackages.Except(pinned);
        return (BottomUpPriority ? pinned.Concat(others) : others.Concat(Enumerable.Reverse(pinned))).ToList();
    }

    private void ArrangeList() {
        var moved = _pinned;
        var packages = ArrangePackages().Where(DisplayedPackages.Contains).ToList();
        if (packages.Count < DisplayedPackages.Count || packages.SequenceEqual(DisplayedPackages)) return;
        var selected = SelectedPackages;
        foreach (var package in moved.Union(_pinned))
            DisplayedPackages.Remove(package);
        for (var i = 0; i < packages.Count; i++)
            if (i == DisplayedPackages.Count || DisplayedPackages[i] != packages[i]) DisplayedPackages.Insert(i, packages[i]);
        SelectPackages?.Invoke(selected);
    }

    partial void OnBottomUpPriorityChanged(bool value) => ArrangeList();

    private void UpdateDependencies() {
        UpdateNeeded();
        var conflicts = FindConflicts();
        foreach (var package in _allPackages) {
            var problems = new List<string>();
            if (conflicts.Any(conflict => conflict.Package == package || conflict.Other == package)) problems.Add("Conflicts");
            if (IsInUse(package) && FindUnmetDependencies(package).Count > 0) problems.Add("Missing Dependencies");
            if (package.platformProblem != "") problems.Add(package.platformProblem);
            if (package.needsLoader) problems.Add("No IRX Patch Present");
            if (package.irxProblem != IrxProblem.None) problems.Add(package.irxProblem switch { IrxProblem.NeedsNewerLoader => "Outdated IRX Loader", IrxProblem.NotBuilt => "IRX Not Built", _ => "Incompatible IRX" });
            package.problems = string.Join(", ", problems);
        }
        ShowDescription();
    }

    private void WarnAboutDependencies() {
        foreach (var package in _allPackages.Where(IsInUse))
            foreach (var check in FindUnmetDependencies(package))
                ParallelLogger.Log($"[WARNING] {package.name} needs {check.Name} ({check.Problem}){(check.Package == null && Need.IsWebLink(check.Dependency.link) ? $": {check.Dependency.link}" : "")}");
        foreach (var conflict in FindConflicts())
            ParallelLogger.Log($"[WARNING] {conflict.Package.name} conflicts with {conflict.Other.name}{(conflict.File == null ? "" : $" in {conflict.File}")}{(conflict.Reason == "" ? "" : $": {conflict.Reason}")}");
    }

    private void ShowDescription() {
        var package = SelectedPackage;
        var lines = new List<string>();
        void AddList(string title, List<Dependency>? dependencies) {
            var checks = package == null ? new List<DependencyCheck>() : Dependencies.Check(dependencies, package, _allPackages);
            if (checks.Count > 0) lines.Add($"\n{title}");
            lines.AddRange(checks.Select(check => $"- {check.Name}{(string.IsNullOrWhiteSpace(check.Dependency.reason) ? "" : $": {check.Dependency.reason.Trim()}")}{(check.IsMet ? "" : $" ({check.Problem})")}"));
        }
        var needed = package == null ? [] : FindUnmetDependencies(package).Where(check => IsInUse(package) || check.Package == null || check.IsOutdated).Select(check => new Need(package, check)).ToList();
        var optional = package == null ? [] : Dependencies.Check(package.optdepends, package, _allPackages).Where(check => !check.IsMet).Select(check => new Need(package, check)).ToList();
        var conflicts = package == null ? [] : FindConflicts().Where(conflict => conflict.Package == package || conflict.Other == package).ToList();
        ModBoxes = package == null ? [] : MakeBoxes(package, needed, optional, conflicts);
        AddList("Needs:", package?.depends?.Where(dependency => needed.All(need => need.Check.Dependency != dependency)).ToList());
        AddList("Works better with:", package?.optdepends?.Where(dependency => optional.All(need => need.Check.Dependency != dependency)).ToList());
        var leftOut = FindLeftOut(FindAllConflicts()).Where(conflict => conflict.Other == package).ToList();
        HasLeftOutFiles = leftOut.Count > 0;
        if (HasLeftOutFiles) lines.Add("\nLeft out of builds:");
        lines.AddRange(leftOut.Select(conflict => $"- {conflict.File} (conflicts with {conflict.Package.name})"));
        var named = (package?.conflicts ?? []).Where(conflict => conflict.fix?.Trim().ToLowerInvariant() != Conflict.None && conflicts.All(found => found.Entry != conflict)).ToList();
        if (named.Count > 0) lines.Add("\nConflicts with:");
        lines.AddRange(named.Select(conflict => $"- {(Dependencies.NamesOnlyFile(conflict) ? conflict.file!.Trim() : new DependencyCheck(conflict, null, "").Name)}{(string.IsNullOrWhiteSpace(conflict.reason) ? "" : $": {conflict.reason.Trim()}")}"));
        Description = string.Join('\n', lines.Prepend(package?.description ?? "")).Trim();
    }

    private List<ModBox> MakeBoxes(DisplayedMetadata package, List<Need> needed, List<Need> optional, List<Conflict> conflicts) {
        var irx = new List<ModEntry>();
        if (package.needsLoader) irx.Add(new ModEntry("No IRX Patch Present", "", "Install", SetUpIrxLoader));
        if (package.irxWarning != "") irx.Add(new ModEntry(package.irxWarning, "", package.irxProblem == IrxProblem.NeedsNewerLoader ? "Update" : package.irxProblem == IrxProblem.NotBuilt ? "Build" : IrxBuilder.ParseSource(package.irxSource) != null ? "Rebuild" : "", () => ResolveIrxProblem(package)));
        return new List<ModBox> {
            new("Missing Dependencies", true, needed.Select(need => new ModEntry(need.Check.Name, $"{need.Problem}\n{need.Reason}".Trim(), need.Label, () => GetNeed(need))).ToList(), () => GetNeededMods([package.path], true)),
            new("Conflicts", true, conflicts.Select(conflict => MakeConflictEntry(conflict, conflict.Package == package ? conflict.Other : conflict.Package)).ToList(), () => ResolveConflicts(package)),
            new("IRX", true, irx),
            new("Optional Mods", false, optional.Select(need => new ModEntry(need.Check.Name, need.Reason, need.Label, () => GetNeed(need))).ToList())
        }.Where(box => box.Entries.Count > 0).ToList();
    }

    private ModEntry MakeConflictEntry(Conflict conflict, DisplayedMetadata other) => new(other.name, $"{conflict.File}{(conflict.File == null || conflict.Other == other ? "" : $" in {conflict.Other.name}")}\n{conflict.Reason}".Trim(), conflict.CanLeaveOut ? "Leave out file" : FindToTurnOff(conflict)[0] == other ? "Turn off" : "Turn this off", () => {
        if (conflict.CanLeaveOut) SaveAnswers([conflict], true);
        else TogglePackages(FindToTurnOff(conflict), false);
        return Task.CompletedTask;
    });

    private static List<DisplayedMetadata> FindToTurnOff(Conflict conflict) => conflict.Other.isNeeded && !conflict.Package.isNeeded ? [conflict.Package] : [conflict.Other, .. conflict.Other.neededBy];

    public Task RunEntry(Func<Task>? run) => IsUiEnabled && run != null ? run() : Task.CompletedTask;

    private async Task GetNeed(Need need) {
        await GetMods([need], need.Action == Need.TurnOn || need.Owner.enabled);
        if (_allPackages.FirstOrDefault(package => package.path == need.Owner.path) is not { } owner) return;
        var check = Dependencies.Check(need.Check.Dependency, _allPackages.Where(package => package != owner));
        if (check.Package != null) await GetNeededMods([check.Package.path], true);
    }

    private void AskForNeededMods(IEnumerable<string> paths) {
        if (_dialogService == null || !IsUiEnabled) return;
        _newPaths.UnionWith(paths);
        global::Avalonia.Threading.Dispatcher.UIThread.Post(async () => {
            if (_isAskingForMods) return;
            _isAskingForMods = true;
            try {
                while (_newPaths.Count > 0) {
                    var added = _newPaths.ToList();
                    _newPaths.Clear();
                    await GetNeededMods(added, false);
                }
            }
            finally {
                _isAskingForMods = false;
            }
        });
    }

    private static DisplayedMetadata FindNewest(IEnumerable<DisplayedMetadata> copies) => copies.OrderByDescending(package => package.enabled).Aggregate((newest, package) => PackageVersion.IsNewer(package.version, newest.version) ? package : newest);

    private string? KeepOnly(DisplayedMetadata kept, List<DisplayedMetadata> copies, bool deleteOthers) {
        if (copies.Count == 1) return kept.path;
        var paths = copies.Select(package => package.path).ToList();
        if (PackageInstaller.KeepOnly(SelectedGame, kept.path, paths, deleteOthers) is not { } path) return null;
        MergeCopies(_packageList, paths, path);
        foreach (var file in Directory.GetFiles(Path.Combine(_configPath, SelectedGame), "*.xml").Where(file => Path.GetFileNameWithoutExtension(file) != SelectedLoadout)) {
            try {
                var loadout = LoadLoadout(file);
                if (loadout?.packages == null || !MergeCopies(loadout.packages, paths, path)) continue;
                using var saved = File.Create(file);
                _xp.Serialize(saved, loadout);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
                AppendConsole($"[ERROR] Couldn't change {file}: {ex.Message}");
            }
        }
        return path;
    }

    private static bool MergeCopies(IList<Package> packages, List<string> paths, string path) {
        var copies = packages.Where(package => paths.Contains(package.path)).ToList();
        if (copies.Count == 0) return false;
        var kept = copies.FirstOrDefault(package => package.enabled && !package.hidden) ?? copies[0];
        kept.path = path;
        foreach (var package in copies.Where(package => package != kept))
            packages.Remove(package);
        return true;
    }

    private async Task ReplaceInstalled() {
        if (_dialogService == null) return;
        var hasReplaced = false;
        foreach (var added in _addedPackages.Select(path => _allPackages.FirstOrDefault(package => package.path == path)).OfType<DisplayedMetadata>().ToList()) {
            var same = _allPackages.Where(package => !string.IsNullOrEmpty(added.id) && package.id == added.id && !_addedPackages.Contains(package.path) && !PackageInstaller.IsOldCopy(package.path)).ToList();
            if (!_addedPackages.Remove(added.path) || same.Count == 0) continue;
            var newest = FindNewest(same);
            var newName = $"{(added.name == newest.name && added.version != "" ? "" : added.name)} {added.version}".Trim();
            if (!await _dialogService.ShowNotification($"Replace {$"{newest.name} {newest.version}".Trim()} with {newName}?", false, "Already Installed")) continue;
            if (KeepOnly(newest, same, DeleteOldVersions) is not { } path) continue;
            var problem = PackageInstaller.ReplaceOld(SelectedGame, path, added.id, [new InstalledPackage(added.path, added.path, added.id)], false, DeleteOldVersions);
            hasReplaced = true;
            if (problem != "") await _dialogService.ShowNotification(problem, true, "Update Failed");
        }
        if (hasReplaced) RefreshPackageList();
    }

    public async Task AskAboutPackages() {
        await (_replacing = ReplaceInstalled());
        await AskForIrxLoader();
    }

    private HashSet<string> FindPathsInLoadouts() {
        var folder = Path.Combine(_configPath, SelectedGame);
        return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.xml").Select(LoadLoadout).OfType<Packages>().SelectMany(loadout => loadout.packages ?? []).Select(package => package.path ?? "").ToHashSet() : new();
    }

    private Packages? LoadLoadout(string file) {
        try {
            using var stream = File.OpenRead(file);
            return (Packages?)_xp.Deserialize(stream);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
            AppendConsole($"[ERROR] Couldn't read {file}: {ex.Message}");
            return null;
        }
    }

    private async Task RefreshAfterAdding() {
        var known = _packageList.Select(package => package.path).ToHashSet();
        RefreshPackageList();
        await _replacing;
        AskForNeededMods(_packageList.Select(package => package.path).Where(path => !known.Contains(path)));
    }

    private async Task GetNeededMods(IReadOnlyCollection<string> paths, bool isChosen) {
        if (_dialogService == null) return;
        var asked = new HashSet<string>();
        while (true) {
            var needs = Dependencies.FindNeeds(_allPackages.Where(package => paths.Contains(package.path)), _allPackages)
                .Where(need => (isChosen || need.Action != "" && !IsDeclined(need)) && asked.Add(need.FullKey)).ToList();
            if (needs.Count == 0) return;
            var fixable = needs.Where(need => need.Action != "").ToList();
            var isWanted = await _dialogService.ShowNotification($"{ListNeeds(needs)}\n\n{QuestionFor(fixable)}".Trim(), fixable.Count == 0, "Missing Mods");
            if (!isWanted && !isChosen) Decline(needs);
            if (!isWanted || fixable.Count == 0) return;
            Decline(await GetMods(fixable, false));
        }
    }

    private async Task<List<Need>> GetMods(List<Need> needs, bool turnOn) {
        var failed = new List<Need>();
        var selected = SelectedPackage?.path;
        var wasEnabled = IsUiEnabled;
        IsUiEnabled = IsBuildEnabled = false;
        try {
            foreach (var same in needs.GroupBy(need => need.Key).ToList())
                if (!await GetMod(same.First(), turnOn || same.Any(need => _allPackages.Any(package => package.enabled && package.path == need.Owner.path)))) failed.AddRange(same);
        }
        finally {
            IsUiEnabled = wasEnabled;
            UpdateLoaderState();
            SelectedPackage ??= DisplayedPackages.FirstOrDefault(package => package.path == selected);
        }
        return failed;
    }

    private static string ListNeeds(List<Need> needs) => string.Join("\n\n", needs.GroupBy(need => need.Owner).Select(group => $"{group.Key.name} needs:\n{string.Join('\n', group.Select(need => $"- {need.Check.Name} ({need.Check.Problem})"))}"));

    private static string QuestionFor(List<Need> needs) {
        var actions = needs.Select(need => need.Action).Distinct().ToList();
        if (actions.Count == 0) return "";
        var isSingle = needs.DistinctBy(need => need.Key).Count() == 1;
        var question = actions is [Need.OpenPage] ? isSingle ? "open its page" : "open their pages" : actions.Count > 1 ? JoinNames(actions) : actions[0] == Need.TurnOn ? isSingle ? "turn it on" : "turn them on" : $"{actions[0]} {(isSingle ? "it" : "them")}";
        return $"{char.ToUpper(question[0])}{question[1..]}?";
    }

    private async Task<bool> GetMod(Need need, bool turnOn) {
        if (need.Action == Need.OpenPage) {
            WebPage.Open(need.Check.Package == null ? need.Link : need.UpdateLink);
            return false;
        }
        var updater = new PackageUpdater(_dialogService!) { DeleteOldVersions = DeleteOldVersions, ShowNotes = false, IsConfirmed = true };
        using var cancellation = new CancellationTokenSource();
        var added = new List<InstalledPackage>();
        if (need.Action == Need.Install) {
            added = await updater.Install(need.Link, need.Check.Name, SelectedGame, cancellation);
            if (added.Count == 0) return !updater.HasNoFile;
            PackageInstaller.RemoveCopies(SelectedGame, added);
        }
        else if (need.Action == Need.Update && need.Check.Package is { } old)
            await updater.CheckForUpdate([new DisplayedMetadata { name = old.name, id = old.id, path = old.path, version = old.version, link = need.UpdateLink }], SelectedGame, cancellation, true);
        if (need.Action != Need.TurnOn) {
            ReplacePackagesXML();
            RefreshPackageList();
        }
        var owner = _allPackages.FirstOrDefault(package => package.path == need.Owner.path);
        var check = Dependencies.Check(need.Check.Dependency, _allPackages.Where(package => package != owner));
        var problem = check switch {
            { Package: null } => $"The download was {JoinNames(added.Select(package => package.ArchiveName).ToList())}, not {need.Check.Name}.",
            { IsOutdated: true } when !updater.HasAnswered || added.Count > 0 => $"{check.Name} is {check.Problem}.",
            _ => ""
        };
        if (problem != "") {
            AppendConsole($"[WARNING] {problem}");
            await _dialogService!.ShowNotification(problem, true, "Missing Mods");
        }
        if (turnOn && check.Package is { isUnusable: false } found) {
            found.hidden = false;
            foreach (var entry in _packageList.Where(entry => entry.path == found.path))
                (entry.hidden, entry.enabled) = (false, entry.enabled || need.Owner.depends?.Contains(need.Check.Dependency) != true);
            SavePackages();
            ApplySearch();
        }
        return problem == "";
    }

    private bool IsDeclined(Need need) => Config.declinedMods.Any(declined => (declined.game, declined.package, declined.needs) == (SelectedGame, Dependencies.KeyOf(need.Owner), need.Key));

    private void Decline(IEnumerable<Need> needs) {
        foreach (var need in needs.Where(need => !IsDeclined(need)).ToList())
            Config.declinedMods.Add(new DeclinedMod { game = SelectedGame, package = Dependencies.KeyOf(need.Owner), needs = need.Key });
        UpdateConfig();
    }

    private async Task ResolveConflicts(DisplayedMetadata package) {
        var conflicts = FindConflicts().Where(conflict => conflict.Package == package || conflict.Other == package).ToList();
        if (_dialogService == null || conflicts.Count == 0) return;
        var fixable = conflicts.Where(conflict => conflict.CanLeaveOut).ToList();
        if (fixable.Count > 0) {
            if (await AskToLeaveOut(fixable)) SaveAnswers(fixable, true);
            conflicts = conflicts.Except(fixable).ToList();
            if (conflicts.Count == 0) return;
        }
        await AskToTurnOff(conflicts);
    }

    private async Task<bool> AskToTurnOff(List<Conflict> conflicts) {
        var others = conflicts.SelectMany(FindToTurnOff).Distinct().ToList();
        var message = $"{string.Join('\n', conflicts.Select(conflict => $"{conflict.Package.name} conflicts with {conflict.Other.name}{(conflict.File == null ? "" : $" in {conflict.File}")}{(conflict.Reason == "" ? "" : $": {conflict.Reason}")}"))}\n\nTurn off {JoinNames(others.Select(other => other.name).ToList())}?";
        if (!await _dialogService!.ShowNotification(message, false, "Mod Conflict")) return false;
        TogglePackages(others, false);
        return true;
    }

    private async Task AskForIrxLoader() {
        await CheckForLoaderUpdate();
        if (_dialogService == null || _askedForLoader || BuildsForConsole || Config.p3fConfig?.irxLoaderDeclined == true || !_allPackages.Any(package => package.needsLoader && package.platformProblem == "" && !package.hidden)) return;
        _askedForLoader = true;
        if (await _dialogService.ShowNotification("Your IRX mods need the IRX patch.\n\nInstall it in PCSX2?", false, "No IRX Patch Present"))
            await SetUpIrxLoader();
        else
            SetLoaderDeclined(true);
    }

    public async Task SetUpIrxLoader() {
        if (!BuildsForConsole && FindPcsx2() == null && _dialogService != null)
            await _dialogService.ShowNotification("Set PCSX2 Config Folder in config.", true, "PCSX2 Not Found");
        else
            await InstallIrxLoader(false);
    }

    private string NeutrinoReport => !BuildsForPs2 ? "" : _neutrinoVersion == "" ? "\n\nNeutrino couldn't be downloaded." : $"\n\nNeutrino version: {_neutrinoVersion} installed.";

    private string ConsoleReport => !BuildsForPs2 ? "" : $"{(Ps2Launcher.IsDrive(ConsolePath!) ? "" : $"\n\nCopy {ConsolePath} to the PS2 drive.")}{(_isLauncherInstalled ? $"\n\nRun {Ps2Launcher.ProgramName} on the PS2. Press Square to pick the game's drive." : "")}";

    private async Task AskForPnachPlugin() {
        var gameId = IrxRelease.GameIdOf(SelectedGame)!;
        var used = _packageList.Where(package => IsOn(package) && !package.hidden && !NeedsLoader(package) && PlatformProblemOf(package) == "").Select(package => Path.Combine(AppPaths.PackagesDir, SelectedGame, package.path ?? "")).ToList();
        var mods = PnachPlugin.FindMods(used, Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes, gameId, FindLoader());
        if (mods.Count == 0) return;
        var plugin = _allPackages.Where(package => package.id == PnachPlugin.PackageId && !PackageInstaller.IsOldCopy(package.path ?? "")).OrderByDescending(package => package.enabled).FirstOrDefault();
        if (plugin == null || !IsInUse(plugin)) {
            if (_dialogService == null || Config.p3fConfig?.pnachPluginDeclined == true) return;
            var names = mods.Select(mod => _allPackages.FirstOrDefault(package => PackageDirOf(package) == mod)?.name ?? Path.GetFileName(mod)).ToList();
            if (names.Count > MaxNamesInQuestion) names = names.Take(MaxNamesInQuestion).Append($"{names.Count - MaxNamesInQuestion} more").ToList();
            var question = $"{JoinNames(names)} {(names.Count == 1 ? "needs" : "need")} {PnachPlugin.PackageName} on a PS2.\n\n{(plugin == null ? "Install it?" : "Turn it on?")}";
            var isWanted = await _dialogService.ShowNotification(question, false, "Pnach Plugin");
            Config.p3fConfig ??= new ConfigP3F();
            Config.p3fConfig.pnachPluginDeclined = !isWanted;
            UpdateConfig();
            if (!isWanted) return;
        }
        if (PackageInstaller.InstallBundled(SelectedGame, PnachPlugin.PackageName, plugin?.path)) RefreshPackageList();
        if (_allPackages.FirstOrDefault(package => package.path == plugin?.path || plugin == null && package.id == PnachPlugin.PackageId) is not { } installed) return;
        if (installed.hidden) {
            SelectedPackage = installed;
            UnhidePackage();
        }
        TogglePackageEnabled(installed, true);
    }

    private async Task<bool> PrepareConsoleBuild() {
        if (BuildsForPs2 && (string.IsNullOrEmpty(ConsolePath) || !Directory.Exists(ConsolePath))) {
            AppendConsole("[ERROR] PS2 Folder not set or doesn't exist");
            if (_dialogService != null)
                await _dialogService.ShowNotification("Set PS2 Folder in config.", true, "PS2 Folder Missing");
            return false;
        }
        if (BuildsPs3Iso && !File.Exists(GamePath)) {
            AppendConsole("[ERROR] ISO path not set or doesn't exist");
            if (_dialogService != null)
                await _dialogService.ShowNotification("Set P3F ISO Path in config.", true, "ISO Missing");
            return false;
        }
        if (BuildsPs3Iso && (Ps3Path == "" ? "Output ISO Path not set" : Ps3Iso.FindProblem(Ps3Path, GamePath) is not "" and var isoProblem ? isoProblem : BuildsPs3Disk ? Ps3Disk.FindProblem(Ps3Path) : "") is not "" and var problem) {
            AppendConsole($"[ERROR] {problem}");
            if (_dialogService != null)
                await _dialogService.ShowNotification(Ps3Path == "" ? "Set Output ISO Path in config." : $"Output ISO Path: {problem}", true, "Output ISO Path");
            return false;
        }
        if (_hasIrxLoader && (BuildsPs3Iso || Directory.Exists(FindLoader()?.NeutrinoDir)) || _dialogService != null && await _dialogService.ShowNotification($"Console builds need PS2-IRX-ME{(_hasIrxLoader ? "'s console.zip" : "")}.\n\nInstall it?", false, "IRX Loader Missing") && await InstallIrxLoader(_hasIrxLoader)) return true;
        AppendConsole("[ERROR] The IRX loader isn't installed");
        return false;
    }

    private void ClearPs3Dir() {
        if (Directory.Exists(Ps3Dir)) Directory.Delete(Ps3Dir, true);
    }

    private async Task<string> BuildPs3Iso() {
        BuildProgress.Begin(BuildSteps.Iso, Ps3Iso.WorkOf(GamePath!) + (BuildsPs3Disk ? 2 : 1) * BuildProgress.WorkOf(BuildDir!));
        var gameId = IrxRelease.GameIdOf(SelectedGame)!;
        async Task<string> Make(string path, string files, Action build) {
            try {
                await Task.Run(build);
                return $"\n\nCopy {files} to the PS3.";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                ParallelLogger.Log($"[ERROR] Couldn't build {path} ({ex.Message})");
                return $"\n\n{path} couldn't be built. Check log for details.";
            }
        }
        try {
            var report = await Make(Ps3Path, $"{Ps3Path} and {Path.GetFileName(Ps3Iso.SettingsPathFor(Ps3Path))}", () => Ps3Iso.Build(GamePath!, BuildDir!, gameId, Ps3Path, BuildsPs3Disk));
            return BuildsPs3Disk ? report + await Make(Ps3Disk.PathFor(Ps3Path), Ps3Disk.PathFor(Ps3Path), () => Ps3Iso.BuildDisk(BuildDir!, gameId, Ps3Path)) : report;
        }
        finally {
            ClearPs3Dir();
        }
    }

    private string LeaveOutPcsx2Mods(List<string> packages) {
        var gameId = IrxRelease.GameIdOf(SelectedGame)!;
        var usesPnach = PnachPlugin.IsIn(packages, gameId);
        var pnachMods = PnachPlugin.FindMods(packages, Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes, gameId, FindLoader());
        var needsPnach = usesPnach ? new List<string>() : pnachMods;
        var parts = packages.ToDictionary(package => package, package => ConsoleFolder.NeedsPcsx2(package, gameId) ? new List<string>() : ConsoleFolder.FindPcsx2Parts(package, pnachMods.Contains(package)));
        var unused = packages.Where(package => ConsoleFolder.NeedsPcsx2(package, gameId) || (parts[package].Count > 0 || needsPnach.Contains(package)) && !ConsoleFolder.HasOtherParts(package, usesPnach && pnachMods.Contains(package))).ToList();
        var partial = packages.Except(unused).Where(package => parts[package].Count > 0).ToList();
        string NameOf(string package) => _allPackages.FirstOrDefault(other => PackageDirOf(other) == package)?.name ?? Path.GetFileName(package);
        string InsteadOf(string name) => _allPackages.FirstOrDefault(other => other.name == name) is { } skipped && Dependencies.FindConsoleMods(skipped, _allPackages) is { Count: > 0 } mods ? $". Use {string.Join(" and ", mods)} instead" : "";
        var lines = _allPackages.Where(package => package.enabled && !package.hidden && package.platformProblem != "").Select(package => package.name).Concat(unused.Except(needsPnach).Select(NameOf)).Select(name => $"{name} was skipped as it's not compatible with a PS2{InsteadOf(name)}").Concat(partial.Select(package => $"{NameOf(package)}: included {string.Join(" and ", parts[package])} {(parts[package].Count == 1 ? "folder was skipped as it's" : "folders were skipped as they're")} not compatible with a PS2"))
            .Concat(needsPnach.Select(package => unused.Contains(package) ? $"{NameOf(package)} was skipped as it needs {PnachPlugin.PackageName}" : $"{NameOf(package)}: included pnach files were skipped as they need {PnachPlugin.PackageName}")).ToList();
        foreach (var line in lines)
            ParallelLogger.Log($"[WARNING] {line}");
        packages.RemoveAll(unused.Contains);
        return string.Concat(lines.Select((line, index) => $"{(index == 0 ? "\n" : "")}\n- {line}"));
    }

    private void LeaveIsoFolder() {
        if (BuildsForConsole) return;
        var oldDir = Config.p3fConfig?.isoBuildPath;
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        if (gameId == null || string.IsNullOrEmpty(oldDir) || oldDir == (_hasIrxLoader ? IsoDir : null)) return;
        if (Directory.Exists(oldDir)) {
            IsoFolder.Clear(oldDir);
            IrxPlugins.Install(new List<string>(), gameId, oldDir, null);
        }
        if (!_hasIrxLoader) {
            InstallPcsx2Files(new List<string>(), null);
            ParallelLogger.Log("[INFO] Removed the last build (needs the IRX loader)");
        }
        Config.p3fConfig!.isoBuildPath = "";
        UpdateConfig();
    }

    private async Task PublishToIsoFolder() {
        var isoDir = BuildDir!;
        if (!BuildsForConsole && Config.p3fConfig!.isoBuildPath != isoDir) {
            if (Directory.Exists(ModPath) && Path.GetFullPath(Path.TrimEndingDirectorySeparator(ModPath)) != isoDir && Directory.EnumerateFileSystemEntries(ModPath).Any())
                ParallelLogger.Log($"[INFO] Mods are now built in {isoDir}");
            Config.p3fConfig.isoBuildPath = isoDir;
            UpdateConfig();
        }
        await Task.Run(() => IsoFolder.Publish(StagingDir, isoDir));
        Directory.Delete(StagingDir, true);
        if (LinkReport != "") ParallelLogger.Log($"[WARNING] {LinkReport}");
        var others = IsoFolder.FindOtherFolders(isoDir);
        if (others.Count > 0)
            ParallelLogger.Log($"[WARNING] Files from outside this build in {isoDir}: {string.Join(", ", others)}");
    }

    private void SetLoaderDeclined(bool declined) {
        Config.p3fConfig ??= new ConfigP3F();
        Config.p3fConfig.irxLoaderDeclined = declined;
        UpdateConfig();
        UpdateLoaderState();
    }

    private async Task<IrxRelease?> InstallIrxPlugins(List<string> packages) {
        var gameId = IrxRelease.GameIdOf(SelectedGame);
        if (gameId == null) return null;
        var hasPlugins = IrxPlugins.HasPlugins(packages, gameId);
        var release = FindLoader();
        var hostDir = HostDir;
        if (!BuildsForConsole && release != null && FindPcsx2() is { } pcsx2 && IrxLoader.IsOutdated(release, pcsx2)) IrxLoader.Install(release, pcsx2);
        if (string.IsNullOrEmpty(hostDir)) return release;
        var used = _allPackages.Where(package => packages.Contains(PackageDirOf(package))).ToList();
        await Task.Run(() => {
            if (hasPlugins && release != null) IrxLoader.CheckGame(release, Pcsx2Game.Read(BootElf, GamePath));
            IrxPlugins.Install(packages, gameId, hostDir, release, !BuildsForConsole, used);
        });
        if (BuildsForPs2) {
            BuildProgress.Begin(BuildSteps.Neutrino, NeutrinoWork);
            _neutrinoVersion = await Task.Run(() => Neutrino.Install(release!, ConsolePath!));
            _isLauncherInstalled = await Task.Run(() => Ps2Launcher.Install(release!, ConsolePath!));
        }
        return release;
    }

    private static bool HasFolder(List<string> packages, string folder) => packages.Exists(package => HasFolder(package, folder));

    private static bool HasFolder(string package, string folder) => Directory.Exists(FileManagement.ResolveCase(package, folder));

    private static string? FindCheatIni(string modDir, params string[] names) {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(modDir));
        return parent == null ? null : names.Select(name => FileManagement.ResolveCase(parent, "Cheats", name)).FirstOrDefault(File.Exists);
    }

    private string GetOutputPath(string game) {
        var modPath = ModPath!;
        return game switch {
            "Persona 3 FES" when _hasIrxLoader => StagingDir,
            "Persona 5" => Path.Combine(modPath, Config.p5Config?.CpkName ?? "mod"),
            "Persona 3 Portable" => Path.Combine(modPath, (Config.p3pConfig?.cpkName ?? "data.cpk").Replace(".cpk", "")),
            "Persona 4 Golden (Vita)" => Path.Combine(modPath, (Config.p4gVitaConfig?.cpkName ?? "data.cpk").Replace(".cpk", "")),
            "Persona Q2" or "Persona Q" => Path.Combine(modPath, "mod"),
            "Persona 5 Royal (PS4)" => Path.Combine(modPath, (Config.p5rConfig?.cpkName ?? "bind").Replace(".cpk", "") + GetP5RLanguageSuffix()),
            "Persona 5 Royal (Switch)" => Path.Combine(modPath, "mods", "romfs", "CPK", "PATCH1"),
            _ => modPath,
        };
    }

    private string GetP5RLanguageSuffix() {
        return (Config.p5rConfig?.language ?? "English") switch {
            "French" => "_F",
            "Italian" => "_I",
            "German" => "_G",
            "Spanish" => "_S",
            _ => "",
        };
    }

    private async Task<bool> CheckStrikersFolder() {
        if (SelectedGame != "Persona 5 Strikers" || global::AemulusModManager.Utilities.KT.Merger.IsGameFolder(ModPath)) return true;
        var folder = FileManagement.ResolveCase(ModPath!, "data", "motor_rsc");
        var message = $"{ModPath} isn't a Persona 5 Strikers folder. Set Output Folder to {(global::AemulusModManager.Utilities.KT.Merger.IsGameFolder(folder) ? folder : "the game's data/motor_rsc")}";
        AppendConsole($"[ERROR] {message}");
        if (_dialogService != null) await _dialogService.ShowNotification(message, true, "Wrong Output Folder");
        return false;
    }

    private string BaseFilesVariant => BaseFiles.VariantOf(SelectedGame, CpkLang, GameVersion);

    private string FindBaseFilesProblem() {
        if (SelectedGame == "Persona 5 Strikers")
            return global::AemulusModManager.Utilities.KT.Merger.IsBackedUp() ? "" : "Base files not found";
        return BaseFiles.FindProblem(SelectedGame, BaseFilesVariant);
    }

    private async Task<bool> EnsureBaseFilesExist() {
        var problem = FindBaseFilesProblem();
        if (problem == "") return true;
        ParallelLogger.Log($"[WARNING] {problem}. Attempting to unpack...");
        BuildProgress.Plan(("", LaterWork));
        await UnpackBaseFiles();
        if (FindBaseFilesProblem() == "") return true;
        AppendConsole("[ERROR] Base files still missing after unpack. Please set up game paths in config.");
        return false;
    }

    private void DeleteOldBuildOutputs(string game) {
        try {
            var modPath = ModPath!;
            switch (game) {
                case "Persona 5": {
                        var cpk = Path.Combine(modPath, (Config.p5Config?.CpkName ?? "mod.cpk") + ".cpk");
                        if (File.Exists(cpk)) File.Delete(cpk);
                        break;
                    }
                case "Persona 3 Portable": {
                        var cpkName = Config.p3pConfig?.cpkName ?? "data.cpk";
                        var cpk = Path.Combine(modPath, cpkName);
                        if (!cpkName.EndsWith(".cpk")) cpk += ".cpk";
                        if (File.Exists(cpk)) File.Delete(cpk);
                        var fmvDir = Path.Combine(modPath, "FMV");
                        if (Directory.Exists(fmvDir)) Directory.Delete(fmvDir, true);
                        break;
                    }
                case "Persona 1 (PSP)": {
                        var iso = Path.Combine(modPath, "P1PSP.iso");
                        if (File.Exists(iso) && !IsGameIso(iso)) File.Delete(iso);
                        break;
                    }
                case "Persona 4 Golden (Vita)": {
                        var cpkName = Config.p4gVitaConfig?.cpkName ?? "data.cpk";
                        var cpk = Path.Combine(modPath, cpkName);
                        if (!cpkName.EndsWith(".cpk")) cpk += ".cpk";
                        if (File.Exists(cpk)) File.Delete(cpk);
                        break;
                    }
                case "Persona Q2" or "Persona Q": {
                        var cpk = Path.Combine(modPath, "mod.cpk");
                        if (File.Exists(cpk)) File.Delete(cpk);
                        break;
                    }
                case "Persona 5 Royal (PS4)": {
                        var cpkBase = (Config.p5rConfig?.cpkName ?? "bind").Replace(".cpk", "");
                        var cpk = Path.Combine(modPath, cpkBase + GetP5RLanguageSuffix() + ".cpk");
                        if (File.Exists(cpk)) File.Delete(cpk);
                        break;
                    }
                case "Persona 5 Royal (Switch)": {
                        var cpk = Path.Combine(modPath, "mods", "romfs", "CPK", "PATCH1.CPK");
                        if (File.Exists(cpk)) File.Delete(cpk);
                        break;
                    }
            }
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[WARNING] Failed to clean old build outputs: {ex.Message}");
        }
    }

    [RelayCommand]
    private void LaunchGame() {
        var game = SelectedGame;

        if (game == "Persona 5 Strikers") {
            // P5S launches via Steam
            try {
                Process.Start(new ProcessStartInfo {
                    FileName = "steam://rungameid/1382330/option0",
                    UseShellExecute = true
                });
                ParallelLogger.Log("[INFO] Launched Persona 5 Strikers via Steam");
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to launch: {ex.Message}");
            }
            return;
        }

        if (string.IsNullOrEmpty(LauncherPath) || !File.Exists(LauncherPath)) {
            AppendConsole("[ERROR] Launcher path not set or doesn't exist. Please configure it in Config.");
            return;
        }

        try {
            var psi = new ProcessStartInfo {
                FileName = LauncherPath,
                UseShellExecute = true
            };

            switch (game) {
                case "Persona 4 Golden":
                    if (!string.IsNullOrEmpty(GamePath) && File.Exists(GamePath))
                        psi.Arguments = $"--launch \"{GamePath}\"";
                    break;
                case "Persona 3 FES":
                    KeepHostFsOn();
                    if (!string.IsNullOrEmpty(GamePath)) {
                        var elf = !string.IsNullOrEmpty(BootElf) ? BootElf : null;
                        // PCSX2 version detection was removed, upgrade already or else.
                        var launcherName = Path.GetFileNameWithoutExtension(LauncherPath).ToLowerInvariant();
                        if (elf != null)
                            psi.Arguments = $"-nogui -elf \"{elf}\" -fastboot -- \"{GamePath}\"";
                        else
                            psi.Arguments = $"-nogui -fastboot -- \"{GamePath}\"";

                    }
                    break;
                case "Persona 5":
                    if (!string.IsNullOrEmpty(GamePath))
                        psi.Arguments = $"--no-gui \"{GamePath}\"";
                    break;
                case "Persona 1 (PSP)":
                    if (CreateIso) {
                        var iso = Path.Combine(ModPath ?? "", "P1PSP.iso");
                        if (File.Exists(iso))
                            psi.Arguments = $"\"{iso}\"";
                    }
                    else if (!string.IsNullOrEmpty(ModPath)) {
                        var p1Dir = Path.Combine(ModPath, "Persona 1 (PSP)");
                        if (Directory.Exists(p1Dir))
                            psi.Arguments = $"\"{p1Dir}\"";
                    }
                    break;
                case "Persona 3 Portable":
                case "Persona Q2":
                case "Persona Q":
                case "Persona 5 Royal (Switch)":
                    if (!string.IsNullOrEmpty(GamePath))
                        psi.Arguments = $"\"{GamePath}\"";
                    break;
            }

            Process.Start(psi);
            ParallelLogger.Log($"[INFO] Launched {game}");
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Failed to launch: {ex.Message}");
        }
    }

    [RelayCommand]
    private async Task Refresh() {
        AppendConsole("[INFO] Refreshing package list...");
        RefreshPackageList();
        AppendConsole("[INFO] Package list refreshed");
        await _replacing;
        if (UpdateAll) await UpdateAllPackages();
    }

    [RelayCommand]
    private void OpenModDir() {
        if (!string.IsNullOrEmpty(OutputDir) && Directory.Exists(OutputDir)) {
            try {
                Process.Start(new ProcessStartInfo {
                    FileName = OutputDir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to open directory: {ex.Message}");
            }
        }
        else {
            AppendConsole("[WARNING] No output folder configured");
        }
    }

    [RelayCommand]
    private void OpenConfig() {
        // This will be called from the view which can show the ConfigWindow dialog
        AppendConsole("[INFO] Config opened");
    }

    public ConfigWindowViewModel CreateConfigViewModel() {
        var vm = new ConfigWindowViewModel {
            GameTitle = SelectedGame,
            OutputFolder = ModPath ?? "",
            ExePath = GamePath ?? "",
            LauncherPath = LauncherPath ?? "",
            ElfPath = ElfPath ?? "",
            CheatsPath = CheatsPath ?? "",
            PatchesPath = PatchesPath ?? "",
            Pcsx2Path = FindPcsx2()?.Root ?? "",
            TexturesPath = TexturesPath ?? "",
            CpkName = CpkName ?? "",
            EmptySND = EmptySND,
            UseCpk = UseCpk,
            CreateIso = CreateIso,
            BuildFinished = BuildFinished,
            BuildWarning = BuildWarning,
            UpdateChangelog = UpdateChangelog,
            DeleteOldVersions = DeleteOldVersions,
            UpdatesEnabled = UpdatesEnabled,
            UpdateAll = UpdateAll,
            ShowUnpack = SelectedGame != "Persona 5 Strikers",
            ShowIrxLoader = IrxRelease.GameIdOf(SelectedGame) != null,
            HasIrxLoader = IsLoaderInPcsx2,
            BuildsBesideIso = HasPcsx2Loader(),
            BuildsForConsole = BuildsForConsole,
            BuildsForPs3 = Config.p3fConfig?.ps3Build == true,
            Ps3Path = Ps3Path,
            BuildsPs3Disk = BuildsPs3Disk,
            ConsoleFolder = ConsolePath ?? "",
        };

        switch (SelectedGame) {
            case "Persona 1 (PSP)":
                vm.ShowExePath = true;
                vm.ExeLabel = "P1PSP ISO Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "PPSSPP Path";
                vm.ShowCheatsPath = true;
                vm.CheatsLabel = "Cheats Path";
                vm.ShowTexturesPath = true;
                vm.TexturesLabel = "Textures Folder";
                vm.ShowCreateIso = true;
                break;
            case "Persona 3 FES":
                vm.ShowExePath = true;
                vm.ExeLabel = "P3F ISO Path";
                vm.ElfLabel = "P3F ELF Path";
                vm.LauncherLabel = "PCSX2 Path";
                vm.Pcsx2Game = Pcsx2Game.Read(BootElf, GamePath) ?? Pcsx2Game.Persona3Fes;
                vm.ShowPcsx2 = true;
                vm.SeparateFolders = new[] { CheatsPath, PatchesPath, TexturesPath }.Any(path => !string.IsNullOrEmpty(path));
                break;
            case "Persona 3 Portable":
                vm.ShowExePath = true;
                vm.ExeLabel = "P3P ISO Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "PPSSPP Path";
                vm.ShowCheatsPath = true;
                vm.CheatsLabel = "Cheats Path";
                vm.ShowTexturesPath = true;
                vm.TexturesLabel = "Textures Folder";
                vm.ShowCpkFormat = true;
                vm.CpkFormats = new() { "bind", "mod.cpk", "mod1.cpk", "mod2.cpk", "mod3.cpk" };
                vm.CpkFormatIndex = vm.CpkFormats.IndexOf(CpkName ?? "mod.cpk");
                if (vm.CpkFormatIndex < 0) vm.CpkFormatIndex = 1;
                break;
            case "Persona 4 Golden":
                vm.ShowExePath = true;
                vm.ExeLabel = "P4G.exe Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "Reloaded-II Path";
                vm.ShowEmptySND = true;
                vm.ShowUseCpk = true;
                vm.ShowLanguage = true;
                vm.Languages = new() { "English", "Japanese", "Chinese", "Korean" };
                vm.LanguageIndex = CpkLang switch {
                    "data.cpk" => 1,
                    "data_c.cpk" => 2,
                    "data_k.cpk" => 3,
                    _ => 0
                };
                break;
            case "Persona 4 Golden (Vita)":
                vm.ShowCpkFormat = true;
                vm.CpkFormats = new() { "mod.cpk", "m0.cpk", "m1.cpk", "m2.cpk", "m3.cpk" };
                vm.CpkFormatIndex = vm.CpkFormats.IndexOf(CpkName ?? "m0.cpk");
                if (vm.CpkFormatIndex < 0) vm.CpkFormatIndex = 1;
                break;
            case "Persona 5":
                vm.ShowExePath = true;
                vm.ExeLabel = "P5 EBOOT Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "RPCS3 Path";
                vm.ShowCpkName = true;
                vm.CpkName = CpkName ?? "mod";
                break;
            case "Persona 5 Royal (PS4)":
                vm.ShowCpkFormat = true;
                vm.CpkFormats = new() { "bind", "mod.cpk", "mod1.cpk", "mod2.cpk", "mod3.cpk" };
                vm.CpkFormatIndex = vm.CpkFormats.IndexOf(CpkName ?? "mod.cpk");
                if (vm.CpkFormatIndex < 0) vm.CpkFormatIndex = 1;
                vm.ShowLanguage = true;
                vm.Languages = new() { "English", "French", "Italian", "German", "Spanish" };
                vm.LanguageIndex = (CpkLang ?? "English") switch {
                    "French" => 1,
                    "Italian" => 2,
                    "German" => 3,
                    "Spanish" => 4,
                    _ => 0
                };
                vm.ShowVersion = true;
                vm.Versions = new() { ">= 1.02", "< 1.02" };
                vm.VersionIndex = GameVersion == "< 1.02" ? 1 : 0;
                break;
            case "Persona 5 Royal (Switch)":
                vm.ShowExePath = true;
                vm.ExeLabel = "P5R ROM Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "Emulator Path";
                vm.ShowLanguage = true;
                vm.Languages = new() { "English", "French", "Italian", "German", "Spanish" };
                vm.LanguageIndex = (CpkLang ?? "English") switch {
                    "French" => 1,
                    "Italian" => 2,
                    "German" => 3,
                    "Spanish" => 4,
                    _ => 0
                };
                break;
            case "Persona 5 Strikers":
                // Only output folder + standard checkboxes
                break;
            case "Persona Q":
                vm.ShowExePath = true;
                vm.ExeLabel = "PQ ROM Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "Citra Path";
                break;
            case "Persona Q2":
                vm.ShowExePath = true;
                vm.ExeLabel = "PQ2 ROM Path";
                vm.ShowLauncherPath = true;
                vm.LauncherLabel = "Citra Path";
                break;
        }

        return vm;
    }

    public void ApplyLastLoadoutConfig() {
        switch (SelectedGame) {
            case "Persona 1 (PSP)":
                if (Config.p1pspConfig != null)
                    Config.p1pspConfig.lastLoadout = SelectedLoadout;
                break;
            case "Persona 3 FES":
                if (Config.p3fConfig != null)
                    Config.p3fConfig.lastLoadout = SelectedLoadout;
                break;
            case "Persona 3 Portable":
                if (Config.p3pConfig != null)
                    Config.p3pConfig.lastLoadout = SelectedLoadout;
                break;
            case "Persona 4 Golden":
                if (Config.p4gConfig != null)
                    Config.p4gConfig.lastLoadout = SelectedLoadout;
                break;
            case "Persona 4 Golden (Vita)":
                if (Config.p4gVitaConfig != null)
                    Config.p4gVitaConfig.lastLoadout = SelectedLoadout;
                break;
            case "Persona 5":
                if (Config.p5Config != null)
                    Config.p5Config.lastLoadout = SelectedLoadout;
                break;
        }
    }

    public void ApplyConfigChanges(ConfigWindowViewModel configVm) {
        BaseFiles.Remember(SelectedGame, BaseFilesVariant);
        ModPath = configVm.OutputFolder;
        GamePath = configVm.ExePath;
        LauncherPath = configVm.LauncherPath;
        ElfPath = configVm.ElfPath;
        CheatsPath = configVm.CheatsPath;
        PatchesPath = configVm.PatchesPath;
        Pcsx2Path = configVm.Pcsx2Path;
        TexturesPath = configVm.TexturesPath;
        ConsolePath = configVm.ConsoleFolder;
        BuildsForConsole = configVm.BuildsForConsole;
        if (configVm.ShowPcsx2 && !configVm.SeparateFolders)
            CheatsPath = PatchesPath = TexturesPath = "";
        EmptySND = configVm.EmptySND;
        UseCpk = configVm.UseCpk;
        CreateIso = configVm.CreateIso;
        BuildFinished = configVm.BuildFinished;
        BuildWarning = configVm.BuildWarning;
        UpdateChangelog = configVm.UpdateChangelog;
        DeleteOldVersions = configVm.DeleteOldVersions;
        UpdatesEnabled = configVm.UpdatesEnabled;
        UpdateAll = configVm.UpdateAll;
        IsBuildEnabled = !string.IsNullOrEmpty(ModPath);

        switch (SelectedGame) {
            case "Persona 1 (PSP)":
                Config.p1pspConfig ??= new ConfigP1PSP();
                Config.p1pspConfig.modDir = ModPath;
                Config.p1pspConfig.isoPath = GamePath;
                Config.p1pspConfig.launcherPath = LauncherPath;
                Config.p1pspConfig.cheatsPath = CheatsPath;
                Config.p1pspConfig.texturesPath = TexturesPath;
                Config.p1pspConfig.createIso = CreateIso;
                SaveCommonConfig(Config.p1pspConfig);
                break;
            case "Persona 3 FES":
                Config.p3fConfig ??= new ConfigP3F();
                Config.p3fConfig.modDir = ModPath;
                Config.p3fConfig.isoPath = GamePath;
                Config.p3fConfig.elfPath = ElfPath;
                Config.p3fConfig.launcherPath = LauncherPath;
                Config.p3fConfig.cheatsPath = CheatsPath;
                Config.p3fConfig.patchesPath = PatchesPath;
                Config.p3fConfig.pcsx2Path = Pcsx2Path;
                Config.p3fConfig.texturesPath = TexturesPath;
                Config.p3fConfig.consolePath = ConsolePath ?? "";
                if (BuildsForConsole && !Config.p3fConfig.consoleBuild) Config.p3fConfig.pnachPluginDeclined = false;
                Config.p3fConfig.consoleBuild = BuildsForConsole;
                Config.p3fConfig.ps3Build = configVm.BuildsForPs3;
                Config.p3fConfig.ps3Path = configVm.Ps3Path;
                Config.p3fConfig.ps3Disk = configVm.BuildsPs3Disk;
                Config.p3fConfig.buildFinished = BuildFinished;
                Config.p3fConfig.buildWarning = BuildWarning;
                Config.p3fConfig.updateChangelog = UpdateChangelog;
                Config.p3fConfig.deleteOldVersions = DeleteOldVersions;
                Config.p3fConfig.updatesEnabled = UpdatesEnabled;
                Config.p3fConfig.updateAll = UpdateAll;
                SaveCommonConfig(Config.p3fConfig);
                break;
            case "Persona 3 Portable":
                Config.p3pConfig ??= new ConfigP3P();
                Config.p3pConfig.modDir = ModPath;
                Config.p3pConfig.isoPath = GamePath;
                Config.p3pConfig.launcherPath = LauncherPath;
                Config.p3pConfig.cheatsPath = CheatsPath;
                Config.p3pConfig.texturesPath = TexturesPath;
                Config.p3pConfig.cpkName = configVm.CpkFormats.Count > 0 ? configVm.CpkFormats[configVm.CpkFormatIndex] : "mod.cpk";
                CpkName = Config.p3pConfig.cpkName;
                SaveCommonConfig(Config.p3pConfig);
                break;
            case "Persona 4 Golden":
                Config.p4gConfig ??= new ConfigP4G();
                Config.p4gConfig.modDir = ModPath;
                Config.p4gConfig.exePath = GamePath;
                Config.p4gConfig.reloadedPath = LauncherPath;
                Config.p4gConfig.emptySND = EmptySND;
                Config.p4gConfig.useCpk = UseCpk;
                Config.p4gConfig.cpkLang = configVm.LanguageIndex switch {
                    1 => "data.cpk",
                    2 => "data_c.cpk",
                    3 => "data_k.cpk",
                    _ => "data_e.cpk"
                };
                CpkLang = Config.p4gConfig.cpkLang;
                SaveCommonConfig(Config.p4gConfig);
                break;
            case "Persona 4 Golden (Vita)":
                Config.p4gVitaConfig ??= new ConfigP4GVita();
                Config.p4gVitaConfig.modDir = ModPath;
                Config.p4gVitaConfig.cpkName = configVm.CpkFormats.Count > 0 ? configVm.CpkFormats[configVm.CpkFormatIndex] : "m0.cpk";
                CpkName = Config.p4gVitaConfig.cpkName;
                SaveCommonConfig(Config.p4gVitaConfig);
                break;
            case "Persona 5":
                Config.p5Config ??= new ConfigP5();
                Config.p5Config.modDir = ModPath;
                Config.p5Config.gamePath = GamePath;
                Config.p5Config.launcherPath = LauncherPath;
                Config.p5Config.CpkName = configVm.CpkName;
                CpkName = Config.p5Config.CpkName;
                SaveCommonConfig(Config.p5Config);
                break;
            case "Persona 5 Royal (PS4)":
                Config.p5rConfig ??= new ConfigP5R();
                Config.p5rConfig.modDir = ModPath;
                Config.p5rConfig.cpkName = configVm.CpkFormats.Count > 0 ? configVm.CpkFormats[configVm.CpkFormatIndex] : "mod.cpk";
                CpkName = Config.p5rConfig.cpkName;
                Config.p5rConfig.language = configVm.Languages.Count > 0 ? configVm.Languages[configVm.LanguageIndex] : "English";
                CpkLang = Config.p5rConfig.language;
                Config.p5rConfig.version = configVm.Versions.Count > 0 ? configVm.Versions[configVm.VersionIndex] : ">= 1.02";
                GameVersion = Config.p5rConfig.version;
                SaveCommonConfig(Config.p5rConfig);
                break;
            case "Persona 5 Royal (Switch)":
                Config.p5rSwitchConfig ??= new ConfigP5RSwitch();
                Config.p5rSwitchConfig.modDir = ModPath;
                Config.p5rSwitchConfig.gamePath = GamePath;
                Config.p5rSwitchConfig.launcherPath = LauncherPath;
                Config.p5rSwitchConfig.language = configVm.Languages.Count > 0 ? configVm.Languages[configVm.LanguageIndex] : "English";
                CpkLang = Config.p5rSwitchConfig.language;
                SaveCommonConfig(Config.p5rSwitchConfig);
                break;
            case "Persona 5 Strikers":
                Config.p5sConfig ??= new ConfigP5S();
                Config.p5sConfig.modDir = ModPath;
                SaveCommonConfig(Config.p5sConfig);
                break;
            case "Persona Q":
                Config.pqConfig ??= new ConfigPQ();
                Config.pqConfig.modDir = ModPath;
                Config.pqConfig.ROMPath = GamePath;
                Config.pqConfig.launcherPath = LauncherPath;
                SaveCommonConfig(Config.pqConfig);
                break;
            case "Persona Q2":
                Config.pq2Config ??= new ConfigPQ2();
                Config.pq2Config.modDir = ModPath;
                Config.pq2Config.ROMPath = GamePath;
                Config.pq2Config.launcherPath = LauncherPath;
                SaveCommonConfig(Config.pq2Config);
                break;
        }
        ApplyLastLoadoutConfig();
        UpdateConfig();
        UpdateLoaderState();
        AppendConsole("[INFO] Config saved");
    }

    private void SaveCommonConfig(dynamic config) {
        config.buildFinished = BuildFinished;
        config.buildWarning = BuildWarning;
        config.updateChangelog = UpdateChangelog;
        config.deleteOldVersions = DeleteOldVersions;
        config.updatesEnabled = UpdatesEnabled;
        config.updateAll = UpdateAll;
    }

    private async Task<string?> PickUnpackSource(string title, bool folder) {
        if (_dialogService == null) return null;
        return folder ? await _dialogService.ShowOpenFolderDialog(title) : await _dialogService.ShowOpenFileDialog(title, "CPK archive", "*.cpk", "*.CPK");
    }

    public async Task UnpackBaseFiles() {
        AppendConsole($"[INFO] Unpacking base files for {SelectedGame}...");
        IsBuildEnabled = false;
        try {
            var game = SelectedGame;
            var source = game switch {
                "Persona 5 Strikers" => ModPath,
                "Persona 4 Golden" or "Persona 5" => Path.GetDirectoryName(GamePath),
                "Persona 5 Royal (PS4)" or "Persona 5 Royal (Switch)" => await PickUnpackSource("Select CPK Folder", true),
                "Persona 4 Golden (Vita)" or "Persona Q" or "Persona Q2" => await PickUnpackSource("Select data.cpk", false),
                _ => GamePath,
            };
            if (string.IsNullOrEmpty(source)) {
                AppendConsole("[ERROR] Nothing to unpack. Set the game path in config");
                return;
            }

            if (!await CheckStrikersFolder()) return;

            var variant = BaseFilesVariant;
            var before = game == "Persona 5 Strikers" ? null : BaseFiles.Start(game);
            var isUnpacked = await Task.Run(async () => {
                switch (game) {
                    case "Persona 1 (PSP)": return await PacUnpacker.UnzipAndUnBin(source);
                    case "Persona 3 FES": return await PacUnpacker.Unzip(source);
                    case "Persona 3 Portable": return await PacUnpacker.UnzipAndUnpackCPK(source);
                    case "Persona 4 Golden": return PacUnpacker.Unpack(source, variant);
                    case "Persona 4 Golden (Vita)": return await PacUnpacker.UnpackP4GCPK(source);
                    case "Persona 5": return await PacUnpacker.UnpackP5CPK(source);
                    case "Persona 5 Royal (PS4)": return await PacUnpacker.UnpackP5RCPKs(source, CpkLang ?? "English", GameVersion ?? ">= 1.02");
                    case "Persona 5 Royal (Switch)": return await PacUnpacker.UnpackP5RSwitchCPKs(source, CpkLang ?? "English");
                    // Strikers just backs up
                    case "Persona 5 Strikers": global::AemulusModManager.Utilities.KT.Merger.Backup(source); return true;
                    case "Persona Q": return await PacUnpacker.UnpackPQCPK(source);
                    case "Persona Q2": return await PacUnpacker.UnpackPQ2CPK(source);
                    default: return false;
                }
            });
            if (game != "Persona 5 Strikers") BaseFiles.Finish(game, isUnpacked ? variant : before);
            if (!isUnpacked) return;
            AppendConsole("[INFO] Unpack finished!");
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Unpack failed: {ex.Message}");
        }
        finally {
            IsBuildEnabled = true;
        }
    }

    public async Task ImportAemulus() {
        if (_dialogService == null || await _dialogService.ShowOpenFolderDialog("Select Tekka's Aemulus Folder") is not { } folder) return;
        const string title = "Import";
        IsUiEnabled = IsBuildEnabled = false;
        try {
            var import = await Task.Run(() => AemulusImport.Open(folder, Config));
            var problem = import == null ? $"{folder} isn't the folder of Tekka's Aemulus." : !import.HasNews ? $"Nothing new in {import.Folder}." : import.FindSpaceProblem();
            if (problem != "") {
                await _dialogService.ShowNotification(problem, true, title);
                return;
            }
            if (!await _dialogService.ShowNotification(import!.Question, false, title)) return;
            _progressTimer.Start();
            await Task.Run(import.Run);
            BuildProgress.Stop();
            ShowImported();
            AppendConsole("[INFO] Import finished!");
            await _dialogService.ShowNotification(import.Report, true, title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            AppendConsole($"[ERROR] Import failed: {ex.Message}");
            await _dialogService.ShowNotification($"Import failed: {ex.Message}", true, title);
        }
        finally {
            _progressTimer.Stop();
            BuildProgress.Stop();
            ShowProgress();
            IsUiEnabled = true;
            IsBuildEnabled = !string.IsNullOrEmpty(ModPath);
        }
    }

    private void ShowImported() {
        var game = Config.game;
        BottomUpPriority = Config.bottomUpPriority;
        if (DarkMode != Config.darkMode) ToggleDarkMode();
        if (SelectedGame != game && GameList.Contains(game)) SelectedGame = game;
        else ChangeGame();
    }

    #endregion

    #region Context Menu / Package Operations

    /// <summary>
    /// Opens a file/folder picker to add packages.
    /// </summary>
    public async Task AddPackagesFromPicker(Window owner) {
        var sp = owner.StorageProvider;

        var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Select package archives to install",
            AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Archives") { Patterns = new[] { "*.7z", "*.zip", "*.rar" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } }
            }
        });

        if (files.Count == 0) return;

        var paths = files
            .Select(f => f.TryGetLocalPath() ?? f.Path.OriginalString)
            .Where(p => !string.IsNullOrEmpty(p))
            .ToArray();

        if (paths.Length == 0) return;

        IsUiEnabled = false;
        try {
            await ExtractPackages(paths!);
        }
        finally {
            IsUiEnabled = true;
        }
    }

    public async Task CreateNewPackage(Window owner) {
        var window = new Views.CreatePackageWindow { HasPlatforms = IrxRelease.GameIdOf(SelectedGame) != null };
        await window.ShowDialog(owner);

        if (window.ResultMetadata != null) {
            try {
                string dirName = !string.IsNullOrEmpty(window.ResultMetadata.version)
                    ? $"{window.ResultMetadata.name} {window.ResultMetadata.version}"
                    : window.ResultMetadata.name;
                dirName = string.Join("_", dirName.Split(Path.GetInvalidFileNameChars()));

                var pkgDir = Path.Combine(_dataDir, "Packages", SelectedGame, dirName);
                Directory.CreateDirectory(pkgDir);

                var xmlPath = FileManagement.ResolveCase(pkgDir, "Package.xml");
                using (var stream = File.Create(xmlPath))
                    _xsp.Serialize(stream, window.ResultMetadata);

                if (!string.IsNullOrEmpty(window.ThumbnailPath) && File.Exists(window.ThumbnailPath)) {
                    var ext = Path.GetExtension(window.ThumbnailPath).ToLower();
                    File.Copy(window.ThumbnailPath, Path.Combine(pkgDir, $"Preview{ext}"), true);
                }

                AppendConsole($"[INFO] Created new package: {dirName}");
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to create package: {ex.Message}");
            }

            RefreshPackageList();
        }
    }

    [RelayCommand]
    private void OpenPackageFolder() => OpenFolder(SelectedPackage?.path);

    [RelayCommand]
    private void OpenPackagesFolder() => OpenFolder("");

    public void UpdateMenu(bool isForPackages) {
        var isSingle = isForPackages && SelectedPackages.Count == 1;
        Menu = new PackageMenu(isForPackages ? SelectedPackages : [], SelectedGame) { CanConfigure = isSingle && HasPackageSettings, CanRebuildIrx = isSingle && HasIrxSource, CanUseOriginalIrx = isSingle && HasRebuiltIrx, CanUseLeftOutFiles = isSingle && HasLeftOutFiles };
    }

    private void OpenFolder(string? package) {
        var path = Path.Combine(_dataDir, "Packages", SelectedGame, package ?? "");
        if (package == null || !Directory.Exists(path)) return;
        try {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
            AppendConsole($"[INFO] Opened Packages/{SelectedGame}{(package == "" ? "" : $"/{package}")}");
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Couldn't open folder: {ex.Message}");
        }
    }

    private string PackageDirOf(DisplayedMetadata package) => Path.Combine(_dataDir, "Packages", SelectedGame, package.path);

    [RelayCommand]
    private async Task ConfigurePackage() {
        if (SelectedPackage == null || _dialogService == null || IrxRelease.GameIdOf(SelectedGame) is not { } gameId) return;
        var package = PackageDirOf(SelectedPackage);
        var settings = ModSettings.Load(gameId);
        if (!string.IsNullOrEmpty(HostDir))
            IrxPlugins.AdoptChanges(package, gameId, HostDir, settings);
        var window = new Views.ModSettingsWindow(new ModSettingsViewModel(package, SelectedPackage.name, SelectedGame, gameId, settings, _allPackages.Where(IsInUse).ToList()));
        var name = SelectedPackage.name;
        await window.ShowDialog(_dialogService.OwnerWindow);
        if (window.IsSaved)
            ParallelLogger.Log($"[INFO] Saved settings for {name}");
    }

    [RelayCommand]
    private async Task EditPackageMetadata() {
        if (SelectedPackage == null || string.IsNullOrEmpty(SelectedPackage.path)) return;
        if (_dialogService == null) return;

        var xmlPath = FileManagement.ResolveCase(_dataDir, "Packages", SelectedGame, SelectedPackage.path, "Package.xml");
        if (!File.Exists(xmlPath)) {
            AppendConsole($"[WARNING] No Package.xml found for {SelectedPackage.path}");
            return;
        }

        Metadata m = new() {
            name = SelectedPackage.name,
            author = SelectedPackage.author,
            id = SelectedPackage.id,
            version = SelectedPackage.version,
            link = SelectedPackage.link,
            description = SelectedPackage.description,
            skippedVersion = SelectedPackage.skippedVersion,
            platform = SelectedPackage.platform
        };

        var window = new Views.CreatePackageWindow(_dialogService.DialogWindow, m) { HasPlatforms = IrxRelease.GameIdOf(SelectedGame) != null };
        await window.ShowDialog(_dialogService.OwnerWindow);

        if (window.ResultMetadata != null) {
            window.ResultMetadata.replaces = SelectedPackage.replaces;
            window.ResultMetadata.depends = SelectedPackage.depends;
            window.ResultMetadata.optdepends = SelectedPackage.optdepends;
            window.ResultMetadata.conflicts = SelectedPackage.conflicts;
            window.ResultMetadata.incompatibleCheats = SelectedPackage.incompatibleCheats;
            window.ResultMetadata.irxSource = SelectedPackage.irxSource;
            try {
                using var stream = File.Create(xmlPath);
                _xsp.Serialize(stream, window.ResultMetadata);

                if (!string.IsNullOrEmpty(window.ThumbnailPath) && File.Exists(window.ThumbnailPath)) {
                    var pkgDir = Path.Combine(_dataDir, "Packages", SelectedGame, SelectedPackage.path);
                    foreach (var old in FileManagement.FindFiles(pkgDir, "Preview.*", false))
                        File.Delete(old);
                    var ext = Path.GetExtension(window.ThumbnailPath).ToLower();
                    File.Copy(window.ThumbnailPath, Path.Combine(pkgDir, $"Preview{ext}"), true);
                }
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Failed to save metadata: {ex.Message}");
            }
        }

        RefreshPackageList();
    }

    [RelayCommand]
    private async Task DeletePackage() {
        var packages = SelectedPackages.Where(package => !string.IsNullOrEmpty(package.path)).ToList();
        if (packages.Count == 0 || _dialogService == null) return;

        var names = packages.Take(MaxNamesInDelete).Select(package => $"- {package.name}{(package.name == package.path ? "" : $" ({package.path})")}").ToList();
        if (packages.Count > names.Count) names.Add($"- {packages.Count - names.Count} more");
        var confirmed = await _dialogService.ShowConfirmation(packages.Count == 1
            ? $"Are you sure you want to delete Packages/{SelectedGame}/{packages[0].path}?"
            : $"Delete these {packages.Count} packages?\n\n{string.Join('\n', names)}");
        if (!confirmed) return;

        foreach (var package in packages) {
            var path = PackageDirOf(package);
            if (!Directory.Exists(path)) continue;
            try {
                Directory.Delete(path, true);
                if (!string.IsNullOrEmpty(package.id)) _deletedPackages[package.id] = (_packageList.ToList().FindIndex(entry => entry.path == package.path), package.enabled);
                AppendConsole($"[INFO] Deleted Packages/{SelectedGame}/{package.path}");
            }
            catch (Exception ex) {
                AppendConsole($"[ERROR] Couldn't delete package: {ex.Message}");
            }
        }

        RefreshPackageList();
        SelectedPackage = null;
        Description = "";
        PreviewImage = DarkMode ? _placeholderImage_dark.Value : _placeholderImage_light.Value;
    }

    [RelayCommand]
    private async Task ZipPackage() {
        if (SelectedPackage == null || string.IsNullOrEmpty(SelectedPackage.path)) return;
        if (_dialogService == null) return;

        var pkgDir = Path.Combine(_dataDir, "Packages", SelectedGame, SelectedPackage.path);
        if (!Directory.Exists(pkgDir)) return;

        var savePath = await _dialogService.ShowSaveFileDialog(
            $"{SelectedPackage.path}.zip", "Zip archive", "*.zip");
        if (string.IsNullOrEmpty(savePath)) return;

        await Task.Run(() => {
            ParallelLogger.Log($"[INFO] Zipping {SelectedPackage.path}...");
            try {
                if (File.Exists(savePath)) File.Delete(savePath);
                ZipFile.CreateFromDirectory(pkgDir, savePath);
                ParallelLogger.Log($"[INFO] Created {savePath}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                ParallelLogger.Log($"[ERROR] Couldn't create {savePath} ({ex.Message})");
            }
        });
    }

    [RelayCommand]
    private void ConvertCPK() {
        if (SelectedPackage == null || string.IsNullOrEmpty(SelectedPackage.path)) return;
        if (SelectedGame != "Persona 4 Golden") return;

        var pkgDir = Path.Combine(_dataDir, "Packages", SelectedGame, SelectedPackage.path);
        if (!Directory.Exists(pkgDir)) return;

        var cpkBase = CpkLang != null ? Path.GetFileNameWithoutExtension(CpkLang) : "data_e";

        foreach (var folder in Directory.GetDirectories(pkgDir)) {
            var name = Path.GetFileName(folder);
            if (name.StartsWith("data0")) {
                var dest = Path.Combine(pkgDir, cpkBase);
                if (!Directory.Exists(dest))
                    Directory.Move(folder, dest);
            }
            else if (name.StartsWith("movie0")) {
                var dest = Path.Combine(pkgDir, "movie");
                if (!Directory.Exists(dest))
                    Directory.Move(folder, dest);
            }
        }

        var modsAem = FileManagement.ResolveCase(pkgDir, "mods.aem");
        if (File.Exists(modsAem)) {
            var text = File.ReadAllText(modsAem);
            text = Regex.Replace(text, "data0000[0-6]", cpkBase);
            File.WriteAllText(modsAem, text);
        }

        AppendConsole($"[INFO] Converted {SelectedPackage.path} to CPK structure");
    }

    [RelayCommand]
    private void HidePackage() => SetHidden(true);

    [RelayCommand]
    private void UnhidePackage() => SetHidden(false);

    private void SetHidden(bool hidden) {
        var packages = SelectedPackages;
        foreach (var package in packages.Where(package => package.hidden != hidden)) {
            package.hidden = hidden;
            foreach (var p in _packageList.Where(p => p.path == package.path))
                p.hidden = hidden;
            AppendConsole(hidden ? $"[INFO] Hid {package.name}" : $"[INFO] Unhid {package.name}");
        }
        SavePackages();
        ApplySearch();
        SelectPackages?.Invoke(packages);
    }

    [RelayCommand]
    private async Task UpdateSelectedPackage() {
        var packages = SelectedPackages.ToArray();
        if (packages.Length == 0 || !UpdatesEnabled || _dialogService == null) return;

        IsUiEnabled = false;
        try {
            _cancellationToken = new CancellationTokenSource();
            _updating = true;
            AppendConsole($"[INFO] Checking for updates for {JoinNames(packages.Select(package => package.name).ToList())}...");
            var updater = new PackageUpdater(_dialogService) { DeleteOldVersions = DeleteOldVersions, ShowNotes = UpdateChangelog };
            await updater.CheckForUpdate(packages, SelectedGame, _cancellationToken, true);
            _updating = false;

            var configTemp = Path.Combine(_configPath, "temp");
            if (Directory.Exists(configTemp))
                ReplacePackagesXML();

            RefreshPackageList();
            AppendConsole("[INFO] Finished checking for updates!");
        }
        finally {
            _updating = false;
            IsUiEnabled = true;
        }
    }

    [RelayCommand]
    private async Task UpdateAllPackages() {
        if (_updating || !UpdatesEnabled || _dialogService == null) return;

        IsUiEnabled = false;
        try {
            _updating = true;
            _cancellationToken = new CancellationTokenSource();
            AppendConsole("[INFO] Checking for updates for all applicable packages...");

            var updatableRows = _allPackages
                .Where(p => !string.IsNullOrEmpty(p.link) && !HasNewerCopy(p))
                .ToArray();

            var updater = new PackageUpdater(_dialogService) { DeleteOldVersions = DeleteOldVersions, ShowNotes = UpdateChangelog };
            if (await updater.CheckForUpdate(updatableRows, SelectedGame, _cancellationToken)) {
                var configTemp = Path.Combine(_configPath, "temp");
                if (Directory.Exists(configTemp))
                    ReplacePackagesXML();
                RefreshPackageList();
            }
            _updating = false;
            AppendConsole("[INFO] Finished checking for updates!");
        }
        finally {
            _updating = false;
            IsUiEnabled = true;
        }
    }

    private bool HasNewerCopy(DisplayedMetadata package) => PackageInstaller.IsOldCopy(package.path ?? "") || !string.IsNullOrEmpty(package.id) && _allPackages.Any(other => other.id == package.id && PackageVersion.IsNewer(other.version, package.version));

    public async Task ExtractPackages(string[] fileList) {
        string? loadout = null;
        bool dropped = false;
        var game = SelectedGame;
        var packagesDir = Path.Combine(_dataDir, "Packages", game);
        Directory.CreateDirectory(packagesDir);
        var problems = new List<string>();
        var fetchDir = "";

        foreach (var name in fileList.OrderBy(IrxRelease.IsConsoleOnly)) {
            var file = name;
            if (RemoteFiles.IsUrl(name)) {
                if (fetchDir == "") fetchDir = Directory.CreateTempSubdirectory("aemulus-remote-").FullName;
                var fetched = await FetchRemoteFile(name, Path.Combine(fetchDir, $"{Array.IndexOf(fileList, name)}"), problems);
                if (fetched == null) continue;
                file = fetched;
            }
            if (Directory.Exists(file)) {
                // Move directory directly into Packages
                AppendConsole($"[INFO] Moving {Path.GetFileName(file)} into Packages/{game}");
                var dest = Path.Combine(packagesDir, Path.GetFileName(file));
                int index = 2;
                while (Directory.Exists(dest)) {
                    dest = Path.Combine(packagesDir, $"{Path.GetFileName(file)} ({index})");
                    index++;
                }
                if (await Task.Run(() => FileManagement.MoveFolder(file, dest))) dropped = true;
                else problems.Add($"{Path.GetFileName(file)} couldn't be moved. Check log for details");
            }
            else if (IrxRelease.IsRelease(file)) {
                if (await AddLoader(file) is { Length: > 0 } problem) problems.Add($"{Path.GetFileName(file)} {problem}");
            }
            else if (Archives.IsArchive(file)) {
                var problem = await ExtractArchive(file, packagesDir, game);
                if (problem == "") dropped = true;
                else problems.Add($"{Path.GetFileName(file)} {problem}");
            }
            else if (Path.GetExtension(file).Equals(".xml", StringComparison.OrdinalIgnoreCase)) {
                // Import loadout XML
                loadout = await ImportLoadoutXml(file, game);
                if (loadout != null) dropped = true;
            }
            else {
                problems.Add($"{Path.GetFileName(file)} isn't a package or loadout");
            }
        }
        if (fetchDir != "") Directory.Delete(fetchDir, true);

        // Clean temp
        var tempPath = Path.Combine(_dataDir, "temp");
        if (Directory.Exists(tempPath)) {
            try { Directory.Delete(tempPath, true); } catch { }
        }

        foreach (var problem in problems)
            AppendConsole($"[WARNING] {problem}");
        if (problems.Count > 0 && _dialogService != null)
            await _dialogService.ShowNotification(string.Join("\n", problems), true, "Not Added");

        if (loadout != null) {
            _lastLoadout = loadout;
            LoadPackages();
            ApplyLastLoadoutConfig();
            UpdateConfig();
        }
        else if (dropped)
            await RefreshAfterAdding();
    }

    private async Task<string?> FetchRemoteFile(string url, string folder, List<string> problems) {
        if (RemoteFiles.IsWebLink(url)) {
            problems.Add($"{url} is a web link");
            return null;
        }
        var name = RemoteFiles.NameOf(url);
        AppendConsole($"[INFO] Copying {name} from {new Uri(url).Host}");
        using var cancellation = new CancellationTokenSource();
        var box = _dialogService?.CreateProgressBox(cancellation);
        if (box != null) {
            box.Title = "Copying Package";
            box.FindControl<ProgressBar>("ProgressBar")!.IsIndeterminate = true;
            await _dialogService!.UpdateProgress(box, 0, $"Copying {name}", "");
            await _dialogService.ShowProgressBox(box);
        }
        try {
            return await RemoteFiles.Fetch(url, folder, cancellation.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception) {
            problems.Add(ex is OperationCanceledException ? $"{name} was cancelled" : $"{name} couldn't be copied: {ex.Message.TrimEnd('.')}");
            return null;
        }
        finally {
            if (box != null) await _dialogService!.CloseProgressBox(box);
        }
    }

    private async Task<string> ExtractArchive(string file, string packagesDir, string game) {
        var tempDir = Path.Combine(_dataDir, "temp");
        Directory.CreateDirectory(tempDir);

        AppendConsole($"[INFO] Extracting {Path.GetFileName(file)} into Packages/{game}");

        if (!await Task.Run(() => Archives.Extract(file, tempDir))) {
            Directory.Delete(tempDir, true);
            return "couldn't be extracted. Check log for details";
        }

        // Determine destination
        var entries = Directory.GetFileSystemEntries(tempDir);
        if (entries.Length > 1) {
            // Multiple items: use archive name as folder
            var dest = Path.Combine(packagesDir, Path.GetFileNameWithoutExtension(file));
            int index = 2;
            while (Directory.Exists(dest)) {
                dest = Path.Combine(packagesDir, $"{Path.GetFileNameWithoutExtension(file)} ({index})");
                index++;
            }
            Directory.Move(tempDir, dest);
        }
        else if (entries.Length == 1 && Directory.Exists(entries[0])) {
            // Single folder: move it
            var dest = Path.Combine(packagesDir, Path.GetFileName(entries[0]));
            int index = 2;
            while (Directory.Exists(dest)) {
                dest = Path.Combine(packagesDir, $"{Path.GetFileName(entries[0])} ({index})");
                index++;
            }
            Directory.Move(entries[0], dest);
            try { Directory.Delete(tempDir, true); } catch { }
        }
        else return "has no package";
        return "";
    }

    private async Task<string?> ImportLoadoutXml(string file, string game) {
        AppendConsole($"[INFO] Trying to import {Path.GetFileName(file)} as a loadout xml");
        try {
            using var stream = File.OpenRead(file);
            var packages = (Packages?)_xp.Deserialize(stream);
            if (packages?.packages == null) return null;

            var loadoutName = Path.GetFileNameWithoutExtension(file);
            var loadoutFile = Path.Combine(_configPath, game, $"{loadoutName}.xml");

            if (File.Exists(loadoutFile)) {
                if (_dialogService != null) {
                    await _dialogService.ShowNotification($"A loadout named \"{loadoutName}\" already exists.");
                    var (newName, _) = await _dialogService.ShowInputDialog("Enter a new name for the loadout:");
                    if (string.IsNullOrWhiteSpace(newName)) return null;
                    loadoutName = newName;
                    loadoutFile = Path.Combine(_configPath, game, $"{loadoutName}.xml");
                }
            }

            // Copy file
            Directory.CreateDirectory(Path.GetDirectoryName(loadoutFile)!);
            File.Copy(file, loadoutFile, true);
            return loadoutName;
        }
        catch (Exception ex) {
            AppendConsole($"[ERROR] Invalid loadout xml: {ex.Message}");
            return null;
        }
    }

    [RelayCommand]
    private async Task EditLoadout() {
        if (SelectedLoadout == null || _loadoutChanging || _dialogService == null) return;

        var window = new Views.CreateEditLoadoutWindow(_dialogService.DialogWindow, SelectedGame, SelectedLoadout, true);
        await window.ShowDialog(_dialogService.OwnerWindow);
        _lastLoadout = window.ResultName ?? _lastLoadout;
        LoadPackages();
        ApplyLastLoadoutConfig();
        UpdateConfig();
    }

    [RelayCommand]
    private void ToggleShowHidden() {
        Config.showHiddenPackages = !Config.showHiddenPackages;
        UpdateConfig();
        ShowHiddenPackages = !ShowHiddenPackages;
    }

    [RelayCommand]
    private void ToggleDarkMode() {
        DarkMode = !DarkMode;
        Config.darkMode = DarkMode;
        LoadPreviewImage(SelectedPackage);
        UpdateConfig();

        // Switch Avalonia theme variant - DynamicResource ThemeDictionaries handle the rest
        if (Application.Current != null)
            Application.Current.RequestedThemeVariant = DarkMode ? ThemeVariant.Dark : ThemeVariant.Light;

        AppendConsole(DarkMode ? "[INFO] Switched to dark mode." : "[INFO] Switched to light mode.");
    }

    public void ToggleSelectedPackageEnabled() => TogglePackages(SelectedPackages, SelectedPackages.Any(package => !package.enabled && !package.isUnusable));

    #endregion

    #region Selection Changes

    partial void OnSelectedPackageChanged(DisplayedMetadata? value) {
        ShowDescription();
        LoadPreviewImage(value);
        HasPackageSettings = value?.type?.HasPlugins == true && IrxRelease.GameIdOf(SelectedGame) is { } gameId && ModSettingsViewModel.HasSettings(PackageDirOf(value), gameId);
        HasIrxSource = value?.type?.HasPlugins == true && !string.IsNullOrWhiteSpace(value.irxSource);
        HasRebuiltIrx = value?.type?.HasPlugins == true && IrxFilesOf(value).Any(plugin => RebuiltIrx.Find(plugin) != null);
    }

    private static readonly Lazy<Bitmap?> _placeholderImage_dark = new(() => {
        try {
            var uri = new Uri("avares://AemulusPackageManager/Assets/Preview-dark.png");
            using var stream = global::Avalonia.Platform.AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch { return null; }
    });

    private static readonly Lazy<Bitmap?> _placeholderImage_light = new(() => {
        try {
            var uri = new Uri("avares://AemulusPackageManager/Assets/Preview-light.png");
            using var stream = global::Avalonia.Platform.AssetLoader.Open(uri);
            return new Bitmap(stream);
        }
        catch { return null; }
    });

    private void LoadPreviewImage(DisplayedMetadata? package) {

        if (package == null || string.IsNullOrEmpty(package.path)) {
            PreviewImage = DarkMode ? _placeholderImage_dark.Value : _placeholderImage_light.Value;
            return;
        }

        var packageDir = Path.Combine(_dataDir, "Packages", SelectedGame, package.path);

        if (!Directory.Exists(packageDir)) {
            PreviewImage = DarkMode ? _placeholderImage_dark.Value : _placeholderImage_light.Value;
            return;
        }

        try {
            var previewFiles = FileManagement.FindFiles(packageDir, "Preview.*", false);
            if (previewFiles.Length > 0) {
                var bytes = File.ReadAllBytes(previewFiles[0]);
                using var ms = new MemoryStream(bytes);
                PreviewImage = new Bitmap(ms);
                return;
            }
        }
        catch (Exception ex) {
            Console.WriteLine($"[ERROR] Failed to load preview image: {ex.Message}");
        }

        PreviewImage = DarkMode ? _placeholderImage_dark.Value : _placeholderImage_light.Value;
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    partial void OnShowHiddenPackagesChanged(bool value) => ApplySearch();

    private void ApplySearch() {
        var search = (SearchText ?? "").ToLowerInvariant();
        // Filter the already built DisplayedMetadata list for consistent display names
        var filtered = new ObservableCollection<DisplayedMetadata>(
            ArrangePackages().Where(dm => ShowHiddenPackages || !dm.hidden).Where(dm => search.Length == 0 ||
                (!string.IsNullOrEmpty(dm.name) && dm.name.ToLowerInvariant().Contains(search)) ||
                (!string.IsNullOrEmpty(dm.author) && dm.author.ToLowerInvariant().Contains(search)) ||
                (!string.IsNullOrEmpty(dm.path) && dm.path.ToLowerInvariant().Contains(search))
            )
        );
        DisplayedPackages = filtered;
    }

    #endregion

    private static IBrush BrushForLine(string line) {
        if (line.Contains("[ERROR]")) return SolidColorBrush.Parse("#FF6060");
        if (line.Contains("[WARNING]")) return SolidColorBrush.Parse("#FFD060");
        if (line.Contains("[DEBUG]")) return SolidColorBrush.Parse("#60A0FF");
        return SolidColorBrush.Parse("#90EE90");
    }

    public void AppendConsole(string message) {
        if (message.Contains("[DEBUG]") && Environment.GetEnvironmentVariable("DEBUG_LOGGING") != "1")
            return;
        ConsoleEntries.Add(new LogEntry(message, BrushForLine(message)));
    }

    public void AppendConsoleRaw(string text) {
        if (text.Contains("[DEBUG]") && Environment.GetEnvironmentVariable("DEBUG_LOGGING") != "1")
            return;
        // Raw text may contain multiple newline-terminated lines from ParallelLogger
        foreach (var line in text.Split('\n')) {
            var trimmed = line.TrimEnd('\r');
            if (trimmed.Length > 0)
                ConsoleEntries.Add(new LogEntry(trimmed, BrushForLine(trimmed)));
        }
    }

    [RelayCommand]
    private void ClearConsole() {
        ConsoleEntries.Clear();
    }

    public void UpdateGameAccentColor() {
        _dialogService?.DialogWindow.UpdateAccentColors(SelectedGame);
        GameAccentColor = SolidColorBrush.Parse(Converters.GameColorConverter.GetHex(SelectedGame));
    }

    private async void UpdateStats() {
        var request = ++_statsRequest;
        var packagesDir = Path.Combine(_dataDir, "Packages", SelectedGame);
        var fileStats = await Task.Run(() => {
            try {
                var numFiles = Directory.GetFiles(packagesDir, "*", SearchOption.AllDirectories).Length;
                var dirSize = AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(
                    new DirectoryInfo(packagesDir).GetDirectorySize());
                return $"{numFiles:N0} files \u2022 {dirSize} \u2022 ";
            }
            catch {
                return "";
            }
        });
        if (request != _statsRequest) return;
        _fileStats = fileStats;
        ShowStats();
    }

    private void ShowStats() {
        var version = _appVersion[.._appVersion.LastIndexOf('.')];
        var hidden = _packageList.Count(x => x.hidden);
        PackageStats = $"{_packageList.Count - hidden} packages \u2022 {_packageList.Count(x => IsOn(x) && !x.hidden && !NeedsLoader(x))} enabled \u2022 {(hidden > 0 ? $"{hidden} hidden \u2022 " : "")}{_fileStats}v{version}";
    }
}

public record LogEntry(string Text, IBrush Foreground);
