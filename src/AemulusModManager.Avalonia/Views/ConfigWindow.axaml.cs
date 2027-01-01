using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Media;
using Avalonia.Threading;
using AemulusModManager.Avalonia.ViewModels;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Views;

public partial class ConfigWindow : Window {
    public event Func<System.Threading.Tasks.Task>? UnpackRequested;
    public event Func<bool, System.Threading.Tasks.Task<bool>>? IrxLoaderRequested;
    public event Func<System.Threading.Tasks.Task>? RegisterProtocolRequested;

    public bool WantsImport { get; private set; }

    private bool _isChecked;
    private bool _isAsking;
    private readonly HashSet<string> _declinedFolders = new();

    public ConfigWindow() {
        InitializeComponent();
    }

    public ConfigWindow(ConfigWindowViewModel viewModel) {
        DataContext = viewModel;
        InitializeComponent();

        // Set AccentButtonBackground resource based on GameTitle
        if (viewModel is not null) {
            viewModel.RememberPaths();
            SetAccentButtonBackground(viewModel.GameTitle);
            AddHandler(LostFocusEvent, (_, e) => OnPathEntered(e.Source));
            AddHandler(KeyUpEvent, (_, e) => { if (e.Key == Key.Enter) OnPathEntered(e.Source); });
            viewModel.PropertyChanged += (s, e) => {
                if (e.PropertyName == nameof(viewModel.GameTitle)) {
                    SetAccentButtonBackground(viewModel.GameTitle);
                }
            };
        }
    }

    private void SetAccentButtonBackground(string gameTitle) {
        var brush = AemulusModManager.Avalonia.Converters.GameColorConverter.GetBrush(gameTitle);
        this.Resources["AccentButtonBackground"] = brush;

        // Use AccentDarkenConverter logic for darkening
        var color = ((SolidColorBrush)brush).Color;
        this.Resources["AccentButtonBackgroundPressed"] = new SolidColorBrush(Utilities.Colors.Darken(color, 0.2));
        this.Resources["AccentButtonBackgroundPointerOver"] = new SolidColorBrush(Utilities.Colors.Darken(color, 0.3));
        this.Resources["AccentButtonBackgroundDisabled"] = new SolidColorBrush(Utilities.Colors.Darken(color, 0.7));
        // Set foreground to either black or white based on brightness
        double brightness = (color.R * 0.299 + color.G * 0.587 + color.B * 0.114) / 255;
        var foreground = brightness > 0.6 ? Brushes.Black : Brushes.White;
        this.Resources["AccentButtonForeground"] = foreground;
        this.Resources["AccentButtonForegroundPressed"] = foreground;
        this.Resources["AccentButtonForegroundPointerOver"] = foreground;
        this.Resources["AccentButtonForegroundDisabled"] = foreground;
    }

    private void OnPathEntered(object? source) {
        if (source is TextBox) Dispatcher.UIThread.Post(async () => {
            if (IsVisible && FocusManager?.GetFocusedElement() is not Button { Content: "Browse" }) await OfferMissingFolders();
        });
    }

    private async System.Threading.Tasks.Task OfferMissingFolders() {
        if (_isAsking || DataContext is not ConfigWindowViewModel vm) return;
        var folders = vm.FindMissingFolders().Where(folder => !_declinedFolders.Contains(folder)).ToList();
        if (folders.Count == 0) return;
        _isAsking = true;
        try {
            if (!await Ask(vm, $"Create {(folders.Count == 1 ? "this folder" : "these folders")}?\n- {string.Join("\n- ", folders)}", false, "Folder Missing")) {
                _declinedFolders.UnionWith(folders);
                return;
            }
            foreach (var folder in folders) {
                try {
                    Directory.CreateDirectory(folder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    _declinedFolders.Add(folder);
                    await Ask(vm, $"Couldn't create {folder}: {ex.Message}", true, "Folder Missing");
                }
            }
        }
        finally {
            _isAsking = false;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e) {
        base.OnClosing(e);
        if (_isChecked || DataContext is not ConfigWindowViewModel vm) return;
        var problems = vm.CheckPaths();
        if (problems.Count == 0) return;
        e.Cancel = true;
        await OfferMissingFolders();
        problems = vm.CheckPaths();
        if (problems.Count == 0) {
            Close();
            return;
        }
        if (await AskAboutPaths(vm, problems, "\n\nChange it? No keeps the old path.", false)) return;
        vm.RestorePaths(problems.Keys);
        _isChecked = true;
        Close();
    }

    private System.Threading.Tasks.Task<bool> AskAboutPaths(ConfigWindowViewModel vm, Dictionary<string, string> problems, string question, bool isOkOnly) => Ask(vm, $"{string.Join("\n", problems.Values)}{question}", isOkOnly, "Invalid Path");

    private async System.Threading.Tasks.Task<bool> Ask(ConfigWindowViewModel vm, string message, bool isOkOnly, string title) {
        var box = new NotificationBox(new DialogWindowViewModel(vm.GameTitle), message, isOkOnly, title: title);
        await box.ShowDialog(this);
        return box.YesNo;
    }

    private async System.Threading.Tasks.Task<bool> HasUsablePaths() {
        await OfferMissingFolders();
        if (DataContext is not ConfigWindowViewModel vm || vm.CheckPaths() is not { Count: > 0 } problems) return true;
        await AskAboutPaths(vm, problems, "", true);
        return false;
    }

    private async void BrowseOutputClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFolder("Select Output Folder", vm => vm.OutputFolder);
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.OutputFolder = result;
    }

    private async void BrowseConsoleClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFolder("Select PS2 Folder", vm => vm.ConsoleFolder);
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.ConsoleFolder = result;
    }

