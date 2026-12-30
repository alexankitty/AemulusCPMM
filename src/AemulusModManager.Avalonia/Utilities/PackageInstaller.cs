using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Utilities;

public record InstalledPackage(string Path, string ArchiveName, string Id);

public static class PackageInstaller {
    private static readonly XmlSerializer MetadataSerializer = new(typeof(Metadata));

    private static string TempDir => Path.Combine(AppPaths.DataDir, "temp");

    public static bool IsOldCopy(string path) => Regex.IsMatch(path, @" \(old\)( \d+)?$");

    private static string FolderOf(string game, string path) => Path.Combine(AppPaths.PackagesDir, game, path);

    public static List<InstalledPackage> Install(string archive, string game) {
        var installed = new List<InstalledPackage>();
        DeleteTemp();
        try {
            if (!Archives.IsArchive(archive)) {
                ParallelLogger.Log($"[ERROR] {archive} isn't a .zip, .7z, or .rar, couldn't extract...");
                return installed;
            }
            if (!Archives.Extract(archive, Path.Combine(TempDir, Path.GetFileNameWithoutExtension(archive)))) throw new InvalidDataException($"{Path.GetFileName(archive)} couldn't be extracted");

            foreach (var folder in Directory.GetDirectories(TempDir, "*", SearchOption.AllDirectories).Where(IsPackage)) {
                var path = FindFreePath(game, Path.GetFileName(folder), index => $" ({index})");
                try {
                    MoveDirectory(folder, FolderOf(game, path));
                }
                catch {
                    if (Directory.Exists(FolderOf(game, path))) Directory.Delete(FolderOf(game, path), true);
                    throw;
                }
                installed.Add(new InstalledPackage(path, Path.GetFileName(folder), IdOf(FolderOf(game, path))));
            }

            var loadouts = Directory.GetFiles(TempDir, "*.xml", SearchOption.AllDirectories);
            if (loadouts.Length > 0) {
                var configTemp = Path.Combine(AppPaths.ConfigDir, "temp");
                Directory.CreateDirectory(configTemp);
                foreach (var loadout in loadouts)
                    File.Copy(loadout, Path.Combine(configTemp, Path.GetFileName(loadout)), true);
            }
            if (installed.Count == 0 && loadouts.Length == 0)
                ParallelLogger.Log($"[WARNING] No package in {Path.GetFileName(archive)}");
            return installed;
        }
        finally {
            DeleteTemp();
            File.Delete(archive);
        }
    }

