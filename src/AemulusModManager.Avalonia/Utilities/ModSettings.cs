using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public class ModSettings {
    public class FileValues {
        public Dictionary<string, string> Changed { get; set; } = new();
        public Dictionary<string, string> Added { get; set; } = new();
    }

    private class Content {
        public Dictionary<string, FileValues> Files { get; set; } = new();
        public Dictionary<string, string> Options { get; set; } = new();
        public Dictionary<string, List<string>> Picked { get; set; } = new();
    }

    private readonly string _path;
    private readonly Dictionary<string, FileValues> _files;
    private readonly Dictionary<string, List<string>> _picked;

    public Dictionary<string, string> Options { get; }

    private ModSettings(string path, Content content) {
        _path = path;
        _files = new Dictionary<string, FileValues>(content.Files, StringComparer.OrdinalIgnoreCase);
        Options = new Dictionary<string, string>(content.Options, StringComparer.OrdinalIgnoreCase);
        _picked = new Dictionary<string, List<string>>(content.Picked, StringComparer.OrdinalIgnoreCase);
    }

    public static ModSettings Load(string gameId) {
        var path = Path.Combine(AppPaths.ConfigDir, "ModSettings", $"{gameId}.json");
        if (!File.Exists(path)) return new ModSettings(path, new Content());
        try {
            return new ModSettings(path, JsonSerializer.Deserialize<Content>(File.ReadAllText(path)) ?? new Content());
        }
        catch (JsonException ex) {
            File.Move(path, $"{path}.old", true);
            ParallelLogger.Log($"[WARNING] Couldn't read your mod settings ({ex.Message}). Backup: {path}.old");
            return new ModSettings(path, new Content());
        }
    }

    public void Save() {
        var content = new Content { Files = _files.Where(file => file.Value.Changed.Count + file.Value.Added.Count > 0).ToDictionary(), Options = Options, Picked = _picked };
        if (content.Files.Count + content.Options.Count == 0 && !File.Exists(_path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText($"{_path}.new", JsonSerializer.Serialize(content, new JsonSerializerOptions { WriteIndented = true }));
        File.Move($"{_path}.new", _path, true);
    }

    public FileValues ValuesOf(string file) {
        if (!_files.TryGetValue(NameOf(file), out var values)) _files[NameOf(file)] = values = new FileValues();
        return values;
    }

    public string FindOptions(string plugin, string defaults, List<ActiveRule> rules, List<OptionChange> changes, Action<ActiveRule>? applied = null) {
        var options = Options.GetValueOrDefault(plugin, defaults);
        var own = PluginOptions.ChangeOf(defaults, options);
        var picked = own.Added.Concat(own.Removed).Concat(_picked.GetValueOrDefault(plugin) ?? []).ToHashSet();
        foreach (var rule in rules.Where(rule => !rule.Rule.Options.Any(picked.Contains))) {
            var changed = PluginOptions.With(options, rule.Rule);
            if (changed == options) continue;
            changes.Add(PluginOptions.ChangeOf(options, changed));
            options = changed;
            applied?.Invoke(rule);
        }
        return options;
    }

    public void SetOptions(string plugin, string options, List<OptionChange> changes) {
        foreach (var change in changes) {
            var parts = PluginOptions.PartsOf(options);
            if (change.IsIn(parts)) options = string.Join(' ', parts.Where(part => !change.Added.Contains(part)).Concat(change.Removed));
            else _picked[plugin] = (_picked.GetValueOrDefault(plugin) ?? []).Union(change.Added).Union(change.Removed).ToList();
        }
        Options[plugin] = options;
    }

    public void ResetOptions(string plugin) {
        Options.Remove(plugin);
        _picked.Remove(plugin);
    }

    public bool HasPicked(string plugin) => _picked.ContainsKey(plugin);

    public bool HasPicked(string file, string key) => ValuesOf(file).Changed.ContainsKey(key) || ValuesOf(file).Added.ContainsKey(key);

    public TomlFile ApplyTo(string file, TomlFile package) {
        var values = new Dictionary<string, TomlValue>();
        foreach (var (key, raw) in ValuesOf(file).Changed.Concat(ValuesOf(file).Added)) {
            var entry = package.Find(key);
            var value = TomlValue.TryParse(raw);
            if (value != null && (entry == null ? ValuesOf(file).Added.ContainsKey(key) : entry.Value.Kind == value.Kind)) values[key] = value;
        }
        try {
            return package.With(values);
        }
        catch (FormatException) {
            return package.With(values.Where(value => package.Find(value.Key) != null).ToDictionary());
        }
    }

    public List<string> Adopt(string file, TomlFile before, TomlFile now, TomlFile? package) {
        var values = ValuesOf(file);
        var adopted = new List<string>();
        foreach (var entry in now.Entries) {
            var old = before.Find(entry.Key);
            if (old != null && old.Value.Equals(entry.Value)) continue;
            (old == null || values.Added.ContainsKey(entry.Key) || package != null && package.Find(entry.Key) == null ? values.Added : values.Changed)[entry.Key] = entry.Value.Raw;
            adopted.Add($"{entry.Key} = {entry.Value.Raw}");
        }
        foreach (var entry in before.Entries.Where(entry => now.Find(entry.Key) == null)) {
            values.Changed.Remove(entry.Key);
            values.Added.Remove(entry.Key);
            adopted.Add($"{entry.Key} back to its default");
        }
        return adopted;
    }

    private static string NameOf(string file) => file.Replace('\\', '/');
}
