using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities.FileMerging;

namespace AemulusModManager.Utilities;

public static class PspCheats {
    private class Content {
        public string File { get; set; } = "";
        public Dictionary<string, List<string>> Added { get; set; } = new();
        public Dictionary<string, List<string>> Replaced { get; set; } = new();
    }

    public static void Install(List<string> packages, string? cheatFile, string game) {
        var name = $"{game} cheats";
        var files = packages.Select(package => FileManagement.ResolveCase(package, "cheats")).Where(Directory.Exists).SelectMany(folder => FileManagement.FindFiles(folder, "*.ini", false)).ToList();
        if (files.Count > 0 && string.IsNullOrEmpty(cheatFile))
            ParallelLogger.Log("[ERROR] Unable to automatically determine cheats path, please set up cheats path in config");
        try {
            var enabled = Remove(name);
            if (files.Count > 0 && !string.IsNullOrEmpty(cheatFile)) Add(name, files, cheatFile, enabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't change the cheats ({ex.Message})");
        }
    }

    private static Dictionary<string, bool> Remove(string name) {
        var enabled = new Dictionary<string, bool>();
        if (InstalledFiles.Read<Content>(name) is not { } last || !File.Exists(last.File)) return enabled;
        var cheats = PPSSPPCheatFile.ParseCheats(last.File);
        foreach (var cheat in cheats.Cheats.Where(cheat => last.Added.GetValueOrDefault(cheat.Name)?.SequenceEqual(cheat.Contents) == true).ToList()) {
            enabled[cheat.Name] = cheat.Enabled;
            if (last.Replaced.TryGetValue(cheat.Name, out var contents)) cheat.Contents = contents;
            else cheats.Cheats.Remove(cheat);
        }
        cheats.Save(last.File);
        InstalledFiles.Write(name, new Content(), _ => true);
        return enabled;
    }

    private static void Add(string name, List<string> files, string cheatFile, Dictionary<string, bool> enabled) {
        var cheats = File.Exists(cheatFile) ? PPSSPPCheatFile.ParseCheats(cheatFile) : new PPSSPPCheatFile(new List<PPSSPPCheat>(), "", "");
        var content = new Content { File = cheatFile };
        foreach (var file in files) {
            ParallelLogger.Log($"[INFO] Applying cheats from {file}");
            var added = PPSSPPCheatFile.ParseCheats(file);
            if (cheats.GameID == "") (cheats.GameID, cheats.GameName) = (added.GameID, added.GameName);
            foreach (var cheat in added.Cheats) {
                if (cheats.Cheats.FirstOrDefault(other => other.Name == cheat.Name) is { } existing) {
                    if (!content.Added.ContainsKey(cheat.Name)) content.Replaced[cheat.Name] = existing.Contents;
                    existing.Contents = cheat.Contents;
                }
                else {
                    cheat.Enabled = enabled.GetValueOrDefault(cheat.Name, cheat.Enabled);
                    cheats.Cheats.Add(cheat);
                }
                content.Added[cheat.Name] = cheat.Contents;
            }
        }
        cheats.Save(cheatFile);
        InstalledFiles.Write(name, content, written => written.Added.Count == 0);
    }
}
