using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.ViewModels;

public class ModSettingsViewModel {
    private record FileSetting(string File, SettingItem Item, TomlValue? Default);

    private record PluginOption(string Plugin, SettingItem Item);

    private readonly ModSettings _settings;
    private readonly List<FileSetting> _fileSettings = new();
    private readonly List<PluginOption> _pluginOptions = new();
    private readonly Dictionary<string, string> _defaultOptions = new(StringComparer.OrdinalIgnoreCase);

    public string GameTitle { get; }
    public string Title { get; }
    public ObservableCollection<object> Items { get; } = new();
    public ObservableCollection<object> OtherItems { get; } = new();
    public bool HasOtherItems => OtherItems.Count > 0;

    public ModSettingsViewModel(string package, string packageName, string game, string gameId, ModSettings settings) {
        _settings = settings;
        GameTitle = game;
        Title = $"{packageName} Settings";
        var pluginDir = PluginDirOf(package, gameId);
        var descriptions = SettingsDescription.Read(package);
        var files = FindFiles(pluginDir);
        var plugins = IrxPlugins.FindLines(pluginDir);
        var hasManyParts = files.Count + descriptions.Count(description => description.IsPlugin) > 1;
        foreach (var file in files)
            AddFile(pluginDir, file, descriptions.FirstOrDefault(description => !description.IsPlugin && IsSame(description.Path, file)), hasManyParts);
        foreach (var (plugin, line) in plugins)
            AddPlugin(plugin, IrxPlugins.OptionsOf(line), descriptions.FirstOrDefault(description => description.IsPlugin && IsSame(description.Path, plugin)), hasManyParts);
    }

    public static bool HasSettings(string package, string gameId) {
        var pluginDir = PluginDirOf(package, gameId);
        if (!Directory.Exists(pluginDir)) return false;
        return FindFiles(pluginDir).Count > 0 || File.Exists(FileManagement.ResolveCase(package, SettingsDescription.FileName)) || IrxPlugins.FindLines(pluginDir).Values.Any(line => IrxPlugins.OptionsOf(line) != "");
    }

    public void Reset() {
        foreach (var setting in _fileSettings.Where(setting => setting.Default != null))
            setting.Item.Show(setting.Default!);
        foreach (var setting in _fileSettings.Where(setting => setting.Default == null))
            OtherItems.Remove(setting.Item);
        _fileSettings.RemoveAll(setting => setting.Default == null);
        foreach (var option in _pluginOptions) {
            ShowOption(option.Item, _defaultOptions[option.Plugin]);
            _settings.Options.Remove(option.Plugin);
        }
    }

    public bool Save() {
        foreach (var setting in _fileSettings)
            setting.Item.Error = setting.Item.Value != null ? "" : setting.Item is NumberItem ? "Enter a number" : "This isn't valid. Write it as in the settings file";
        if (_fileSettings.Any(setting => setting.Item.Error != "")) return false;

        foreach (var file in _fileSettings.GroupBy(setting => setting.File)) {
            var values = _settings.ValuesOf(file.Key);
            values.Added = file.Where(setting => setting.Default == null).ToDictionary(setting => setting.Item.Key, setting => setting.Item.Value!.Raw);
            foreach (var setting in file.Where(setting => setting.Default != null)) {
                values.Changed.Remove(setting.Item.Key);
                if (!setting.Item.Value!.Equals(setting.Default)) values.Changed[setting.Item.Key] = setting.Item.Value.Raw;
            }
        }
        foreach (var plugin in _pluginOptions.GroupBy(option => option.Plugin)) {
            var options = plugin.Aggregate(PartsOf(_settings.Options.GetValueOrDefault(plugin.Key, _defaultOptions[plugin.Key])), (options, option) => WithOption(options, option.Item));
            if (options.ToHashSet().SetEquals(PartsOf(_defaultOptions[plugin.Key]))) _settings.Options.Remove(plugin.Key);
            else _settings.Options[plugin.Key] = string.Join(' ', options);
        }
        _settings.Save();
        return true;
    }

