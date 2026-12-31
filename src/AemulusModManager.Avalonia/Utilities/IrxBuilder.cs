using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record IrxSource(string Address, string? DownloadUrl, string Folder);

public static class IrxBuilder {
    private static readonly string[] SourceExtensions = { ".cpp", ".s" };
    private static readonly string[] HeaderExtensions = { ".h", ".hpp", ".inc" };

    private static string SdkVersion => File.ReadAllText(Path.Combine(AppPaths.ExeDir, "Dependencies", "ps2-irx-me", "VERSION")).Trim();

    public static IrxSource? ParseSource(string? text) {
        text = text?.Trim() ?? "";
        var repository = Regex.Match(text, @"^https://github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?(?:/tree/([\w.-]+)(?:/([^?#]+))?)?/?$");
        if (repository.Success)
            return new IrxSource(text, $"https://github.com/{repository.Groups[1].Value}/{repository.Groups[2].Value}/archive/{(repository.Groups[3].Success ? repository.Groups[3].Value : "HEAD")}.zip", Uri.UnescapeDataString(repository.Groups[4].Value));
        if (Regex.IsMatch(text, @"^https://[^\s?#]+\.(zip|7z|rar)$", RegexOptions.IgnoreCase)) return new IrxSource(text, text, "");
        return text == "" || text.Contains("://") || Path.IsPathRooted(text) || text.Split('/', '\\').Contains("..") ? null : new IrxSource(text, null, text == "." ? "" : text);
    }

    public static string PrepareSource(IrxSource source, string package, string? archive, string workDir) {
        var root = Path.Combine(workDir, "source");
        if (archive == null) {
            var used = FileManagement.ResolveCase(package, source.Folder);
            CopyFolder(package, root, file => file.StartsWith(used + Path.DirectorySeparatorChar) || SourceExtensions.Concat(HeaderExtensions).Contains(Path.GetExtension(file).ToLowerInvariant()));
        }
        else {
            if (!Archives.Extract(archive, root)) throw new InvalidDataException("source couldn't be extracted");
            if (Directory.GetFiles(root).Length == 0 && Directory.GetDirectories(root) is [var only]) root = only;
        }
        var folder = FileManagement.ResolveCase(root, source.Folder);
        return Directory.Exists(folder) ? folder : throw new DirectoryNotFoundException($"{source.Address} isn't there");
    }

    public static List<string> FindPlugins(IrxSource source, string sourceDir, string workDir) => FoldersIn(sourceDir).Select(folder => (Folder: folder, Name: PluginNameIn(folder))).Where(entry => entry.Name != "").Select(entry => {
        if (Regex.IsMatch(Path.GetFileName(entry.Folder), @"^[\w-]+$") && (entry.Folder != sourceDir || source.Folder != "" || Path.GetFileName(sourceDir) == entry.Name)) return entry.Folder;
        var folder = Path.Combine(workDir, "plugins", entry.Name);
        CopyFolder(entry.Folder, folder);
        return folder;
    }).ToList();

    public static string? FindOwnSource(string package) {
        var folders = FoldersIn(package).Where(folder => PluginNameIn(folder) != "").ToList();
        return folders.Count == 0 ? null : folders.Count == 1 ? Path.GetRelativePath(package, folders[0]).Replace('\\', '/') : ".";
    }

    public static List<string> SourceFoldersIn(string package) => Directory.Exists(package) ? FoldersIn(package).Where(folder => PluginNameIn(folder) != "").Select(folder => folder == package ? "ee" : Path.GetRelativePath(package, folder)).ToList() : new();

    private static string PluginNameIn(string folder) => SourcesIn(folder).Select(file => Regex.Match(File.ReadAllText(file), @"^\s*IRXME_(?:RAM_)?PLUGIN\(\s*""([\w-]+)""", RegexOptions.Multiline).Groups[1].Value).FirstOrDefault(name => name != "") ?? "";

