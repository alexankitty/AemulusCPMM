using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class InstalledFiles {
    public record Stamp(long Size, DateTime Modified);

    private class Content {
        public string Folder { get; set; } = "";
        public Dictionary<string, Stamp> Files { get; set; } = new();
    }

    private static string PathOf(string name) => Path.Combine(AppPaths.DataDir, "Installed", $"{name}.json");

    public static Stamp StampOf(string file) => new(new FileInfo(file).Length, File.GetLastWriteTimeUtc(file));

    public static void Record(string name, string folder, IEnumerable<string> files) => Write(name, new Content { Folder = folder, Files = files.Distinct().Where(File.Exists).ToDictionary(file => Path.GetRelativePath(folder, file), StampOf) }, content => content.Files.Count == 0);

    public static void Remove(string name) {
        var content = Read<Content>(name);
        if (content == null) return;
        foreach (var file in content.Files.Where(entry => File.Exists(Path.Combine(content.Folder, entry.Key)) && StampOf(Path.Combine(content.Folder, entry.Key)) == entry.Value).Select(entry => Path.Combine(content.Folder, entry.Key))) {
            File.Delete(file);
            for (var parent = Path.GetDirectoryName(file)!; Path.GetRelativePath(content.Folder, parent) != "." && !Directory.EnumerateFileSystemEntries(parent).Any(); parent = Path.GetDirectoryName(parent)!)
                Directory.Delete(parent);
        }
        File.Delete(PathOf(name));
    }

    public static T? Read<T>(string name) where T : class {
        if (!File.Exists(PathOf(name))) return null;
        try {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(PathOf(name)));
        }
        catch (JsonException ex) {
            ParallelLogger.Log($"[WARNING] Couldn't read {PathOf(name)} ({ex.Message}). Files of mods you turned off can stay.");
            return null;
        }
    }

    public static void Write<T>(string name, T content, Func<T, bool> isEmpty) {
        if (isEmpty(content)) {
            if (File.Exists(PathOf(name))) File.Delete(PathOf(name));
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf(name))!);
        File.WriteAllText(PathOf(name), JsonSerializer.Serialize(content));
    }
}
