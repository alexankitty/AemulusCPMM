using System.Collections.Generic;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Octokit;
using AemulusModManager.Avalonia.ViewModels;

namespace AemulusModManager.Avalonia.Views;

public partial class UpdateFileBox : Window {
    public string? ChosenFileUrl { get; set; }
    public string? ChosenFileName { get; set; }
    public string Host { get; set; } = "";
    public string? Page { get; init => PageButton.IsVisible = (field = value) != null; }
    public bool HasOtherSources { init => Question.Text = value ? "Choose a download. More are on its page:" : Question.Text; }

    public UpdateFileBox() {
        InitializeComponent();
    }

    // GameBanana Files
    public UpdateFileBox(DialogWindowViewModel dialogVm, List<GameBananaItemFile> files, string packageName) : this() {
        InitializeComponent();
        DataContext = dialogVm;
        foreach (var prop in dialogVm.AccentProps) {
            this.Resources[prop] = dialogVm.GetType().GetProperty(prop)?.GetValue(dialogVm);
        }
        FileList.ItemsSource = files;
        TitleBox.Text = packageName;
        Host = "gamebanana";
    }

    // GitHub Files
    public UpdateFileBox(DialogWindowViewModel dialogVm, IReadOnlyList<ReleaseAsset> files, string packageName) : this() {
        InitializeComponent();
        DataContext = dialogVm;
        foreach (var prop in dialogVm.AccentProps) {
            this.Resources[prop] = dialogVm.GetType().GetProperty(prop)?.GetValue(dialogVm);
        }
        TitleBox.Text = packageName;
        var convList = new List<GithubFile>();
        foreach (var file in files) {
            convList.Add(new GithubFile {
                FileName = file.Name,
                Downloads = file.DownloadCount,
                Filesize = file.Size,
                Description = file.Label,
                DateAdded = file.UpdatedAt.DateTime,
                DownloadUrl = file.BrowserDownloadUrl
            });
        }
        FileList.ItemsSource = convList;
        Host = "github";
    }

    private void SelectButton_Click(object? sender, RoutedEventArgs e) {
        if (sender is Button button) {
            if (Host == "gamebanana" && button.DataContext is GameBananaItemFile gbFile) {
                ChosenFileUrl = gbFile.DownloadUrl;
                ChosenFileName = gbFile.FileName;
            }
            else if (Host == "github" && button.DataContext is GithubFile ghFile) {
                ChosenFileUrl = ghFile.DownloadUrl;
                ChosenFileName = ghFile.FileName;
            }
        }
        Close();
    }

    private void PageButton_Click(object? sender, RoutedEventArgs e) {
        ChosenFileUrl = Page;
        Process.Start(new ProcessStartInfo(Page!) { UseShellExecute = true });
        Close();
    }

    private void CancelButton_Click(object? sender, RoutedEventArgs e) {
        Close();
    }
}
