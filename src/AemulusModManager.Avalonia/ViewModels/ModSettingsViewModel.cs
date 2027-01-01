using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.ViewModels;

public class ModSettingsViewModel {
    private record FileSetting(string File, SettingItem Item, TomlValue? Default, bool IsNew, bool HasRule);

    private record PluginOption(string Plugin, SettingItem Item, string RuleKey);

    private readonly ModSettings _settings;
    private readonly List<FileSetting> _fileSettings = new();
    private readonly List<PluginOption> _pluginOptions = new();
    private readonly Dictionary<string, string> _defaultOptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<ActiveRule>> _optionRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DescribedFile> _descriptions;
    private readonly IReadOnlyCollection<DisplayedMetadata> _used;

    public string GameTitle { get; }
    public string Title { get; }
    public ObservableCollection<object> Items { get; } = new();
    public ObservableCollection<object> OtherItems { get; } = new();
    public bool HasOtherItems => OtherItems.Count > 0;

    public ModSettingsViewModel(string package, string packageName, string game, string gameId, ModSettings settings, IReadOnlyCollection<DisplayedMetadata> used) {
        _settings = settings;
        _used = used;
        GameTitle = game;
        Title = $"{packageName} Settings";
        var pluginDir = PluginDirOf(package, gameId);
        _descriptions = SettingsDescription.Read(package);
        var files = FindFiles(pluginDir);
        var plugins = IrxPlugins.FindLines(pluginDir);
        var hasManyParts = files.Count + _descriptions.Count(description => description.IsPlugin && description.Settings.Count > 0) > 1;
        foreach (var file in files)
            AddFile(pluginDir, file, _descriptions.FirstOrDefault(description => !description.IsPlugin && IsSame(description.Path, file)), hasManyParts);
        foreach (var (plugin, line) in plugins)
            AddPlugin(plugin, IrxPlugins.OptionsOf(line), _descriptions.FirstOrDefault(description => description.IsPlugin && IsSame(description.Path, plugin)), hasManyParts);
    }

    public static bool HasSettings(string package, string gameId) {
        var pluginDir = PluginDirOf(package, gameId);
        if (!Directory.Exists(pluginDir)) return false;
        return FindFiles(pluginDir).Count > 0 || SettingsDescription.Read(package).Any(description => description.Settings.Count > 0) || IrxPlugins.FindLines(pluginDir).Values.Any(line => IrxPlugins.OptionsOf(line) != "");
    }

    public void Reset() {
        foreach (var setting in _fileSettings.Where(setting => setting.Default != null)) {
            setting.Item.Show(setting.Default!);
            setting.Item.IsPicked = false;
        }
        foreach (var setting in _fileSettings.Where(setting => setting.Default == null && !OtherItems.Remove(setting.Item)))
            Items.Remove(setting.Item);
        _fileSettings.RemoveAll(setting => setting.Default == null);
        foreach (var plugin in _pluginOptions.GroupBy(option => option.Plugin)) {
            _settings.ResetOptions(plugin.Key);
            var options = FindOptions(plugin.Key, out var changes);
            foreach (var option in plugin)
                ShowOption(option.Item, options);
            ShowSources(plugin.Key, changes);
        }
    }

    public bool Save() {
        foreach (var setting in _fileSettings)
            setting.Item.Error = setting.Item.Value != null ? "" : setting.Item is NumberItem ? "Enter a number" : "Invalid value";
        if (_fileSettings.Any(setting => setting.Item.Error != "")) return false;

        foreach (var file in _fileSettings.GroupBy(setting => setting.File)) {
            var values = _settings.ValuesOf(file.Key);
            values.Added = new Dictionary<string, string>();
            foreach (var setting in file) {
                values.Changed.Remove(setting.Item.Key);
                if (setting.Default == null || !setting.Item.Value!.Equals(setting.Default) || setting.HasRule && setting.Item.IsPicked) (setting.IsNew ? values.Added : values.Changed)[setting.Item.Key] = setting.Item.Value!.Raw;
            }
        }
        foreach (var plugin in _pluginOptions.GroupBy(option => option.Plugin)) {
            var before = FindOptions(plugin.Key, out var changes);
            var options = string.Join(' ', plugin.Aggregate(PluginOptions.PartsOf(before), (options, option) => WithOption(options, option.Item)));
            if (options != string.Join(' ', PluginOptions.PartsOf(before))) _settings.SetOptions(plugin.Key, options, changes);
            if (_settings.Options.TryGetValue(plugin.Key, out var saved) && PluginOptions.AreSame(saved, _defaultOptions[plugin.Key]) && !_settings.HasPicked(plugin.Key)) _settings.ResetOptions(plugin.Key);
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
            Items.Add(new SettingNote($"{file} can't be read: {ex.Message}"));
            return;
        }

        var rules = SettingRules.Find(_descriptions, file, false, _used);
        var defaults = SettingRules.Apply(file, package, rules);
        var current = _settings.ApplyTo(file, defaults);
        var described = description?.Settings ?? new List<DescribedSetting>();
        foreach (var missing in described.Where(setting => package.Find(setting.Key) == null && SettingRules.RulesOf(_descriptions, file, false).All(rule => rule.Key != setting.Key)))
            ParallelLogger.Log($"[WARNING] {file} has no {missing.Key} from {SettingsDescription.FileName}");
        string? group = null;
        foreach (var setting in described.Where(setting => current.Find(setting.Key) != null)) {
            if (setting.Group != null && setting.Group != group) Items.Add(new SettingGroup(setting.Group));
            group = setting.Group;
            AddSetting(Items, file, current.Find(setting.Key)!, setting, package, defaults, rules);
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
            AddSetting(others, file, entry, null, package, defaults, rules);
        }
    }

