using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.Collections.Specialized;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Threading;
using AemulusModManager.Avalonia.ViewModels;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.PackageUpdating;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AemulusModManager.Avalonia.Views;

public partial class MainWindow : Window {
    private MainWindowViewModel ViewModel => (MainWindowViewModel)DataContext!;
    private DialogService? _dialogService;
    private PackageDownloader? _packageDownloader;
    private TextBoxOutputter? _outputter;

    // Browser state
    private bool _browserInitialized;
    private string? _browserGameName;
    private int _page = 1;
    private bool _searched;
    private bool _filterChanging;
    private int _feedRequest;
    private static readonly HttpClient _categoryClient = new();
    private readonly Dictionary<(GameFilter, TypeFilter), Task<List<GameBananaCategory>>> _cats = new();
    private List<GameBananaCategory> _shownCats = new();

    // Row reorder drag state (mirrors ContextDragBehavior internals)
    private int _dragRowIndex = -1;
    private int _dropFromIndex = -1;   // held across DoDragDrop await
    private Point _dragStartPoint;
    private PointerPressedEventArgs? _triggerEvent;
    private bool _dragLock;
    private bool _dragCaptured;
    private DataGridRow? _pressedInSelection;
    public string[]? Args;

    public MainWindow() : this(null) { }

    public MainWindow(string[]? args) {
        Args = args;
        InitializeComponent();
        DataContext = new MainWindowViewModel();
        SetupConsoleRedirect();
        SetupDragDrop();
        SetupPackageGridDragDrop();
        ViewModel.PropertyChanged += (_, e) => {
            if (e.PropertyName == nameof(ViewModel.GameAccentColor))
                Resources["GameAccentIndicator"] = ViewModel.GameAccentColor;
            else if (e.PropertyName == nameof(ViewModel.SelectedGame))
                ShowTypeColumn();
        };
        Resources["GameAccentIndicator"] = ViewModel.GameAccentColor;
        ShowTypeColumn();
        ViewModel.ConsoleEntries.CollectionChanged += (_, e) => {
            var tb = this.FindControl<SelectableTextBlock>("ConsoleText");
            if (tb == null) return;
            if (e.Action == NotifyCollectionChangedAction.Reset) {
                tb.Inlines?.Clear();
            }
            else if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null) {
                foreach (LogEntry entry in e.NewItems)
                    tb.Inlines?.Add(new Run(entry.Text + "\n") { Foreground = entry.Foreground });
                this.FindControl<ScrollViewer>("ConsoleScroll")?.ScrollToEnd();
            }
        };
    }

    private void SetupPackageGridDragDrop() {
        // Attach per-row pointer handlers the same way ContextDragBehavior does:
        // use LoadingRow so each DataGridRow gets the handlers directly.
        PackageGrid.LoadingRow += OnPackageGridRowLoading;
        PackageGrid.UnloadingRow += OnPackageGridRowUnloading;
        PackageGrid.AddHandler(DragDrop.DragOverEvent, OnPackageGridDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        PackageGrid.AddHandler(DragDrop.DropEvent, OnPackageGridDrop, RoutingStrategies.Bubble, handledEventsToo: true);
        PackageGrid.AddHandler(ContextRequestedEvent, OnPackageGridContextRequested, RoutingStrategies.Tunnel);
        PackageGrid.SelectionChanged += (_, _) => ViewModel.SelectedPackages = PackageGrid.SelectedItems.OfType<DisplayedMetadata>().ToList();
        ViewModel.SelectPackages = packages => {
            PackageGrid.SelectedItems.Clear();
            foreach (var package in packages.Where(ViewModel.DisplayedPackages.Contains))
                PackageGrid.SelectedItems.Add(package);
        };
    }

    private void OnPackageGridContextRequested(object? sender, ContextRequestedEventArgs e) =>
        ViewModel.UpdateMenu(ViewModel.SelectedPackages.Count > 0 && (!e.TryGetPosition(PackageGrid, out _) || IsInRow(e.Source)));

    private static bool IsInRow(object? source) => (source as Visual)?.FindAncestorOfType<DataGridRow>(true) != null;

    private void ShowTypeColumn() => PackageGrid.Columns.Single(column => column.Header is "Type").IsVisible = IrxRelease.GameIdOf(ViewModel.SelectedGame) != null;

    private void OnPackageGridRowLoading(object? sender, DataGridRowEventArgs e) {
        var hidden = e.Row.DataContext is DisplayedMetadata { hidden: true };
        e.Row.Classes.Set("hidden", hidden);
        e.Row.BindClass("needsLoader", new Binding(nameof(DisplayedMetadata.needsLoader)), null!);
        ToolTip.SetTip(e.Row, hidden ? "Hidden packages aren't built" : null);
        e.Row.AddHandler(PointerPressedEvent, OnRowPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        e.Row.AddHandler(PointerMovedEvent, OnRowPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        e.Row.AddHandler(PointerReleasedEvent, OnRowPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        e.Row.AddHandler(PointerCaptureLostEvent, OnRowPointerCaptureLost, RoutingStrategies.Direct, handledEventsToo: true);
        e.Row.AddHandler(DragDrop.DragEnterEvent, OnRowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        e.Row.AddHandler(DragDrop.DragOverEvent, OnRowDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        e.Row.AddHandler(DragDrop.DropEvent, OnRowDrop, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnPackageGridRowUnloading(object? sender, DataGridRowEventArgs e) {
        e.Row.RemoveHandler(PointerPressedEvent, OnRowPointerPressed);
        e.Row.RemoveHandler(PointerMovedEvent, OnRowPointerMoved);
        e.Row.RemoveHandler(PointerReleasedEvent, OnRowPointerReleased);
        e.Row.RemoveHandler(PointerCaptureLostEvent, OnRowPointerCaptureLost);
        e.Row.RemoveHandler(DragDrop.DragEnterEvent, OnRowDragOver);
        e.Row.RemoveHandler(DragDrop.DragOverEvent, OnRowDragOver);
        e.Row.RemoveHandler(DragDrop.DropEvent, OnRowDrop);
    }

    private void OnRowPointerPressed(object? sender, PointerPressedEventArgs e) {
        if (sender is not DataGridRow row) return;
        if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed) return;

        var list = ViewModel.DisplayedPackages;
        _dragRowIndex = -1;
        for (int i = 0; i < list.Count; i++) {
            if (ReferenceEquals(list[i], row.DataContext)) {
                _dragRowIndex = i;
                break;
            }
        }
        if (_dragRowIndex < 0) return;

        // Use root-relative coords (same as ContextDragBehavior: GetPosition(null))
        _dragStartPoint = e.GetPosition(null);
        _triggerEvent = e;
        _dragLock = true;
        _dragCaptured = true;
        _pressedInSelection = null;
        if (e.KeyModifiers == KeyModifiers.None && ViewModel.SelectedPackages.Count > 1 && row.DataContext is DisplayedMetadata package && ViewModel.SelectedPackages.Contains(package) && (e.Source as Visual)?.FindAncestorOfType<Button>(true) == null) {
            _pressedInSelection = row;
            e.Handled = true;
        }
    }

    private async void OnRowPointerMoved(object? sender, PointerEventArgs e) {
        if (!_dragCaptured || _triggerEvent == null) return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;

        var diff = _dragStartPoint - e.GetPosition(null);
        if (Math.Abs(diff.X) <= 3 && Math.Abs(diff.Y) <= 3) return;

        if (_dragLock)
            _dragLock = false;
        else
            return;

        var triggerEvent = _triggerEvent;
        _triggerEvent = null;
        _pressedInSelection = null;
        _dropFromIndex = _dragRowIndex;

        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(RowFormat, "1"));
        try {
            await DragDrop.DoDragDropAsync(triggerEvent, data, DragDropEffects.Move);
        }
        finally {
            _dropFromIndex = -1;
        }
    }

    private void OnRowPointerReleased(object? sender, PointerReleasedEventArgs e) {
        if (_pressedInSelection?.DataContext is DisplayedMetadata package) PackageGrid.SelectedItem = package;
        _pressedInSelection = null;
        if (!_dragCaptured) return;
        _triggerEvent = null;
        _dragLock = false;
        _dragRowIndex = -1;
        _dragCaptured = false;
    }

    private void OnRowPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) {
        _triggerEvent = null;
        _dragLock = false;
        _dragCaptured = false;
        _dragRowIndex = -1;
    }

    private void OnRowDragOver(object? sender, DragEventArgs e) {
        if (_dropFromIndex >= 0) {
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void OnRowDrop(object? sender, DragEventArgs e) {
        var fromIndex = _dropFromIndex;
        _dropFromIndex = -1;
        if (fromIndex < 0) return;
        e.Handled = true;

        var row = sender as DataGridRow;
        if (row?.DataContext is not DisplayedMetadata destItem) return;
        var list = ViewModel.DisplayedPackages;
        var toIndex = -1;
        for (int i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], destItem)) { toIndex = i; break; }
        MoveDragged(fromIndex, toIndex);
    }

    private void MoveDragged(int fromIndex, int toIndex) {
        var list = ViewModel.DisplayedPackages;
        if (fromIndex < 0 || toIndex < 0 || fromIndex >= list.Count || toIndex >= list.Count || fromIndex == toIndex) return;
        ViewModel.MovePackages(ViewModel.SelectedPackages.Contains(list[fromIndex]) ? ViewModel.SelectedPackages : [list[fromIndex]], list[toIndex], toIndex > fromIndex);
    }

    private void OnPackageGridDragOver(object? sender, DragEventArgs e) {
        if (_dropFromIndex < 0) return;
        e.DragEffects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnPackageGridDrop(object? sender, DragEventArgs e) {
        // Fallback: catches drops on the DataGrid background (not on a row).
        var fromIndex = _dropFromIndex;
        _dropFromIndex = -1;
        if (fromIndex < 0) return;
        e.Handled = true;

        var pos = e.GetPosition(PackageGrid);
        MoveDragged(fromIndex, GetRowIndexAtY(pos.Y));
    }

    private int GetRowIndexAtY(double yInGrid) {
        var list = ViewModel.DisplayedPackages;
        foreach (var row in PackageGrid.GetVisualDescendants().OfType<DataGridRow>()) {
            var origin = row.TranslatePoint(new Point(0, 0), PackageGrid);
            if (origin == null) continue;
            double top = origin.Value.Y;
            double bottom = top + row.Bounds.Height;
            if (yInGrid >= top && yInGrid < bottom) {
                for (int i = 0; i < list.Count; i++)
                    if (ReferenceEquals(list[i], row.DataContext))
                        return i;
            }
        }
        return -1;
    }

    private void SetupDragDrop() {
        AddHandler(DragDrop.DragEnterEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeave, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private static readonly DataFormat<string> RowFormat = DataFormat.CreateStringApplicationFormat("aemulus-row");

    private static bool IsRowDrag(DragEventArgs e) => e.DataTransfer.Contains(RowFormat);

    private static bool HasFiles(IDataTransfer data) => data.Contains(DataFormat.File) || data.Contains(DataFormat.Text);

    private static readonly DataFormat<byte[]> KdeUrlFormat = DataFormat.CreateBytesPlatformFormat("application/x-kde4-urilist");

    private bool IsX11Window => TryGetPlatformHandle()?.HandleDescriptor == "XID";

    private string[] GetDroppedPaths(IDataTransfer data) {
        // Primary: Avalonia storage items (works on X11 and sometimes Wayland)
        var paths = (data.TryGetFiles() ?? []).Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
        var urls = OperatingSystem.IsLinux() && data.Contains(DataFormat.File) ? ReadUrls(IsX11Window ? X11Drop.ReadUriList() : Encoding.UTF8.GetString(data.TryGetValue(KdeUrlFormat) ?? [])).Where(RemoteFiles.IsUrl).ToArray() : [];
        if (paths.Length + urls.Length > 0) return [.. paths, .. urls];

        // Split on both \r and \n, skip comment lines, handle file:// and file:///.
        return ReadUrls(data.TryGetText());
    }

    private static string[] ReadUrls(string? text) => (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => !Uri.TryCreate(line, UriKind.Absolute, out var uri) ? null : uri.IsFile ? uri.LocalPath : line).OfType<string>().ToArray();

    private void OnDragOver(object? sender, DragEventArgs e) {
        if (IsRowDrag(e)) return;
        if (HasFiles(e.DataTransfer)) {
            e.DragEffects = DragDropEffects.Copy;
            DropOverlay.IsVisible = true;
            e.Handled = true;
        }
    }

    private void OnDragLeave(object? sender, DragEventArgs e) {
        // Only hide the overlay when the cursor leaves a row during a file drag
        // (not during a row reorder).
        if (_dropFromIndex < 0)
            DropOverlay.IsVisible = false;
    }

    private async void OnDrop(object? sender, DragEventArgs e) {
        if (IsRowDrag(e)) return;
        DropOverlay.IsVisible = false;
        e.Handled = true;

        var paths = GetDroppedPaths(e.DataTransfer);
        var mayBeClipboard = OperatingSystem.IsLinux() && IsX11Window && X11Drop.MayBeClipboard();
        if (mayBeClipboard && ViewModel.IsUiEnabled && _dialogService != null) {
            const string advice = "To drop another file, copy it in your file manager first and then drop it, or add it with the + button.";
            if (paths.Length == 0) {
                await _dialogService.ShowNotification($"Hyprland gave Aemulus what you last copied instead of what you dropped, so nothing was added.\n\n{advice}");
                return;
            }
            if (!await _dialogService.ShowNotification($"Hyprland can mix up what you drop with what you last copied. Did you drop {(paths.Length == 1 ? "this" : "these")}?\n\n{string.Join("\n", paths.Select(path => Uri.UnescapeDataString(Path.GetFileName(path.TrimEnd('/')))))}\n\n{advice}", false)) return;
        }
        if (paths.Length == 0 || !ViewModel.IsUiEnabled) {
            if (_dialogService != null) await _dialogService.ShowNotification(paths.Length == 0 ? "Aemulus couldn't find a file in what you dropped. Drop a package's folder, .zip, .7z or .rar, or a loadout's .xml." : "Aemulus is still busy. Drop it again once that's done.");
            return;
        }

        ViewModel.IsUiEnabled = false;
        try {
            await ViewModel.ExtractPackages(paths);
        }
        finally {
            ViewModel.IsUiEnabled = true;
        }
    }

    private void PackageGrid_KeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Space) {
            ViewModel.ToggleSelectedPackageEnabled();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete) {
            ViewModel.DeletePackageCommand.Execute(null);
            e.Handled = true;
        }
    }

    private async void AddPackage_Click(object? sender, RoutedEventArgs e) {
        await ViewModel.AddPackagesFromPicker(this);
    }

    private async void CreatePackage_Click(object? sender, RoutedEventArgs e) {
        await ViewModel.CreateNewPackage(this);
    }

    private void SetupConsoleRedirect() {
        var logPath = Path.Combine(Utilities.AppPaths.DataDir, "Aemulus.log");
        var sw = new StreamWriter(logPath, false, Encoding.UTF8, 4096) { AutoFlush = true };
        _outputter = new TextBoxOutputter(sw);
        _outputter.WriteEvent += OnConsoleWrite;
        _outputter.WriteLineEvent += OnConsoleWriteLine;
        Console.SetOut(_outputter);
    }

    private void OnConsoleWrite(object? sender, ConsoleWriterEventArgs e) {
        Dispatcher.UIThread.Post(() => ViewModel.AppendConsoleRaw(e.Value));
    }

    private void OnConsoleWriteLine(object? sender, ConsoleWriterEventArgs e) {
        Dispatcher.UIThread.Post(() => ViewModel.AppendConsole(e.Value));
    }

    protected override void OnOpened(EventArgs e) {
        base.OnOpened(e);
        _dialogService = new DialogService(this);
        _packageDownloader = new PackageDownloader(_dialogService);
        ViewModel.SetDialogService(_dialogService);
        // Required to ensure colors get set once the dialog service is available.
        ViewModel.UpdateGameAccentColor();
        _ = AskForSetup(_dialogService);

        if (Args != null && Args.Length >= 1) {
            if (Args[0].Contains("://")) {
                _ = _packageDownloader.DownloadTaskIPC(Args[0]);
            }
        }
    }

    private async Task AskForSetup(DialogService dialogService) {
        if (!ProtocolRegistration.CheckRegistration() && !ViewModel.Config.skipProtocolPrompt)
            await AskToRegisterProtocol(dialogService);
        await ViewModel.AskForIrxLoader();
    }

    private async Task AskToRegisterProtocol(DialogService dialogService) {
        var box = new NotificationBox(dialogService.DialogWindow, "The Aemulus Protocol is not registered. Would you like to register it now? This is required for some features such as downloading packages directly from GameBanana.\n\nYou can also register it later in the config window.", false, true);
        await box.ShowDialog(this);
        if (box.Never) {
            ViewModel.Config.skipProtocolPrompt = true;
            ViewModel.UpdateConfig();
        }
        else if (box.YesNo)
            await RegisterProtocol(dialogService, this);
    }

    private static async Task RegisterProtocol(DialogService dialogService, Window owner) {
        var registered = await Task.Run(ProtocolRegistration.RegisterProtocol);
        await new NotificationBox(dialogService.DialogWindow, registered ? "Protocol registered! You may now use 1-Click Install links." : "The protocol couldn't be registered. Check the console for details.").ShowDialog(owner);
    }

    private void SetupGuide_Click(object? sender, PointerPressedEventArgs e) {
        try { Process.Start(new ProcessStartInfo("https://gamebanana.com/tuts/13379") { UseShellExecute = true }); } catch { }
    }

    private void SupportTekka_Click(object? sender, PointerPressedEventArgs e) {
        try { Process.Start(new ProcessStartInfo("https://ko-fi.com/tekka") { UseShellExecute = true }); } catch { }
    }

    private void SupportMe_Click(object? sender, PointerPressedEventArgs e) {
        try { Process.Start(new ProcessStartInfo("https://ko-fi.com/alexankitty") { UseShellExecute = true }); } catch { }
    }

    private async void ConfigButton_Click(object? sender, RoutedEventArgs e) {
        var configVm = ViewModel.CreateConfigViewModel();
        var configWindow = new ConfigWindow(configVm);
        configWindow.UnpackRequested += async () => {
            ViewModel.ApplyConfigChanges(configVm);
            await ViewModel.UnpackBaseFiles();
        };
        configWindow.IrxLoaderRequested += async install => {
            ViewModel.ApplyConfigChanges(configVm);
            if (install) await ViewModel.InstallIrxLoader(true);
            else ViewModel.RemoveIrxLoader();
            return ViewModel.IsLoaderInPcsx2;
        };
        configWindow.RegisterProtocolRequested += async () => {
            if (_dialogService != null)
                await RegisterProtocol(_dialogService, configWindow);
        };
        await configWindow.ShowDialog(this);
        ViewModel.ApplyConfigChanges(configVm);
    }

    private async void IrxWarning_Click(object? sender, RoutedEventArgs e) => await ViewModel.SetUpIrxLoader();

    private async void DependencyWarning_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button { DataContext: DisplayedMetadata package })
            await ViewModel.ResolveDependencies(package);
    }

    private async void ConflictWarning_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button { DataContext: DisplayedMetadata package })
            await ViewModel.ResolveConflicts(package);
    }

    private async void IrxProblem_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button { DataContext: DisplayedMetadata package })
            await ViewModel.ResolveIrxProblem(package);
    }

    private void PackageCheckBox_Click(object? sender, RoutedEventArgs e) {
        if (sender is CheckBox { DataContext: DisplayedMetadata package } checkBox && ViewModel.SelectedPackages.Contains(package))
            ViewModel.TogglePackages(ViewModel.SelectedPackages, checkBox.IsChecked == true);
    }

    private void OnPackageCheckedChanged(object? sender, RoutedEventArgs e) {
        if (sender is CheckBox checkBox && checkBox.DataContext is DisplayedMetadata package)
            ViewModel.TogglePackageEnabled(package, checkBox.IsChecked == true);
    }

    #region Download Tab

    private static readonly GameBananaCategory AllCategory = new() { Name = "All", ID = null };
    private static readonly GameBananaCategory NoneCategory = new() { Name = "- - -", ID = null };

    private static readonly string[] GameIds = { "12961", "8502", "8583", "8263", "15703", "7545", "8464", "17354", "9099", "14377", "9561" };
    private static readonly string[] GameNames = { "Persona 1 (PSP)", "Persona 3 FES", "Persona 3 Portable", "Persona 4 Golden", "Persona 4 Golden (Vita)", "Persona 5", "Persona 5 Royal (PS4)", "Persona 5 Royal (Switch)", "Persona 5 Strikers", "Persona Q", "Persona Q2" };
    private static readonly string[] TypeNames = { "Mod", "Wip", "Sound", "Tool", "Tutorial" };

    public static string? GameNameOf(int? gameBananaId) => Array.IndexOf(GameIds, gameBananaId?.ToString()) is >= 0 and var index ? GameNames[index] : null;

    private int GetGameFilterIndex() {
        var game = ViewModel.SelectedGame;
        var idx = Array.IndexOf(GameNames, game);
        return idx >= 0 ? idx : 0;
    }

    private async void InitializeBrowser() {
        if (_browserInitialized && _browserGameName == ViewModel.SelectedGame) return;
        _browserInitialized = true;
        _browserGameName = ViewModel.SelectedGame;
        _filterChanging = true;
        _page = 1;

        GameFilterBox.ItemsSource = GameNames;
        GameFilterBox.SelectedIndex = GetGameFilterIndex();

        TypeBox.ItemsSource = new[] { "Mods", "WiPs", "Sounds", "Tools", "Tutorials" };
        TypeBox.SelectedIndex = 0;

        FilterBox.ItemsSource = new[] { "Featured", "Recent", "Popular" };
        FilterBox.SelectedIndex = 1;

        _filterChanging = false;

        UpdateCategoryBoxes();
        await RefreshFilter();
    }

    private Task<List<GameBananaCategory>> GetCategories(GameFilter game, TypeFilter type) {
        if (!_cats.TryGetValue((game, type), out var categories) || categories.IsFaulted)
            _cats[(game, type)] = categories = Task.Run(() => FetchCategories(game, type));
        return categories;
    }

    private static async Task<List<GameBananaCategory>> FetchCategories(GameFilter game, TypeFilter type) {
        // Fetch categories using apiv4
        var allCats = new List<GameBananaCategory>();
        var url = $"https://gamebanana.com/apiv4/{TypeNames[(int)type]}Category/ByGame?_aGameRowIds[]={GameIds[(int)game]}" +
            "&_sRecordSchema=Custom&_csvProperties=_idRow,_sName,_sProfileUrl,_sIconUrl,_idParentCategoryRow&_nPerpage=50&_bReturnMetadata=true";
        int totalPages = 1;
        for (int p = 1; p <= totalPages; p++) {
            using var responseMsg = await _categoryClient.GetAsync(p == 1 ? url : $"{url}&_nPage={p}");
            responseMsg.EnsureSuccessStatusCode();
            var responseString = Regex.Replace(await responseMsg.Content.ReadAsStringAsync(), @"""(\d+)""", @"$1");
            allCats.AddRange(Newtonsoft.Json.JsonConvert.DeserializeObject<List<GameBananaCategory>>(responseString) ?? new());

            // Check for pagination
            if (p == 1 && responseMsg.Headers.TryGetValues("X-GbApi-Metadata_nRecordCount", out var vals) && int.TryParse(vals.FirstOrDefault(), out int count))
                totalPages = (int)Math.Ceiling(count / 50.0);
        }
        return allCats;
    }

    private async void UpdateCategoryBoxes() {
        var gameFilter = GetCurrentGameFilter();
        var typeFilter = GetCurrentTypeFilter();
        SetCategories(new List<GameBananaCategory>());

        try {
            var catList = await GetCategories(gameFilter, typeFilter);
            if (gameFilter == GetCurrentGameFilter() && typeFilter == GetCurrentTypeFilter())
                SetCategories(catList);
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[WARNING] Failed to fetch {TypeNames[(int)typeFilter]} categories for {GameNames[(int)gameFilter]}: {ex.Message}");
        }
    }

    private void SetCategories(List<GameBananaCategory> categories) {
        _shownCats = categories;
        _filterChanging = true;
        CatBox.ItemsSource = categories.Where(c => c.RootID == 0).OrderBy(c => c.ID).Prepend(AllCategory).ToList();
        CatBox.SelectedIndex = 0;
        SubCatBox.ItemsSource = new List<GameBananaCategory> { NoneCategory };
        SubCatBox.SelectedIndex = 0;
        _filterChanging = false;
    }

    private void UpdateSubCategoryBox() {
        var selectedCat = CatBox.SelectedItem as GameBananaCategory;

        if (selectedCat?.ID != null) {
            var subs = _shownCats.Where(c => c.RootID == selectedCat.ID).OrderBy(c => c.ID).ToList();
            if (subs.Any()) {
                var subItems = new List<GameBananaCategory> { AllCategory };
                subItems.AddRange(subs);
                SubCatBox.ItemsSource = subItems;
            }
            else
                SubCatBox.ItemsSource = new List<GameBananaCategory> { NoneCategory };
        }
        else
            SubCatBox.ItemsSource = new List<GameBananaCategory> { NoneCategory };

        SubCatBox.SelectedIndex = 0;
    }

    private GameFilter GetCurrentGameFilter() {
        return (GameFilter)Math.Max(0, GameFilterBox.SelectedIndex);
    }

    private TypeFilter GetCurrentTypeFilter() {
        return (TypeFilter)Math.Max(0, TypeBox.SelectedIndex);
    }

    private FeedFilter GetCurrentFeedFilter() {
        return (FeedFilter)Math.Max(0, FilterBox.SelectedIndex);
    }

    private async Task RefreshFilter() {
        var request = ++_feedRequest;
        LoadingPanel.IsVisible = true;
        ErrorPanel.IsVisible = false;

        var category = CatBox.SelectedItem as GameBananaCategory ?? AllCategory;
        var subcategory = SubCatBox.SelectedItem as GameBananaCategory ?? AllCategory;
        string? search = _searched ? SearchBar.Text : null;

        try {
            await FeedGenerator.GetFeed(_page, GetCurrentGameFilter(), GetCurrentTypeFilter(),
                GetCurrentFeedFilter(), category, subcategory, 25, search);
            if (request != _feedRequest) return;

            if (FeedGenerator.error) {
                ErrorPanel.IsVisible = true;
                BrowserMessage.Text = FeedGenerator.exception?.Message ?? "Unknown error";
                FeedBox.ItemsSource = null;
            }
            else {
                FeedBox.ItemsSource = FeedGenerator.CurrentFeed.Records;
                _filterChanging = true;
                var pages = new List<string>();
                for (int i = 1; i <= FeedGenerator.CurrentFeed.TotalPages; i++)
                    pages.Add(i.ToString());
                if (pages.Count == 0) pages.Add("1");
                PageBox.ItemsSource = pages;
                PageBox.SelectedIndex = Math.Min(_page - 1, pages.Count - 1);
                _filterChanging = false;
            }
        }
        catch (Exception ex) {
            ErrorPanel.IsVisible = true;
            BrowserMessage.Text = ex.Message;
        }

        LoadingPanel.IsVisible = false;
    }

    private void GameFilterSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _page = 1;
        UpdateCategoryBoxes();
        _ = RefreshFilter();
    }

    private void TypeFilterSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _page = 1;
        UpdateCategoryBoxes();
        _ = RefreshFilter();
    }

    private void FilterSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _page = 1;
        _ = RefreshFilter();
    }

    private void MainFilterSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _filterChanging = true;
        UpdateSubCategoryBox();
        _filterChanging = false;
        _page = 1;
        _ = RefreshFilter();
    }

    private void SubFilterSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _page = 1;
        _ = RefreshFilter();
    }

    private void PerPageSelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        _page = 1;
        _ = RefreshFilter();
    }

    private void PageBox_SelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (_filterChanging || !_browserInitialized) return;
        if (PageBox.SelectedIndex >= 0) {
            _page = PageBox.SelectedIndex + 1;
            _ = RefreshFilter();
        }
    }

    private void DecrementPage(object? sender, RoutedEventArgs e) {
        if (_page > 1) {
            _page--;
            _ = RefreshFilter();
        }
    }

    private void IncrementPage(object? sender, RoutedEventArgs e) {
        if (_page < PageBox.ItemCount) {
            _page++;
            _ = RefreshFilter();
        }
    }

    private void SearchButton_Click(object? sender, RoutedEventArgs e) {
        _searched = !string.IsNullOrWhiteSpace(SearchBar.Text);
        _page = 1;
        _ = RefreshFilter();
    }

    private void SearchBar_KeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Enter) {
            _searched = !string.IsNullOrWhiteSpace(SearchBar.Text);
            _page = 1;
            _ = RefreshFilter();
        }
    }

    private async void Download_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button btn && btn.Tag is GameBananaRecord record && _packageDownloader != null) {
            var gameName = GameNames[Math.Max(0, GameFilterBox.SelectedIndex)];
            await _packageDownloader.BrowserDownload(record, gameName);
        }
    }

    private async void MoreInfo_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button btn && btn.Tag is GameBananaRecord record && _dialogService != null) {
            var desc = record.Text ?? record.Description ?? "No description available.";
            var box = new NotificationBox(_dialogService.DialogWindow, $"{record.Title}\n\nby {record.Owner?.Name}\n\n{desc}", true);
            await box.ShowDialog(this);
        }
    }

    private void Homepage_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button btn && btn.Tag is GameBananaRecord record && record.Link != null) {
            Process.Start(new ProcessStartInfo(record.Link.ToString()) { UseShellExecute = true });
        }
    }

    private void TabControl_SelectionChanged(object? sender, SelectionChangedEventArgs e) {
        if (sender is TabControl tc && ReferenceEquals(e.Source, tc) && tc.SelectedIndex == 1) {
            InitializeBrowser();
        }
    }

    private async void BrowserRefresh_Click(object? sender, RoutedEventArgs e) {
        await RefreshFilter();
    }

    #endregion
}
