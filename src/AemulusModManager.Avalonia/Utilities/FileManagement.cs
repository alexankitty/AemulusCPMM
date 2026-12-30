using System;
using System.IO;
using System.Linq;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Utilities;

public static class FileManagement {
    public static bool MoveFolder(string source, string target) {
        try {
            Directory.Move(source, target);
            return true;
        }
        catch (IOException) when (!Directory.Exists(target)) {
            return CopyFolder(source, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't move {source} ({ex.Message})");
            return false;
        }
    }

    private static bool CopyFolder(string source, string target) {
        try {
            var files = new DirectoryInfo(source).GetFiles("*", SearchOption.AllDirectories);
            var progress = new ProgressLog($"Copying {Path.GetFileName(source)}") { Total = files.Sum(file => file.Length) };
            foreach (var file in files) {
                var copy = Path.Combine(target, Path.GetRelativePath(source, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                file.CopyTo(copy);
                progress.Add(file.Length);
            }
            ParallelLogger.Log($"[INFO] Copied {source}. The original is still there");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't copy {source} ({ex.Message})");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            return false;
        }
    }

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

    public static bool IsVersionControl(string relativePath) => relativePath.Split('/', '\\').Any(part => part.StartsWith(".git", StringComparison.OrdinalIgnoreCase) || part.ToLowerInvariant() is ".svn" or ".hg");

    public static string[] ReadIgnoreList(string mod) {
        var ignoreFile = ResolveCase(mod, "Ignore.aem");
        if (!File.Exists(ignoreFile)) return Array.Empty<string>();
        return File.ReadAllLines(ignoreFile).Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Replace('\\', Path.DirectorySeparatorChar)).ToArray();
    }
}
