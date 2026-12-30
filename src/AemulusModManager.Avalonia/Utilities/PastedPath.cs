using System;
using System.IO;

namespace AemulusModManager.Utilities;

public static class PastedPath {
    public static string Clean(string? text) {
        var path = (text ?? "").Trim();
        if (path.Length > 1 && path[0] == path[^1] && path[0] is '"' or '\'') path = path[1..^1].Trim();
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var uri)) path = uri.LocalPath;
        if (path == "~" || path.StartsWith("~/")) path = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[1..]);
        return Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : path;
    }

    public static string FindProblem(string path, bool isFolder, bool isWritten) {
        if (path == "") return "";
        if (!Path.IsPathFullyQualified(path)) return $"{path} isn't a full path. It has to start with {(OperatingSystem.IsWindows() ? "a drive, like C:\\" : "/")}";
        if (isFolder && File.Exists(path)) return $"{path} is a file, but this needs a folder";
        if (!isFolder && Directory.Exists(path)) return $"{path} is a folder, but this needs a file";
        if (isFolder ? !Directory.Exists(path) : !File.Exists(path)) return $"there's no {(isFolder ? "folder" : "file")} {path}, or Aemulus isn't allowed to see it";
        return isFolder && isWritten && !CanWrite(path) ? $"Aemulus isn't allowed to write to {path}" : "";
    }

    public static bool HoldsHome(string path) => $"{Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))}{Path.DirectorySeparatorChar}".StartsWith($"{Path.TrimEndingDirectorySeparator(path)}{(Path.EndsInDirectorySeparator(Path.TrimEndingDirectorySeparator(path)) ? "" : Path.DirectorySeparatorChar)}", OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) || Path.GetPathRoot(path) == path;

    private static bool CanWrite(string folder) {
        try {
            using var file = new FileStream(Path.Combine(folder, $".aemulus-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return false;
        }
    }
}
