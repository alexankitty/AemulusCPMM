using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class IrxLoader {
    private const string DisabledSuffix = ".disabled";
    private static readonly string[] PatchSections = { "Patches", "Cheats" };

    private class State {
        public List<IniEntry> AddedSettings { get; set; } = new();
        public List<IniEntry> RemovedSettings { get; set; } = new();
        public List<string> DisabledFiles { get; set; } = new();
    }

    private static string StatePath(IrxRelease release) => Path.Combine(AppPaths.ConfigDir, $"IrxLoader-{release.Serial}.json");

    public static string? FindHostDir(string? elfPath, string? isoPath, string? modPath) {
        var game = File.Exists(elfPath) ? elfPath : File.Exists(isoPath) ? isoPath : null;
        return game == null ? modPath : Path.GetDirectoryName(game);
    }

    public static bool IsInstalled(IrxRelease release, Pcsx2Folder pcsx2) {
        var settings = new IniFile(GameSettingsPath(release, pcsx2));
        return File.Exists(Path.Combine(pcsx2.Patches, release.PatchName)) && settings.GetAll("Patches", "Enable").Contains(release.PatchLabel);
    }

    public static bool IsOutdated(IrxRelease release, Pcsx2Folder pcsx2) => !File.ReadAllBytes(Path.Combine(pcsx2.Patches, release.PatchName)).AsSpan().SequenceEqual(File.ReadAllBytes(release.PatchPath));

    public static bool IsSetUpByHand(Pcsx2Folder pcsx2, string pluginDir) {
        if (!File.Exists(FileManagement.ResolveCase(pluginDir, IrxRelease.CoreName)) || !Directory.Exists(pcsx2.Patches)) return false;
        return FileManagement.FindFiles(pcsx2.Patches, "*.IrxLoader*.pnach", false).Select(IrxRelease.ReadPatch).Any(patch => new IniFile(pcsx2.GameSettingsPath(new Pcsx2Game(patch.Serial, patch.Crc))).GetAll("Patches", "Enable").Contains(patch.Label));
    }

    public static bool Install(IrxRelease release, Pcsx2Folder pcsx2) {
        try {
            var state = ReadState(release);
            var settings = new IniFile(GameSettingsPath(release, pcsx2));
            Directory.CreateDirectory(pcsx2.Patches);
            File.Copy(release.PatchPath, Path.Combine(pcsx2.Patches, release.PatchName), true);
            DisableConflicts(release, pcsx2, settings, state);

            if (!settings.GetAll("Patches", "Enable").Contains(release.PatchLabel))
                AddSetting(settings, state, new IniEntry("Patches", "Enable", release.PatchLabel));
            EnableOption(settings, state, pcsx2, "HostFs", false);
            EnableOption(settings, state, pcsx2, "EnablePatches", true);
            settings.Save();
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(StatePath(release), JsonSerializer.Serialize(state));
            ParallelLogger.Log($"[INFO] Set up the IRX loader in {pcsx2.Root}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't set up the IRX loader in {pcsx2.Root} ({ex.Message})");
            return false;
        }
    }

    public static void KeepOn(IrxRelease release, Pcsx2Folder pcsx2) {
        try {
            var state = ReadState(release);
            var settings = new IniFile(GameSettingsPath(release, pcsx2));
            var changed = new[] { (Key: "HostFs", Name: "HostFS", IsDefault: false), (Key: "EnablePatches", Name: "Enable Patches", IsDefault: true) }.Where(option => EnableOption(settings, state, pcsx2, option.Key, option.IsDefault)).ToList();
            if (changed.Count == 0) return;
            settings.Save();
            File.WriteAllText(StatePath(release), JsonSerializer.Serialize(state));
            ParallelLogger.Log($"[INFO] PCSX2: Turned on {string.Join(" and ", changed.Select(option => option.Name))}");
            Pcsx2GameSettings.AskForRestart();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't turn on HostFS in {pcsx2.Root} ({ex.Message})");
        }
    }

    public static void Uninstall(IrxRelease release, Pcsx2Folder pcsx2) {
        try {
            var state = ReadState(release);
            var settings = new IniFile(GameSettingsPath(release, pcsx2));
            File.Delete(Path.Combine(pcsx2.Patches, release.PatchName));
            settings.Remove("Patches", "Enable", release.PatchLabel);
            foreach (var entry in state.AddedSettings)
                settings.Remove(entry.Section, entry.Key, entry.Value);
            foreach (var entry in state.RemovedSettings.Where(entry => !settings.GetAll(entry.Section, entry.Key).Contains(entry.Value)))
                settings.Add(entry.Section, entry.Key, entry.Value);
            settings.Save();
            foreach (var file in state.DisabledFiles.Where(file => File.Exists(file + DisabledSuffix) && !File.Exists(file)))
                File.Move(file + DisabledSuffix, file);
            File.Delete(StatePath(release));
            ParallelLogger.Log($"[INFO] Removed the IRX loader from {pcsx2.Root}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't remove the IRX loader from {pcsx2.Root} ({ex.Message})");
        }
    }

    public static bool ConflictsWith(IrxRelease release, string patchPath) => FindConflictingLabels(release, patchPath).Count > 0;

    public static void CheckGame(IrxRelease release, Pcsx2Game? game) {
        if (game != null && game.Crc != release.Crc.ToUpperInvariant())
            ParallelLogger.Log($"[WARNING] Wrong game version ({game.Crc}). IRX plugins need {release.Serial} ({release.Crc})");
    }

    private static State ReadState(IrxRelease release) {
        try {
            return File.Exists(StatePath(release)) ? JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath(release))) ?? new State() : new State();
        }
        catch (JsonException) {
            return new State();
        }
    }

    private static void AddSetting(IniFile settings, State state, IniEntry entry) {
        settings.Add(entry.Section, entry.Key, entry.Value);
        if (!state.AddedSettings.Contains(entry)) state.AddedSettings.Add(entry);
    }

    private static void RemoveSetting(IniFile settings, State state, IniEntry entry) {
        settings.Remove(entry.Section, entry.Key, entry.Value);
        if (!state.RemovedSettings.Contains(entry)) state.RemovedSettings.Add(entry);
    }

    private static bool EnableOption(IniFile settings, State state, Pcsx2Folder pcsx2, string key, bool isDefault) {
        var gameValue = settings.GetAll("EmuCore", key).LastOrDefault();
        var value = gameValue ?? pcsx2.Settings.GetAll("EmuCore", key).LastOrDefault();
        if (value == null ? isDefault : value.Equals("true", StringComparison.OrdinalIgnoreCase)) return false;
        if (gameValue != null) RemoveSetting(settings, state, new IniEntry("EmuCore", key, gameValue));
        AddSetting(settings, state, new IniEntry("EmuCore", key, "true"));
        return true;
    }

    private static void DisableConflicts(IrxRelease release, Pcsx2Folder pcsx2, IniFile settings, State state) {
        var folders = new[] { pcsx2.Patches, pcsx2.Cheats }.Distinct().Where(Directory.Exists);
        foreach (var patch in folders.SelectMany(folder => FileManagement.FindFiles(folder, $"*{release.Crc}*.pnach", false))) {
            if (Path.GetFileName(patch) == release.PatchName) continue;
            foreach (var label in FindConflictingLabels(release, patch)) {
                if (label == "") {
                    File.Move(patch, patch + DisabledSuffix, true);
                    if (!state.DisabledFiles.Contains(patch)) state.DisabledFiles.Add(patch);
                    ParallelLogger.Log($"[INFO] Turned off {Path.GetFileName(patch)} (conflicts with the IRX loader)");
                    break;
                }
                foreach (var section in PatchSections.Where(section => settings.GetAll(section, "Enable").Contains(label))) {
                    RemoveSetting(settings, state, new IniEntry(section, "Enable", label));
                    ParallelLogger.Log($"[INFO] Turned off {label} (conflicts with the IRX loader)");
                }
            }
        }
    }

    private static List<string> FindConflictingLabels(IrxRelease release, string patchPath) {
        var loaderBytes = ReadPatches(release.PatchPath).SelectMany(patch => (patch.Bytes ?? []).Select((value, offset) => (Address: patch.Address + offset, value))).ToLookup(entry => entry.Address, entry => entry.value);
        return ReadPatches(patchPath).Where(patch => patch.Bytes?.Where((value, offset) => loaderBytes[patch.Address + offset].Any(loaderValue => loaderValue != value)).Any() ?? loaderBytes.Contains(patch.Address)).Select(patch => patch.Label).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    private static List<(string Label, int Address, byte[]? Bytes)> ReadPatches(string patchPath) {
        var result = new List<(string, int, byte[]?)>();
        var label = "";
        foreach (var line in File.ReadLines(patchPath)) {
            var section = Regex.Match(line, @"^\s*\[(.+)\]");
            if (section.Success) label = section.Groups[1].Value.Trim();
            var patch = Regex.Match(line, @"^\s*patch\s*=\s*\d+\s*,\s*EE\s*,\s*([0-9A-F]?)([0-9A-F]{7})\s*,\s*(\w+)\s*,\s*([0-9A-F]{1,16})?", RegexOptions.IgnoreCase);
            if (patch.Success) result.Add((label, Convert.ToInt32(patch.Groups[2].Value, 16), ReadBytes(patch.Groups[1].Value, patch.Groups[3].Value.ToLowerInvariant(), patch.Groups[4].Value)));
        }
        return result;
    }

    private static byte[]? ReadBytes(string code, string type, string value) {
        var size = (type, code) switch {
            ("byte", _) or ("extended", "" or "0") => 1,
            ("short", _) or ("extended", "1") => 2,
            ("word", _) or ("extended", "2") => 4,
            ("double", _) => 8,
            _ => 0
        };
        return size == 0 || value == "" ? null : BitConverter.GetBytes(Convert.ToUInt64(value, 16))[..size];
    }

    private static string GameSettingsPath(IrxRelease release, Pcsx2Folder pcsx2) => pcsx2.GameSettingsPath(new Pcsx2Game(release.Serial, release.Crc));
}
