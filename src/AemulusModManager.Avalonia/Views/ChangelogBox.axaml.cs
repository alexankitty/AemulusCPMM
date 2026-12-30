using System.Collections.Generic;
using AemulusModManager.Avalonia.ViewModels;
using AemulusModManager.Utilities;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AemulusModManager.Avalonia.Views;

public enum UpdateAnswer { No, Yes, Skip }

public partial class ChangelogBox : Window {
    public UpdateAnswer Answer { get; private set; }

    public ChangelogBox() {
        InitializeComponent();
    }

    public ChangelogBox(DialogWindowViewModel dialogVm, string packageName, string question, List<UpdateNote> notes) {
        InitializeComponent();
        DataContext = dialogVm;
        foreach (var prop in dialogVm.AccentProps) {
            this.Resources[prop] = dialogVm.GetType().GetProperty(prop)?.GetValue(dialogVm);
        }
        Title = $"{packageName} Changelog";
        Question.Text = question;
        Notes.ItemsSource = notes;
        NotesArea.IsVisible = notes.Count > 0;
    }

    private void Button_Click(object? sender, RoutedEventArgs e) {
        Close();
    }

    private void Skip_Button_Click(object? sender, RoutedEventArgs e) {
        Answer = UpdateAnswer.Skip;
        Close();
    }

    private void Yes_Button_Click(object? sender, RoutedEventArgs e) {
        Answer = UpdateAnswer.Yes;
        Close();
    }
}