    public static bool InstallBundled(string game, string name, string? installedPath) {
        var source = Path.Combine(AppPaths.ExeDir, "BundledPackages", game, name);
        if (!Directory.Exists(source)) return false;
        if (installedPath != null && !PackageVersion.IsNewer(VersionOf(source), VersionOf(FolderOf(game, installedPath)))) return false;
        var target = FolderOf(game, installedPath ?? FindFreePath(game, name, index => $" ({index})"));
        try {
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories)) {
                var copy = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy, true);
            }
            ParallelLogger.Log($"[INFO] {(installedPath == null ? "Added" : "Updated")} {name}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't add {name} ({ex.Message})");
            return false;
        }
    }

    public static string Update(string archive, string game, string oldPath, string oldId, string version, bool wasPicked, bool deleteOld) {
        var installed = Install(archive, game);
        if (installed.Count == 0) return $"{oldPath} couldn't be updated. Check log for details";
        var problem = ReplaceOld(game, oldPath, oldId, installed, wasPicked, deleteOld);
        if (problem == "" && PackageVersion.IsNewer(version, InstalledVersion(game, oldPath))) SetElement(game, oldPath, "version", version);
        if (problem != "") ParallelLogger.Log($"[WARNING] {problem}");
        return problem;
    }

    public static string ReplaceOld(string game, string oldPath, string oldId, List<InstalledPackage> installed, bool wasPicked, bool deleteOld) {
        if (installed.Count == 0) return "";
        bool HasOldId(InstalledPackage package) => package.Id != "" && package.Id == oldId;
        var others = Directory.GetDirectories(FolderOf(game, "")).Where(folder => Path.GetFileName(folder) != oldPath && !IsOldCopy(folder) && installed.All(package => package.Path != Path.GetFileName(folder))).ToLookup(IdOf);
        var update = installed.OrderByDescending(package => HasOldId(package)).ThenByDescending(package => package.ArchiveName == oldPath).First();
        var problem = "";
        if (!HasOldId(update) && (update.Id != "" && others[update.Id].Any() || update.ArchiveName != oldPath && (wasPicked || installed.Count > 1))) {
            update = null;
        }
        else
            problem = Replace(game, oldPath, update, deleteOld);

        var added = installed.Where(package => package != update).Select(package => package.Path).ToList();
        foreach (var package in installed.Where(package => package != update && package.Id != "" && package.Id != oldId && installed.Count(other => other.Id == package.Id) == 1 && others[package.Id].Count() == 1)) {
            var otherPath = Path.GetFileName(others[package.Id].Single());
            if (Replace(game, otherPath, package, deleteOld) is { Length: > 0 } otherProblem) {
                problem = $"{problem}\n{otherProblem}".Trim();
                continue;
            }
            added.Remove(package.Path);
            if (update == null) problem = $"{problem}\n{otherPath} was updated{(InstalledVersion(game, otherPath) is { Length: > 0 } version ? $" to {version}" : "")}".Trim();
        }
        return update == null && added.Count > 0 ? $"{problem}\n{oldPath} wasn't updated. Added {string.Join(", ", added)}".Trim() : problem;
    }

    public static string? KeepOnly(string game, string kept, IReadOnlyCollection<string> copies, bool deleteOthers) {
        var original = Regex.Replace(kept, @" \(\d+\)$", "");
        var path = copies.Contains(original) ? original : kept;
        try {
            foreach (var copy in copies.Where(copy => copy != kept)) {
                if (deleteOthers) Directory.Delete(FolderOf(game, copy), true);
                else Directory.Move(FolderOf(game, copy), FolderOf(game, FindFreePath(game, $"{path} (old)", index => $" {index}")));
            }
            if (path != kept) Directory.Move(FolderOf(game, kept), FolderOf(game, path));
            ParallelLogger.Log($"[INFO] Kept {path} {VersionOf(FolderOf(game, path))}".TrimEnd());
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't keep only {kept} ({ex.Message})");
            return null;
        }
    }

    public static void RemoveCopies(string game, List<InstalledPackage> added) {
        var others = Directory.GetDirectories(FolderOf(game, "")).Where(folder => !IsOldCopy(folder) && added.All(package => package.Path != Path.GetFileName(folder))).Select(IdOf).ToHashSet();
        foreach (var package in added.Where(package => package.Id != "" && others.Contains(package.Id)))
            Directory.Delete(FolderOf(game, package.Path), true);
    }

    public static string InstalledVersion(string game, string? path) => string.IsNullOrEmpty(path) ? "" : VersionOf(FolderOf(game, path));

    public static void SetElement(string game, string path, string name, string value) {
        var file = FileManagement.ResolveCase(FolderOf(game, path), "Package.xml");
        try {
            var document = XDocument.Load(file);
            document.Root!.SetElementValue(name, value);
            document.Save(file);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't change {file} ({ex.Message})");
        }
    }

    private static string Replace(string game, string oldPath, InstalledPackage update, bool deleteOld) {
        var folder = FolderOf(game, oldPath);
        var keptPath = FindFreePath(game, $"{oldPath} (old)", index => $" {index}");
        try {
            Directory.Move(folder, FolderOf(game, keptPath));
            try {
                Directory.Move(FolderOf(game, update.Path), folder);
            }
            catch {
                Directory.Move(FolderOf(game, keptPath), folder);
                throw;
            }
            if (deleteOld) Directory.Delete(FolderOf(game, keptPath), true);
            ParallelLogger.Log($"[INFO] Updated {oldPath}{(deleteOld ? "" : $". Old version: {keptPath}")}");
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't replace {oldPath} with {update.Path} ({ex.Message})");
            return $"{oldPath} couldn't be updated. Check log for details";
        }
    }

    private static bool IsPackage(string folder) => File.Exists(FileManagement.ResolveCase(folder, "Package.xml")) || File.Exists(FileManagement.ResolveCase(folder, "Mod.xml"));

    private static string IdOf(string folder) => ReadMetadata(folder)?.id?.Trim() ?? "";

    private static string VersionOf(string folder) => ReadMetadata(folder)?.version?.Trim() ?? "";

    private static Metadata? ReadMetadata(string folder) {
        var file = FileManagement.ResolveCase(folder, "Package.xml");
        if (!File.Exists(file)) return null;
        try {
            using var stream = File.OpenRead(file);
            return (Metadata?)MetadataSerializer.Deserialize(stream);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private static string FindFreePath(string game, string path, Func<int, string> suffix) {
        var free = path;
        for (var index = 2; Directory.Exists(FolderOf(game, free)); index++)
            free = path + suffix(index);
        return free;
    }

    public static void MoveDirectory(string source, string target) {
        if (Path.GetDirectoryName(source) == target) {
            var renamed = $"{source}.aemulus";
            Directory.Move(source, renamed);
            source = renamed;
        }
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories)) {
            var moved = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
            File.Move(file, moved, true);
        }
        Directory.Delete(source, true);
    }

    private static void DeleteTemp() {
        if (Directory.Exists(TempDir)) Directory.Delete(TempDir, true);
    }
}