    private static IEnumerable<string> FoldersIn(string sourceDir) => Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories).Prepend(sourceDir).Where(folder => folder == sourceDir || Path.GetFileName(folder) != "ee");

    public static string FindSource(string plugin, bool isOnlyPlugin, string sourceDir, string workDir) {
        var name = Path.GetFileNameWithoutExtension(plugin);
        if (!Regex.IsMatch(name, @"^[\w-]+$")) throw new InvalidDataException($"invalid name {name}");
        var folder = FoldersIn(sourceDir).Where(folder => Path.GetFileName(folder).Equals(name, StringComparison.OrdinalIgnoreCase) && HasSource(folder)).OrderBy(folder => folder.Length).FirstOrDefault();
        if (folder == null && isOnlyPlugin && HasSource(sourceDir)) {
            folder = Path.Combine(workDir, "plugins", name);
            CopyFolder(sourceDir, folder);
        }
        if (folder != null) return folder;
        throw NoSource(name, sourceDir);
    }

    public static InvalidDataException NoSource(string name, string sourceDir) => new(Directory.EnumerateFiles(sourceDir, "*.c", SearchOption.AllDirectories).Any() ? $"{name} is written in C, PS2-IRX-ME needs C++" : $"no C++ source for {name}");

    public static string Build(string? plugin, string folder, string gameId, string workDir) {
        var name = Path.GetFileName(folder);
        var output = Path.Combine(workDir, "output");
        foreach (var path in new[] { AppPaths.ExeDir, workDir }.Where(path => !FitsWindows(path))) throw new InvalidDataException($"{path} has letters that Windows programs can't read");
        var missing = "";
        void LogError(string line) {
            if (line.StartsWith("irxme: mips")) return;
            if (Regex.Match(line, @"fatal error: (.+): No such file") is { Success: true } match) missing = Path.GetFileName(match.Groups[1].Value);
            ParallelLogger.Log($"[WARNING] {line}");
        }
        void LogWarning(string line) {
            if (line.StartsWith("warning:")) ParallelLogger.Log($"[WARNING] {line}");
        }
        ParallelLogger.Log($"[INFO] Building {name} with PS2-IRX-ME {SdkVersion}...");
        if (ExternalTools.Run(ExternalTools.IrxCompiler, new[] { "plugin", folder, "--game", gameId, "--out", output }, LogWarning, onError: LogError) != 0) throw new InvalidDataException(missing != "" ? $"{missing} isn't in its source" : "source couldn't be compiled. Check log for details");
        return IrxPlugins.Extensions.Where(extension => plugin == null || Path.GetExtension(plugin).Equals(extension, StringComparison.OrdinalIgnoreCase)).Select(extension => Path.Combine(output, name + extension)).FirstOrDefault(File.Exists) ?? throw new InvalidDataException($"source doesn't build {Path.GetFileName(plugin) ?? name}");
    }

    private static bool FitsWindows(string path) => !OperatingSystem.IsWindows() || CodePagesEncodingProvider.Instance.GetEncoding(0) is not { } letters || letters.GetString(letters.GetBytes(path)) == path;

    public static void RemoveOldCompiler() {
        foreach (var folder in new[] { "Ps2dev", "IrxSdk" }.Select(folder => Path.Combine(AppPaths.DataDir, folder)).Where(Directory.Exists)) {
            Directory.Delete(folder, true);
            ParallelLogger.Log($"[INFO] Removed the old compiler {folder}");
        }
    }

    public static bool IsIn(string plugin, string sourceDir) => FoldersIn(sourceDir).Any(folder => Path.GetFileName(folder).Equals(Path.GetFileNameWithoutExtension(plugin), StringComparison.OrdinalIgnoreCase) && HasSource(folder));

    public static void AddTo(string pluginDir, IEnumerable<(string Built, string Source)> plugins) {
        Directory.CreateDirectory(pluginDir);
        foreach (var (built, source) in plugins) {
            File.Copy(built, Path.Combine(pluginDir, Path.GetFileName(built)), true);
            foreach (var settings in Directory.GetFiles(source, "*.toml").Where(settings => !File.Exists(FileManagement.ResolveCase(pluginDir, Path.GetFileName(settings)))))
                File.Copy(settings, Path.Combine(pluginDir, Path.GetFileName(settings)));
        }
    }

    private static bool HasSource(string folder) => SourcesIn(folder).Any();

    private static IEnumerable<string> SourcesIn(string folder) => new[] { folder, Path.Combine(folder, "ee") }.Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(file => SourceExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()));

    private static void CopyFolder(string source, string target, Func<string, bool>? isUsed = null) {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Where(isUsed ?? (_ => true))) {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, true);
        }
    }
}
