using System.Globalization;
using AemulusModManager.Avalonia.Converters;
using AemulusModManager.Avalonia.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AemulusModManager.Avalonia.Views;

public partial class ModSettingsWindow : Window {
    public bool IsSaved { get; private set; }

    public ModSettingsWindow() {
        InitializeComponent();
    }

    public ModSettingsWindow(ModSettingsViewModel viewModel) {
        DataContext = viewModel;
        InitializeComponent();
        var brush = GameColorConverter.GetBrush(viewModel.GameTitle);
        Resources["AccentButtonBackground"] = brush;
        Resources["AccentButtonForeground"] = new AccentForegroundConverter().Convert(brush, typeof(IBrush), null, CultureInfo.InvariantCulture);
    }

    private void Reset_Click(object? sender, RoutedEventArgs e) => (DataContext as ModSettingsViewModel)?.Reset();

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Save_Click(object? sender, RoutedEventArgs e) {
        if (DataContext is not ModSettingsViewModel viewModel || !viewModel.Save()) return;
        IsSaved = true;
        Close();
    }
}
