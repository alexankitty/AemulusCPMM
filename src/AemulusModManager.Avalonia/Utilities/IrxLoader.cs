using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;
using DiscUtils.Iso9660;

namespace AemulusModManager.Utilities;

public static class IrxLoader {
    private const string DisabledSuffix = ".disabled";
    private static readonly string[] PatchSections = { "Patches", "Cheats" };

    private record IniEntry(string Section, string Key, string Value);

    private class State {
        public List<IniEntry> AddedSettings { get; set; } = new();
        public List<IniEntry> RemovedSettings { get; set; } = new();
        public List<string> DisabledFiles { get; set; } = new();
    }

    private static string StatePath(IrxRelease release) => Path.Combine(AppPaths.ConfigDir, $"IrxLoader-{release.Serial}.json");

    public static string? FindDataDir(string? launcherPath, string? cheatsPath) {
        var candidates = new List<string?>();
        if (!string.IsNullOrEmpty(cheatsPath))
            candidates.Add(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(cheatsPath)));
        var launcherDir = Path.GetDirectoryName(launcherPath);
        if (!string.IsNullOrEmpty(launcherDir) && (File.Exists(Path.Combine(launcherDir, "portable.txt")) || File.Exists(Path.Combine(launcherDir, "portable.ini"))))
            candidates.Add(launcherDir);
        if (OperatingSystem.IsWindows())
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2"));
        else {
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCSX2"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".var", "app", "net.pcsx2.PCSX2", "config", "PCSX2"));
        }
        return candidates.OfType<string>().FirstOrDefault(folder => File.Exists(SettingsPath(folder)));
    }

    public static string? FindHostDir(string? elfPath, string? isoPath, string? modPath) {
        var game = File.Exists(elfPath) ? elfPath : File.Exists(isoPath) ? isoPath : null;
        return game == null ? modPath : Path.GetDirectoryName(game);
    }

    public static bool IsInstalled(IrxRelease release, string dataDir) {
        var settings = new IniFile(GameSettingsPath(release, dataDir));
        return File.Exists(Path.Combine(PatchesDir(dataDir), release.PatchName)) && settings.GetAll("Patches", "Enable").Contains(release.PatchLabel);
    }

    public static bool IsSetUpByHand(string dataDir, string pluginDir) {
        if (!File.Exists(FileManagement.ResolveCase(pluginDir, IrxRelease.CoreName)) || !Directory.Exists(PatchesDir(dataDir))) return false;
        return FileManagement.FindFiles(PatchesDir(dataDir), "*.IrxLoader*.pnach", false).Select(IrxRelease.ReadPatch).Any(patch => new IniFile(GameSettingsPath(patch.Serial, patch.Crc, dataDir)).GetAll("Patches", "Enable").Contains(patch.Label));
    }

    public static bool Install(IrxRelease release, string dataDir) {
        try {
            var state = ReadState(release);
            var settings = new IniFile(GameSettingsPath(release, dataDir));
            Directory.CreateDirectory(PatchesDir(dataDir));
            File.Copy(release.PatchPath, Path.Combine(PatchesDir(dataDir), release.PatchName), true);
            DisableConflicts(release, dataDir, settings, state);

            if (!settings.GetAll("Patches", "Enable").Contains(release.PatchLabel))
                AddSetting(settings, state, new IniEntry("Patches", "Enable", release.PatchLabel));
            EnableOption(settings, state, dataDir, "HostFs", false);
            EnableOption(settings, state, dataDir, "EnablePatches", true);
            settings.Save();
            Directory.CreateDirectory(AppPaths.ConfigDir);
            File.WriteAllText(StatePath(release), JsonSerializer.Serialize(state));
            ParallelLogger.Log($"[INFO] Set up the IRX loader in {dataDir}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't set up the IRX loader in {dataDir} ({ex.Message})");
            return false;
        }
    }

    public static void Uninstall(IrxRelease release, string dataDir) {
        try {
            var state = ReadState(release);
            var settings = new IniFile(GameSettingsPath(release, dataDir));
            File.Delete(Path.Combine(PatchesDir(dataDir), release.PatchName));
            settings.Remove("Patches", "Enable", release.PatchLabel);
            foreach (var entry in state.AddedSettings)
                settings.Remove(entry.Section, entry.Key, entry.Value);
            foreach (var entry in state.RemovedSettings.Where(entry => !settings.GetAll(entry.Section, entry.Key).Contains(entry.Value)))
                settings.Add(entry.Section, entry.Key, entry.Value);
            settings.Save();
            foreach (var file in state.DisabledFiles.Where(file => File.Exists(file + DisabledSuffix) && !File.Exists(file)))
                File.Move(file + DisabledSuffix, file);
            File.Delete(StatePath(release));
            ParallelLogger.Log($"[INFO] Removed the IRX loader from {dataDir}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't remove the IRX loader from {dataDir} ({ex.Message})");
        }
    }

    public static bool ConflictsWith(IrxRelease release, string patchPath) => FindConflictingLabels(release, patchPath).Count > 0;

    public static void CheckGame(IrxRelease release, string? elfPath, string? isoPath) {
        try {
            var crc = File.Exists(elfPath) ? CrcOf(File.ReadAllBytes(elfPath)) : File.Exists(isoPath) ? ReadDiscCrc(release, isoPath) : null;
            if (crc != null && !crc.Equals(release.Crc, StringComparison.OrdinalIgnoreCase))
                ParallelLogger.Log($"[WARNING] IRX plugins need {release.Serial} with the CRC {release.Crc}, but this game is a different version ({crc}). They won't load.");
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[INFO] Couldn't check the game's version ({ex.Message})");
        }
    }

    private static string? ReadDiscCrc(IrxRelease release, string isoPath) {
        if (!Path.GetExtension(isoPath).Equals(".iso", StringComparison.OrdinalIgnoreCase)) return null;
        using var stream = File.OpenRead(isoPath);
        using var disc = new CDReader(stream, true);
        var name = disc.GetFiles(@"\").FirstOrDefault(file => file.Contains(release.DiscElfName, StringComparison.OrdinalIgnoreCase));
        if (name == null) return "unknown";
        using var file = disc.OpenFile(name, FileMode.Open, FileAccess.Read);
        using var elf = new MemoryStream();
        file.CopyTo(elf);
        return CrcOf(elf.ToArray());
    }

    private static string CrcOf(byte[] elf) {
        uint crc = 0;
        for (var offset = 0; offset + 4 <= elf.Length; offset += 4)
            crc ^= BitConverter.ToUInt32(elf, offset);
        return crc.ToString("X8");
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

    private static void EnableOption(IniFile settings, State state, string dataDir, string key, bool isDefault) {
        var gameValue = settings.GetAll("EmuCore", key).LastOrDefault();
        var value = gameValue ?? new IniFile(SettingsPath(dataDir)).GetAll("EmuCore", key).LastOrDefault();
        if (value == null ? isDefault : value.Equals("true", StringComparison.OrdinalIgnoreCase)) return;
        if (gameValue != null) RemoveSetting(settings, state, new IniEntry("EmuCore", key, gameValue));
        AddSetting(settings, state, new IniEntry("EmuCore", key, "true"));
    }

    private static void DisableConflicts(IrxRelease release, string dataDir, IniFile settings, State state) {
        var folders = new[] { PatchesDir(dataDir), SettingsFolder(dataDir, "Cheats", "cheats") }.Distinct().Where(Directory.Exists);
        foreach (var patch in folders.SelectMany(folder => FileManagement.FindFiles(folder, $"*{release.Crc}*.pnach", false))) {
            if (Path.GetFileName(patch) == release.PatchName) continue;
            foreach (var label in FindConflictingLabels(release, patch)) {
                if (label == "") {
                    File.Move(patch, patch + DisabledSuffix, true);
                    if (!state.DisabledFiles.Contains(patch)) state.DisabledFiles.Add(patch);
                    ParallelLogger.Log($"[INFO] Turned off {Path.GetFileName(patch)}, because it uses the same memory as the IRX loader");
                    break;
                }
                foreach (var section in PatchSections.Where(section => settings.GetAll(section, "Enable").Contains(label))) {
                    RemoveSetting(settings, state, new IniEntry(section, "Enable", label));
                    ParallelLogger.Log($"[INFO] Turned off the patch {label}, because it uses the same memory as the IRX loader");
                }
            }
        }
    }

    private static List<string> FindConflictingLabels(IrxRelease release, string patchPath) {
        var loaderAddresses = ReadAddresses(release.PatchPath).Select(patch => patch.Address).ToHashSet();
        return ReadAddresses(patchPath).Where(patch => loaderAddresses.Contains(patch.Address)).Select(patch => patch.Label).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    private static List<(string Label, int Address)> ReadAddresses(string patchPath) {
        var result = new List<(string, int)>();
        var label = "";
        foreach (var line in File.ReadLines(patchPath)) {
            var section = Regex.Match(line, @"^\s*\[(.+)\]");
            if (section.Success) label = section.Groups[1].Value.Trim();
            var patch = Regex.Match(line, @"^\s*patch\s*=\s*\d+\s*,\s*EE\s*,\s*[0-9A-F]?([0-9A-F]{7})\s*,", RegexOptions.IgnoreCase);
            if (patch.Success) result.Add((label, Convert.ToInt32(patch.Groups[1].Value, 16)));
        }
        return result;
    }

    private static string SettingsPath(string dataDir) => Path.Combine(dataDir, "inis", "PCSX2.ini");

    private static string PatchesDir(string dataDir) => SettingsFolder(dataDir, "Patches", "patches");

    private static string GameSettingsPath(IrxRelease release, string dataDir) => GameSettingsPath(release.Serial, release.Crc, dataDir);

    private static string GameSettingsPath(string serial, string crc, string dataDir) => Path.Combine(SettingsFolder(dataDir, "GameSettings", "gamesettings"), $"{serial}_{crc}.ini");

    private static string SettingsFolder(string dataDir, string key, string defaultName) {
        return Path.Combine(dataDir, new IniFile(SettingsPath(dataDir)).GetAll("Folders", key).LastOrDefault() ?? defaultName);
    }
}
