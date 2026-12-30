using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record IrxSource(string Address, string? DownloadUrl, string Folder);

public static class IrxBuilder {
    public const string ToolchainUrl = "https://github.com/ps2dev/ps2dev/releases/download/latest/ps2dev-ubuntu-latest.tar.gz";
    private const string ToolName = "irxme";
    private static readonly string[] SkippedSdkFolders = { "build", "dist", "release" };
    private static readonly string[] SourceExtensions = { ".cpp", ".s" };

    private static string ToolchainDir => Path.Combine(AppPaths.DataDir, "Ps2dev");

    private static string SdkDir => Path.Combine(AppPaths.DataDir, "IrxSdk");

    public static bool HasSdk => IsSdk(SdkDir);

    public static string? FindToolchain() => new[] { Environment.GetEnvironmentVariable("PS2DEV"), ToolchainDir }.FirstOrDefault(folder => !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, "iop", "bin", "mipsel-none-elf-g++")));

    public static bool IsSdk(string folder) => File.Exists(Path.Combine(folder, "include", "irxme.hpp")) && File.Exists(Path.Combine(folder, "tools", "main.cpp"));

    public static void InstallToolchain(string archive) {
        var newFolder = $"{ToolchainDir}.new";
        if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
        Directory.CreateDirectory(newFolder);
        try {
            using (var file = File.OpenRead(archive))
            using (var content = new GZipStream(file, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(content, newFolder, true);
            var root = new[] { newFolder }.Concat(Directory.GetDirectories(newFolder)).FirstOrDefault(folder => Directory.Exists(Path.Combine(folder, "ps2sdk"))) ?? throw new InvalidDataException("no ps2sdk folder in the download");
            if (Directory.Exists(ToolchainDir)) Directory.Delete(ToolchainDir, true);
            Directory.Move(root, ToolchainDir);
        }
        finally {
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
        }
    }

    public static string SdkVersion => VersionOf(SdkDir);

    public static string VersionOf(string sdk) => File.Exists(Path.Combine(sdk, "VERSION")) ? File.ReadAllText(Path.Combine(sdk, "VERSION")).Trim() : "";

    public static void InstallSdk(string folder) {
        if (Path.GetFullPath(folder) == SdkDir) return;
        var tool = Path.Combine(SdkDir, ToolName);
        var keptTool = $"{SdkDir}.tool";
        if (File.Exists(tool) && VersionOf(folder) == SdkVersion) File.Move(tool, keptTool, true);
        if (Directory.Exists(SdkDir)) Directory.Delete(SdkDir, true);
        foreach (var entry in Directory.GetDirectories(folder).Where(entry => !Path.GetFileName(entry).StartsWith('.') && !SkippedSdkFolders.Contains(Path.GetFileName(entry))))
            CopyFolder(entry, Path.Combine(SdkDir, Path.GetFileName(entry)));
        foreach (var file in Directory.GetFiles(folder))
            File.Copy(file, Path.Combine(SdkDir, Path.GetFileName(file)), true);
        if (File.Exists(keptTool) && !File.Exists(tool)) File.Move(keptTool, tool);
        File.Delete(keptTool);
    }

    public static IrxSource? ParseSource(string? text) {
        text = text?.Trim() ?? "";
        var repository = Regex.Match(text, @"^https://github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?(?:/tree/([\w.-]+)(?:/([^?#]+))?)?/?$");
        if (repository.Success)
            return new IrxSource(text, $"https://github.com/{repository.Groups[1].Value}/{repository.Groups[2].Value}/archive/{(repository.Groups[3].Success ? repository.Groups[3].Value : "HEAD")}.zip", Uri.UnescapeDataString(repository.Groups[4].Value));
        if (Regex.IsMatch(text, @"^https://[^\s?#]+\.(zip|7z|rar)$", RegexOptions.IgnoreCase)) return new IrxSource(text, text, "");
        return text == "" || text.Contains("://") || Path.IsPathRooted(text) || text.Split('/', '\\').Contains("..") ? null : new IrxSource(text, null, text == "." ? "" : text);
    }

    public static string PrepareSource(IrxSource source, string package, string? archive, string workDir) {
        var folder = package;
        if (archive != null) {
            folder = Path.Combine(workDir, "download");
            if (!Archives.Extract(archive, folder)) throw new InvalidDataException("source couldn't be extracted");
            if (Directory.GetFiles(folder).Length == 0 && Directory.GetDirectories(folder) is [var root]) folder = root;
        }
        folder = FileManagement.ResolveCase(folder, source.Folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"{source.Address} isn't there");
        var copy = Path.Combine(workDir, "source", Path.GetFileName(source.Folder.TrimEnd('/', '\\')) is { Length: > 0 } name ? name : "source");
        CopyFolder(folder, copy);
        return copy;
    }

    public static List<string> FindPlugins(string sourceDir, string workDir) => FoldersIn(sourceDir).Select(folder => (Folder: folder, Name: PluginNameIn(folder))).Where(entry => entry.Name != "").Select(entry => {
        if (Regex.IsMatch(Path.GetFileName(entry.Folder), @"^[\w-]+$") && (entry.Folder != sourceDir || Path.GetFileName(sourceDir) == entry.Name)) return entry.Folder;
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
        throw new InvalidDataException(Directory.EnumerateFiles(sourceDir, "*.c", SearchOption.AllDirectories).Any() ? $"{name} is written in C, PS2-IRX-ME needs C++" : $"no C++ source for {name}");
    }

    public static string Build(string? plugin, string folder, string gameId, string workDir) {
        var name = Path.GetFileName(folder);
        var toolchain = FindToolchain()!;
        var environment = new Dictionary<string, string> {
            ["PS2DEV"] = toolchain,
            ["PS2SDK"] = Path.Combine(toolchain, "ps2sdk"),
            ["PATH"] = string.Join(Path.PathSeparator, Path.Combine(toolchain, "ee", "bin"), Path.Combine(toolchain, "iop", "bin"), Path.Combine(toolchain, "ps2sdk", "bin"), Environment.GetEnvironmentVariable("PATH")),
        };
        var tool = Path.Combine(SdkDir, ToolName);
        if (!File.Exists(tool)) BuildTool(tool, environment);
        var output = Path.Combine(workDir, "output");
        ParallelLogger.Log($"[INFO] Building {name} ...");
        if (ExternalTools.Run(tool, new[] { "plugin", folder, "--game", gameId, "--out", output }, line => ParallelLogger.Log($"[INFO] {line}"), SdkDir, environment) != 0) throw new InvalidDataException($"source couldn't be compiled with PS2-IRX-ME {SdkVersion}. Check log for details");
        return IrxPlugins.Extensions.Where(extension => plugin == null || Path.GetExtension(plugin).Equals(extension, StringComparison.OrdinalIgnoreCase)).Select(extension => Path.Combine(output, name + extension)).FirstOrDefault(File.Exists) ?? throw new InvalidDataException($"source doesn't build {Path.GetFileName(plugin) ?? name}");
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

    private static void BuildTool(string tool, Dictionary<string, string> environment) {
        if (ExternalTools.FindInPath("g++") is not { } compiler) throw new FileNotFoundException("g++ 13 or newer isn't installed");
        ParallelLogger.Log("[INFO] Compiling PS2-IRX-ME's build tool...");
        var sources = Directory.GetFiles(Path.Combine(SdkDir, "tools"), "*.cpp").Append(Path.Combine(SdkDir, "games", "games.cpp"));
        if (ExternalTools.Run(compiler, new[] { "-std=c++23", "-O2", "-Iinclude", "-Igames", "-o", tool }.Concat(sources), null, SdkDir, environment) != 0 || !File.Exists(tool)) throw new InvalidDataException("PS2-IRX-ME's build tool couldn't be compiled with this g++");
    }

    private static bool HasSource(string folder) => SourcesIn(folder).Any();

    private static IEnumerable<string> SourcesIn(string folder) => new[] { folder, Path.Combine(folder, "ee") }.Where(Directory.Exists).SelectMany(Directory.GetFiles).Where(file => SourceExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()));

    private static void CopyFolder(string source, string target) {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, true);
        }
    }
}
