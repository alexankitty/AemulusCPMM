using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AemulusModManager.Utilities;

public class Pcsx2Folder {
    private readonly IniFile _settings;

    public string Root { get; }
    public IniFile Settings => _settings;
    public string Cheats => FolderOf("Cheats", "cheats");
    public string Patches => FolderOf("Patches", "patches");
    public string GameSettings => FolderOf("GameSettings", "gamesettings");

    private Pcsx2Folder(string root) {
        Root = root;
        _settings = new IniFile(SettingsPath(root));
    }

    public static Pcsx2Folder? Open(string? root) => !string.IsNullOrEmpty(root) && File.Exists(SettingsPath(root)) ? new Pcsx2Folder(Path.TrimEndingDirectorySeparator(root)) : null;

    public static Pcsx2Folder? Find(string? launcherPath, string? cheatsPath) {
        var candidates = new List<string?>();
        if (!string.IsNullOrEmpty(cheatsPath))
            candidates.Add(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(cheatsPath)));
        if (!string.IsNullOrEmpty(launcherPath)) {
            var launcherDir = Path.GetDirectoryName(launcherPath)!;
            if (File.Exists(Path.Combine(launcherDir, "portable.txt")) || File.Exists(Path.Combine(launcherDir, "portable.ini")))
                candidates.Add(launcherDir);
            candidates.Add(Path.Combine($"{launcherPath}.config", "PCSX2"));
        }
        if (OperatingSystem.IsWindows())
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2"));
        else {
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCSX2"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".var", "app", "net.pcsx2.PCSX2", "config", "PCSX2"));
        }
        return candidates.Select(Open).FirstOrDefault(folder => folder != null);
    }

    public string TexturesOf(Pcsx2Game game) => Path.Combine(FolderOf("Textures", "textures"), game.Serial, "replacements");

    public string GameSettingsPath(Pcsx2Game game) {
        var path = Path.Combine(GameSettings, $"{game.Serial}_{game.Crc}.ini");
        var oldPath = Path.Combine(GameSettings, $"{game.Crc}.ini");
        return game.IsElf || !File.Exists(path) && File.Exists(oldPath) ? oldPath : path;
    }

    private static string SettingsPath(string root) => Path.Combine(root, "inis", "PCSX2.ini");

    private string FolderOf(string key, string defaultName) => Path.Combine(Root, _settings.GetAll("Folders", key).LastOrDefault() ?? defaultName);
}
