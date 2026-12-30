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
    }

    private readonly string _path;
    private readonly Dictionary<string, FileValues> _files;

    public Dictionary<string, string> Options { get; }

    private ModSettings(string path, Content content) {
        _path = path;
        _files = new Dictionary<string, FileValues>(content.Files, StringComparer.OrdinalIgnoreCase);
        Options = new Dictionary<string, string>(content.Options, StringComparer.OrdinalIgnoreCase);
    }

    public static ModSettings Load(string gameId) {
        var path = Path.Combine(AppPaths.ConfigDir, "ModSettings", $"{gameId}.json");
        if (!File.Exists(path)) return new ModSettings(path, new Content());
        try {
            return new ModSettings(path, JsonSerializer.Deserialize<Content>(File.ReadAllText(path)) ?? new Content());
        }
        catch (JsonException ex) {
            File.Move(path, $"{path}.old", true);
            ParallelLogger.Log($"[WARNING] Couldn't read your mod settings ({ex.Message}), so the mods use their defaults. The file is kept as {path}.old");
            return new ModSettings(path, new Content());
        }
    }

    public void Save() {
        var content = new Content { Files = _files.Where(file => file.Value.Changed.Count + file.Value.Added.Count > 0).ToDictionary(), Options = Options };
        if (content.Files.Count + content.Options.Count == 0 && !File.Exists(_path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText($"{_path}.new", JsonSerializer.Serialize(content, new JsonSerializerOptions { WriteIndented = true }));
        File.Move($"{_path}.new", _path, true);
    }

    public FileValues ValuesOf(string file) {
        if (!_files.TryGetValue(NameOf(file), out var values)) _files[NameOf(file)] = values = new FileValues();
        return values;
    }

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

    public List<string> Adopt(string file, TomlFile before, TomlFile now) {
        var values = ValuesOf(file);
        var adopted = new List<string>();
        foreach (var entry in now.Entries) {
            var old = before.Find(entry.Key);
            if (old != null && old.Value.Equals(entry.Value)) continue;
            (old == null || values.Added.ContainsKey(entry.Key) ? values.Added : values.Changed)[entry.Key] = entry.Value.Raw;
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