    private void AddSetting(ObservableCollection<object> items, string file, TomlEntry entry, DescribedSetting? description, TomlFile package, TomlFile defaults, List<ActiveRule> rules) {
        var item = SettingItem.Create(entry, description);
        items.Add(item);
        item.IsPicked = _settings.HasPicked(file, entry.Key);
        var usual = defaults.Find(entry.Key)?.Value;
        if (usual != null && !usual.Equals(package.Find(entry.Key)?.Value)) item.SetBy(rules.First(rule => rule.Rule.Key == entry.Key).Package, usual);
        _fileSettings.Add(new FileSetting(file, item, usual, package.Find(entry.Key) == null, SettingRules.RulesOf(_descriptions, file, false).Any(rule => rule.Key == entry.Key)));
    }

    private void AddPlugin(string plugin, string defaults, DescribedFile? description, bool hasHeading) {
        if ((description?.Settings.Count ?? 0) == 0 && defaults == "") return;
        _defaultOptions[plugin] = defaults;
        if (hasHeading) Items.Add(new SettingHeading(description?.Name ?? plugin));
        _optionRules[plugin] = SettingRules.Find(_descriptions, plugin, true, _used);
        var options = FindOptions(plugin, out var changes);
        if (description == null || description.Settings.Count == 0) {
            AddOption(plugin, new TextItem(TomlKind.Text) { Name = "Options", Help = $"Options for {plugin} in plugins.txt" }, options);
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
            AddOption(plugin, item, options, KeyOf(setting));
        }
        ShowSources(plugin, changes);
    }

    private string FindOptions(string plugin, out List<OptionChange> changes) => _settings.FindOptions(plugin, _defaultOptions[plugin], _optionRules[plugin], changes = new List<OptionChange>());

    private static string KeyOf(DescribedSetting setting) => string.Join(' ', setting.Choices.Count > 0 ? setting.Choices.SelectMany(choice => PluginOptions.PartsOf(choice.Value)).Distinct() : PluginOptions.PartsOf(setting.Key));

    private void ShowSources(string plugin, List<OptionChange> changes) {
        foreach (var option in _pluginOptions.Where(option => option.Plugin == plugin))
            if (_optionRules[plugin].FirstOrDefault(rule => rule.Rule.Key == option.RuleKey) is { } active && changes.Any(change => change.Added.Concat(change.Removed).Any(active.Rule.Options.Contains))) option.Item.SetBy(active.Package, option.Item.Value!);
    }

    private void AddOption(string plugin, SettingItem item, string options, string ruleKey = "") {
        ShowOption(item, options);
        Items.Add(item);
        _pluginOptions.Add(new PluginOption(plugin, item, ruleKey));
    }

    private static void ShowOption(SettingItem item, string options) {
        var parts = PluginOptions.PartsOf(options);
        if (item is SwitchItem option) option.IsOn = PluginOptions.PartsOf(item.Key).All(parts.Contains);
        else if (item is ChoiceItem choice) choice.Selected = choice.Choices.Where(other => PluginOptions.PartsOf((string)other.Value.Value).All(parts.Contains)).MaxBy(other => PluginOptions.PartsOf((string)other.Value.Value).Count);
        else if (item is TextItem text) text.Text = options;
    }

    private static IEnumerable<string> Without(List<string> options, IEnumerable<string> removed) => options.Where(option => !removed.Contains(option));

    private static List<string> WithOption(List<string> options, SettingItem item) => item switch {
        SwitchItem option => Without(options, PluginOptions.PartsOf(item.Key)).Concat(option.IsOn ? PluginOptions.PartsOf(item.Key) : []).ToList(),
        ChoiceItem { Selected: not null } choice => Without(options, choice.Choices.SelectMany(other => PluginOptions.PartsOf((string)other.Value.Value))).Concat(PluginOptions.PartsOf((string)choice.Selected.Value.Value)).ToList(),
        TextItem text => PluginOptions.PartsOf(text.Text),
        _ => options
    };

    private static string PluginDirOf(string package, string gameId) => FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);

    private static List<string> FindFiles(string pluginDir) => Directory.Exists(pluginDir) ? FileManagement.FindFiles(pluginDir, "*.toml").Select(file => Path.GetRelativePath(pluginDir, file).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList() : new List<string>();

    private static bool IsSame(string left, string right) => left.Replace('\\', '/').Equals(right, StringComparison.OrdinalIgnoreCase);
}