    private async void BrowsePs3Click(object? sender, RoutedEventArgs e) {
        if (GetTopLevel(this) is not { StorageProvider: { } storage } || DataContext is not ConfigWindowViewModel vm) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = "Select Output ISO",
            SuggestedStartLocation = System.IO.Path.GetDirectoryName(vm.Ps3Path) is { Length: > 0 } folder ? await storage.TryGetFolderFromPathAsync(folder) : null,
            SuggestedFileName = System.IO.Path.GetFileName(vm.Ps3Path) is { Length: > 0 } name ? name : "Persona 3 FES PS3.iso",
            DefaultExtension = "iso"
        });
        if (file != null) vm.Ps3Path = file.Path.LocalPath;
    }

    private async void BrowseExeClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFile("Select File");
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.ExePath = result;
    }

    private async void BrowseElfClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFile("Select ELF File");
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.ElfPath = result;
    }

    private async void BrowseLauncherClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFile("Select Launcher/Emulator");
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.LauncherPath = result;
    }

    private async void BrowseCheatsClick(object? sender, RoutedEventArgs e) {
        if (DataContext is not ConfigWindowViewModel vm) return;
        var result = vm.ShowPcsx2 ? await BrowseFolder("Select Cheats Folder", _ => FirstOf(vm.CheatsPath, vm.DefaultCheats)) : await BrowseFile("Select Cheats File");
        if (result != null)
            vm.CheatsPath = result;
    }

    private async void BrowsePatchesClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFolder("Select Patches Folder", vm => FirstOf(vm.PatchesPath, vm.DefaultPatches));
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.PatchesPath = result;
    }

    private async void BrowsePcsx2Click(object? sender, RoutedEventArgs e) {
        var result = await BrowseFolder("Select PCSX2 Config Folder", vm => vm.Pcsx2Path);
        if (result == null || DataContext is not ConfigWindowViewModel vm) return;
        var pcsx2 = Pcsx2Folder.Open(result) ?? Pcsx2Folder.Open(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(result)));
        if (pcsx2 != null)
            vm.Pcsx2Path = pcsx2.Root;
        else
            await new NotificationBox(new DialogWindowViewModel(vm.GameTitle), "No inis/PCSX2.ini in this folder.", title: "Invalid Path").ShowDialog(this);
    }

    private async void BrowseTexturesClick(object? sender, RoutedEventArgs e) {
        var result = await BrowseFolder("Select Textures Folder", vm => FirstOf(vm.TexturesPath, vm.DefaultTextures));
        if (result != null && DataContext is ConfigWindowViewModel vm)
            vm.TexturesPath = result;
    }

    private async void UnpackClick(object? sender, RoutedEventArgs e) {
        if (UnpackRequested != null && await HasUsablePaths())
            await UnpackRequested.Invoke();
    }

    private async void RegisterProtocolClick(object? sender, RoutedEventArgs e) {
        if (RegisterProtocolRequested != null)
            await RegisterProtocolRequested.Invoke();
    }

    private async void ImportClick(object? sender, RoutedEventArgs e) {
        if (!await HasUsablePaths()) return;
        WantsImport = true;
        Close();
    }

    private async void InstallIrxLoaderClick(object? sender, RoutedEventArgs e) => await SetIrxLoader(true);

    private async void RemoveIrxLoaderClick(object? sender, RoutedEventArgs e) => await SetIrxLoader(false);

    private async System.Threading.Tasks.Task SetIrxLoader(bool install) {
        if (IrxLoaderRequested != null && DataContext is ConfigWindowViewModel vm && await HasUsablePaths())
            vm.HasIrxLoader = await IrxLoaderRequested.Invoke(install);
    }

    private static string FirstOf(string path, string other) => string.IsNullOrWhiteSpace(path) ? other : path;

    private async System.Threading.Tasks.Task<string?> BrowseFolder(string title, Func<ConfigWindowViewModel, string> pathOf) {
        var topLevel = GetTopLevel(this);
        if (topLevel?.StorageProvider == null || DataContext is not ConfigWindowViewModel vm) return null;
        var start = PastedPath.Clean(pathOf(vm));
        while (start != "" && !Directory.Exists(start)) start = Path.GetDirectoryName(start) ?? "";
        if (!Path.IsPathFullyQualified(start)) start = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions {
            Title = title,
            SuggestedStartLocation = await topLevel.StorageProvider.TryGetFolderFromPathAsync(start),
            AllowMultiple = false
        });
        return folders.Count > 0 ? Path.TrimEndingDirectorySeparator(folders[0].Path.LocalPath) : null;
    }

    private async System.Threading.Tasks.Task<string?> BrowseFile(string title) {
        var topLevel = GetTopLevel(this);
        if (topLevel?.StorageProvider == null) return null;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = title,
            AllowMultiple = false
        });
        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }
}
