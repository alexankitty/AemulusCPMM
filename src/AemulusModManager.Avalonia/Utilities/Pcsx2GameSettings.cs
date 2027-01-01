using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record IniEntry(string Section, string Key, string Value);

public record Pcsx2Setting(string Section, string Key, string Value, string Default, string Name, bool IsNeeded = false);

public static class Pcsx2GameSettings {
    public static readonly Pcsx2Setting Cheats = new("EmuCore", "EnableCheats", "true", "false", "Enable Cheats");
    public static readonly Pcsx2Setting HostFs = new("EmuCore", "HostFs", "true", "false", "HostFS", true);
    public static readonly Pcsx2Setting AutoAspectRatio = new("EmuCore/GS", "AspectRatio", "Auto 4:3/3:2", "Auto 4:3/3:2", "Aspect Ratio");

    private record Change(string Section, string Key, string Value, string? Previous);

    private class State {
        public string IniPath { get; set; } = "";
        public List<Change> Settings { get; set; } = new();
        public List<IniEntry> Labels { get; set; } = new();
        public List<string> Files { get; set; } = new();
    }

    public static void Apply(Pcsx2Folder folder, Pcsx2Game game, string gameId, List<Pcsx2Setting> settings, PnachFiles pnaches) {
        var statePath = StatePath(gameId);
        var state = ReadState(statePath);
        var iniPath = folder.GameSettingsPath(game);
        foreach (var file in state.Files.Except(pnaches.Files).Where(File.Exists))
            File.Delete(file);
        state.Files = pnaches.Files;

        if (state.IniPath != iniPath) {
            Update(state, null, new List<Pcsx2Setting>(), new List<IniEntry>());
            state.IniPath = iniPath;
        }
        if (!File.Exists(iniPath)) {
            state.Settings.Clear();
            state.Labels.Clear();
        }
        Update(state, folder, settings, pnaches.Labels);

        if (state.Settings.Count + state.Labels.Count + state.Files.Count == 0)
            File.Delete(statePath);
        else
            File.WriteAllText(statePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static void Keep(Pcsx2Folder folder, Pcsx2Game game, string gameId, Pcsx2Setting setting) {
        var state = ReadState(StatePath(gameId));
        var iniPath = folder.GameSettingsPath(game);
        if (state.IniPath != "" && state.IniPath != iniPath) return;
        state.IniPath = iniPath;
        var ini = new IniFile(iniPath);
        if (Set(state, ini, folder, setting) is not { } message) return;
        ini.Save();
        File.WriteAllText(StatePath(gameId), JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        ParallelLogger.Log($"[INFO] PCSX2: {message}");
    }

    private static string StatePath(string gameId) => Path.Combine(AppPaths.ConfigDir, $"Pcsx2-{gameId}.json");

    private static string? Set(State state, IniFile ini, Pcsx2Folder folder, Pcsx2Setting setting) {
        var current = ValueOf(ini, setting.Section, setting.Key);
        if (state.Settings.Any(change => (setting.Section, setting.Key) == (change.Section, change.Key))) {
            if (current != setting.Value && !setting.IsNeeded) ParallelLogger.Log($"[INFO] Kept your PCSX2 {setting.Name}");
            if (current == setting.Value || !setting.IsNeeded) return null;
            state.Settings.RemoveAll(change => (setting.Section, setting.Key) == (change.Section, change.Key));
        }
        var value = current ?? ValueOf(folder.Settings, setting.Section, setting.Key) ?? setting.Default;
        if (value.Equals(setting.Value, StringComparison.OrdinalIgnoreCase)) return null;
        state.Settings.Add(new Change(setting.Section, setting.Key, setting.Value, current));
        ini.Remove(setting.Section, setting.Key);
        ini.Add(setting.Section, setting.Key, setting.Value);
        return $"Set {setting.Name} to {setting.Value} (was {value})";
    }

    private static void Update(State state, Pcsx2Folder? folder, List<Pcsx2Setting> settings, List<IniEntry> labels) {
        if (state.IniPath == "") return;
        var ini = new IniFile(state.IniPath);
        var messages = new List<string>();

        foreach (var change in state.Settings.Where(change => !settings.Any(setting => (setting.Section, setting.Key) == (change.Section, change.Key))).ToList()) {
            state.Settings.Remove(change);
            if (ValueOf(ini, change.Section, change.Key) != change.Value) continue;
            ini.Remove(change.Section, change.Key);
            if (change.Previous != null) ini.Add(change.Section, change.Key, change.Previous);
            messages.Add($"Restored {change.Key} to {change.Previous ?? "default"}");
        }
        foreach (var label in state.Labels.Except(labels).ToList()) {
            state.Labels.Remove(label);
            if (!ini.GetAll(label.Section, label.Key).Contains(label.Value)) continue;
            ini.Remove(label.Section, label.Key, label.Value);
            messages.Add($"Turned off {label.Value}");
        }
        messages.AddRange(settings.Select(setting => Set(state, ini, folder!, setting)).OfType<string>());
        foreach (var label in labels) {
            var isEnabled = ini.GetAll(label.Section, label.Key).Contains(label.Value);
            if (state.Labels.Contains(label)) {
                if (!isEnabled) ParallelLogger.Log($"[INFO] Kept {label.Value} off");
                continue;
            }
            if (isEnabled) continue;
            state.Labels.Add(label);
            ini.Add(label.Section, label.Key, label.Value);
            messages.Add($"Turned on {label.Value}");
        }

        if (messages.Count == 0) return;
        ini.Save();
        foreach (var message in messages)
            ParallelLogger.Log($"[INFO] PCSX2: {message}");
        AskForRestart();
    }

    public static void AskForRestart() {
        if (Process.GetProcesses().Any(process => process.ProcessName.Contains("pcsx2", StringComparison.OrdinalIgnoreCase)))
            ParallelLogger.Log("[INFO] Restart the game in PCSX2 to apply the settings");
    }

    private static string? ValueOf(IniFile ini, string section, string key) => ini.GetAll(section, key).LastOrDefault();

    private static State ReadState(string path) {
        try {
            return File.Exists(path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(path)) ?? new State() : new State();
        }
        catch (JsonException) {
            return new State();
        }
    }
}
