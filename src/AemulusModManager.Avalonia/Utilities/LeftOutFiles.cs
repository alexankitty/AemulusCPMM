using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public sealed class LeftOutFiles : IDisposable {
    private static string StoreDir => Path.Combine(AppPaths.DataDir, "LeftOut");

    public static (bool Exists, string? File) Find(string package, string? file) {
        var parts = (file ?? "").Trim().TrimEnd('/', '\\').Split('/', '\\');
        if (parts.Any(part => part.Trim().Trim('.') == "" || part.Contains(':'))) return (true, null);
        var path = package;
        var isLinked = false;
        foreach (var part in parts) {
            path = FileManagement.ResolveCase(path, part);
            if (!Path.Exists(path)) return (false, null);
            isLinked |= new FileInfo(path).LinkTarget != null;
        }
        return (true, isLinked ? null : Path.GetRelativePath(package, path));
    }

    public static LeftOutFiles Take(IEnumerable<(string Package, string File)> files) {
        PutBack();
        var leftOut = new LeftOutFiles();
        try {
            foreach (var (package, file) in files) {
                var path = Path.Combine(package, file);
                foreach (var source in File.Exists(path) ? [path] : FilesIn(path))
                    Move(source, Path.Combine(StoreDir, Path.GetRelativePath(AppPaths.PackagesDir, source)));
                DeleteEmptyFolders(path);
            }
            return leftOut;
        }
        catch {
            PutBack();
            throw;
        }
    }

    public static void PutBack() {
        if (!Directory.Exists(StoreDir)) return;
        try {
            foreach (var file in FilesIn(StoreDir)) {
                var name = Path.GetRelativePath(StoreDir, file);
                var target = Path.Combine(AppPaths.PackagesDir, name);
                var package = Path.Combine(AppPaths.PackagesDir, string.Join(Path.DirectorySeparatorChar, name.Split(Path.DirectorySeparatorChar).Take(2)));
                if (File.Exists(target) || !Directory.Exists(package)) File.Delete(file);
                else Move(file, target);
            }
            DeleteEmptyFolders(StoreDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't put back every file that the build left out: {ex.Message}. They're in {StoreDir}, and Aemulus tries again at the next build or start.");
        }
    }

    public void Dispose() => PutBack();

    private static string[] FilesIn(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }) : [];

    private static void Move(string source, string target) {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(source, target);
    }

    private static void DeleteEmptyFolders(string folder) {
        if (!Directory.Exists(folder)) return;
        foreach (var child in Directory.GetDirectories(folder).Where(child => new DirectoryInfo(child).LinkTarget == null))
            DeleteEmptyFolders(child);
        if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
}
