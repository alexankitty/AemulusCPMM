using System;
using System.IO;
using System.Linq;

namespace AemulusModManager.Avalonia.Utilities;

public static class FileManagement {
    public static string ResolveCase(string baseDir, params string[] relativePath) {
        var current = baseDir;
        foreach (var part in relativePath.SelectMany(path => path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries))) {
            var next = Path.Combine(current, part);
            if (!OperatingSystem.IsWindows() && !Path.Exists(next) && Directory.Exists(current)) {
                next = Directory.EnumerateFileSystemEntries(current)
                    .Where(entry => Path.GetFileName(entry).Equals(part, StringComparison.OrdinalIgnoreCase))
                    .Order(StringComparer.Ordinal).FirstOrDefault() ?? next;
            }
            current = next;
        }
        return current;
    }

    public static string[] FindFiles(string directory, string pattern, bool recursive = true) {
        var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, RecurseSubdirectories = recursive, AttributesToSkip = 0, IgnoreInaccessible = false };
        return Directory.GetFiles(directory, pattern, options);
    }

    public static string[] ReadIgnoreList(string mod) {
        var ignoreFile = ResolveCase(mod, "Ignore.aem");
        if (!File.Exists(ignoreFile)) return Array.Empty<string>();
        return File.ReadAllLines(ignoreFile).Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Replace('\\', Path.DirectorySeparatorChar)).ToArray();
    }
}
