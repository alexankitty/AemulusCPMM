using AemulusModManager.Avalonia.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AemulusModManager.Avalonia.Views;

public partial class NotificationBox : Window {
    public bool YesNo { get; set; }
    public bool Never { get; private set; }

    public NotificationBox() {
        InitializeComponent();
    }

    public NotificationBox(DialogWindowViewModel dialogVm, string message, bool ok = true, bool never = false, string? title = null) {
        InitializeComponent();
        DataContext = dialogVm;
        foreach (var prop in dialogVm.AccentProps) {
            this.Resources[prop] = dialogVm.GetType().GetProperty(prop)?.GetValue(dialogVm);
        }
        Notification.Source = message;
        Title = title ?? Title;
        if (ok) {
            OkButton.IsVisible = true;
        }
        else {
            YesButton.IsVisible = true;
            NoButton.IsVisible = true;
            NeverButton.IsVisible = never;
        }
        if (message.Length > 40)
            Notification.TextAlignment = global::Avalonia.Media.TextAlignment.Left;
    }

    private void Button_Click(object? sender, RoutedEventArgs e) {
        Close();
    }

    private void Never_Button_Click(object? sender, RoutedEventArgs e) {
        Never = true;
        Close();
    }

    private void Yes_Button_Click(object? sender, RoutedEventArgs e) {
        YesNo = true;
        Close();
    }
}