    private void AddFile(string pluginDir, string file, DescribedFile? description, bool hasHeading) {
        if (hasHeading) Items.Add(new SettingHeading(description?.Name ?? file));
        TomlFile package;
        try {
            package = TomlFile.Read(Path.Combine(pluginDir, file));
        }
        catch (FormatException ex) {
            Items.Add(new SettingNote($"{file} can't be shown, because it has a mistake in {ex.Message}. It's copied to the game unchanged."));
            return;
        }

        var current = _settings.ApplyTo(file, package);
        var described = description?.Settings ?? new List<DescribedSetting>();
        foreach (var missing in described.Where(setting => package.Find(setting.Key) == null))
            ParallelLogger.Log($"[WARNING] {SettingsDescription.FileName} describes {missing.Key}, but {file} doesn't have it");
        string? group = null;
        foreach (var setting in described.Where(setting => package.Find(setting.Key) != null)) {
            if (setting.Group != null && setting.Group != group) Items.Add(new SettingGroup(setting.Group));
            group = setting.Group;
            AddSetting(Items, file, current.Find(setting.Key)!, setting, package);
        }

        var others = described.Count > 0 ? OtherItems : Items;
        var table = "";
        foreach (var entry in current.Entries.Where(entry => described.All(setting => setting.Key != entry.Key))) {
            if (entry.Table != table) {
                foreach (var note in current.TableNotes[entry.Table]) others.Add(new SettingNote(note));
                others.Add(new SettingGroup(SettingItem.NameOf(entry.Table, "")));
                if (current.TableComments[entry.Table] != "") others.Add(new SettingNote(current.TableComments[entry.Table]));
            }
            table = entry.Table;
            foreach (var note in entry.Notes) others.Add(new SettingNote(note));
            AddSetting(others, file, entry, null, package);
        }
    }

    private void AddSetting(ObservableCollection<object> items, string file, TomlEntry entry, DescribedSetting? description, TomlFile package) {
        var item = SettingItem.Create(entry, description);
        items.Add(item);
        _fileSettings.Add(new FileSetting(file, item, package.Find(entry.Key)?.Value));
    }

    private void AddPlugin(string plugin, string defaults, DescribedFile? description, bool hasHeading) {
        if (description == null && defaults == "") return;
        _defaultOptions[plugin] = defaults;
        if (hasHeading) Items.Add(new SettingHeading(description?.Name ?? plugin));
        var options = _settings.Options.GetValueOrDefault(plugin, defaults);
        if (description == null) {
            AddOption(plugin, new TextItem(TomlKind.Text) { Name = "Options", Help = $"Written after {plugin} in plugins.txt" }, options);
            return;
        }
        string? group = null;
        foreach (var setting in description.Settings) {
            if (setting.Group != null && setting.Group != group) Items.Add(new SettingGroup(setting.Group));
            group = setting.Group;
            var name = setting.Name ?? SettingItem.NameOf(TomlValue.Quote(setting.Key.TrimStart('-')), "").Trim('"');
            SettingItem item = setting.Choices.Count > 0
                ? new ChoiceItem(setting.Choices.Select(choice => new ChoiceOption(TomlValue.Of(choice.Value), choice.Name))) { Name = name, Help = setting.Help ?? "" }
                : new SwitchItem { Name = name, Help = setting.Help ?? "", Key = setting.Key };
            AddOption(plugin, item, options);
        }
    }

    private void AddOption(string plugin, SettingItem item, string options) {
        ShowOption(item, options);
        Items.Add(item);
        _pluginOptions.Add(new PluginOption(plugin, item));
    }

    private static void ShowOption(SettingItem item, string options) {
        var parts = PartsOf(options);
        if (item is SwitchItem option) option.IsOn = PartsOf(item.Key).All(parts.Contains);
        else if (item is ChoiceItem choice) choice.Selected = choice.Choices.Where(other => PartsOf((string)other.Value.Value).All(parts.Contains)).MaxBy(other => PartsOf((string)other.Value.Value).Count);
        else if (item is TextItem text) text.Text = options;
    }

    private static List<string> WithOption(List<string> options, SettingItem item) => item switch {
        SwitchItem option => options.Except(PartsOf(item.Key)).Concat(option.IsOn ? PartsOf(item.Key) : []).ToList(),
        ChoiceItem { Selected: not null } choice => options.Except(choice.Choices.SelectMany(other => PartsOf((string)other.Value.Value))).Concat(PartsOf((string)choice.Selected.Value.Value)).ToList(),
        TextItem text => PartsOf(text.Text),
        _ => options
    };

    private static List<string> PartsOf(string options) => options.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    private static string PluginDirOf(string package, string gameId) => FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);

    private static List<string> FindFiles(string pluginDir) => Directory.Exists(pluginDir) ? FileManagement.FindFiles(pluginDir, "*.toml").Select(file => Path.GetRelativePath(pluginDir, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList() : new List<string>();

    private static bool IsSame(string left, string right) => left.Replace('\\', '/').Equals(right, StringComparison.OrdinalIgnoreCase);
}
