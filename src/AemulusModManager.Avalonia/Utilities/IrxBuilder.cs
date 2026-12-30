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
            var root = new[] { newFolder }.Concat(Directory.GetDirectories(newFolder)).FirstOrDefault(folder => Directory.Exists(Path.Combine(folder, "ps2sdk"))) ?? throw new InvalidDataException("the download has no ps2sdk folder");
            if (Directory.Exists(ToolchainDir)) Directory.Delete(ToolchainDir, true);
            Directory.Move(root, ToolchainDir);
        }
        finally {
            if (Directory.Exists(newFolder)) Directory.Delete(newFolder, true);
        }
    }

    public static void InstallSdk(string folder) {
        if (Path.GetFullPath(folder) == SdkDir) return;
        var tool = Path.Combine(SdkDir, ToolName);
        var keptTool = $"{SdkDir}.tool";
        if (File.Exists(tool)) File.Move(tool, keptTool, true);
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
        return text == "" || text.Contains("://") || Path.IsPathRooted(text) || text.Split('/', '\\').Contains("..") ? null : new IrxSource(text, null, text);
    }

    public static string PrepareSource(IrxSource source, string package, string? archive, string workDir) {
        var folder = package;
        if (archive != null) {
            folder = Path.Combine(workDir, "download");
            if (!Archives.Extract(archive, folder)) throw new InvalidDataException("the downloaded source couldn't be extracted");
            if (Directory.GetFiles(folder).Length == 0 && Directory.GetDirectories(folder) is [var root]) folder = root;
        }
        folder = FileManagement.ResolveCase(folder, source.Folder);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"{source.Address} isn't there");
        var copy = Path.Combine(workDir, "source");
        CopyFolder(folder, copy);
        return copy;
    }

    public static string FindSource(string plugin, bool isOnlyPlugin, string sourceDir, string workDir) {
        var name = Path.GetFileNameWithoutExtension(plugin);
        if (!Regex.IsMatch(name, @"^[\w-]+$")) throw new InvalidDataException($"{name} can't be used as a name");
        var folder = Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories).Where(folder => Path.GetFileName(folder).Equals(name, StringComparison.OrdinalIgnoreCase) && HasSource(folder)).OrderBy(folder => folder.Length).FirstOrDefault();
        if (folder == null && isOnlyPlugin && HasSource(sourceDir)) {
            folder = Path.Combine(workDir, name);
            CopyFolder(sourceDir, folder);
        }
        if (folder != null) return folder;
        throw new InvalidDataException(Directory.EnumerateFiles(sourceDir, "*.c", SearchOption.AllDirectories).Any() ? $"the source of {name} is in C. PS2-IRX-ME only builds C++ source since version 0.10.0, so its author has to port it first" : $"there is no folder {name} with C++ source in it");
    }

    public static string Build(string plugin, string folder, string gameId, string workDir) {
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
        if (ExternalTools.Run(tool, new[] { "plugin", folder, "--game", gameId, "--out", output }, line => ParallelLogger.Log($"[INFO] {line}"), SdkDir, environment) != 0) throw new InvalidDataException("the source couldn't be compiled. The console says why");
        var built = Path.Combine(output, name + Path.GetExtension(plugin).ToLowerInvariant());
        if (!File.Exists(built)) throw new InvalidDataException($"the source makes another kind of plugin than {Path.GetFileName(plugin)}");
        return built;
    }

    private static void BuildTool(string tool, Dictionary<string, string> environment) {
        if (ExternalTools.FindInPath("g++") is not { } compiler) throw new FileNotFoundException("g++ 13 or newer isn't installed, and PS2-IRX-ME's build tool has to be compiled with it once");
        ParallelLogger.Log("[INFO] Compiling PS2-IRX-ME's build tool, which is only needed once...");
        var sources = Directory.GetFiles(Path.Combine(SdkDir, "tools"), "*.cpp").Append(Path.Combine(SdkDir, "games", "games.cpp"));
        if (ExternalTools.Run(compiler, new[] { "-std=c++23", "-O2", "-Iinclude", "-Igames", "-o", tool }.Concat(sources), null, SdkDir, environment) != 0 || !File.Exists(tool)) throw new InvalidDataException("PS2-IRX-ME's build tool couldn't be compiled. It needs g++ 13 or newer");
    }

    private static bool HasSource(string folder) => new[] { folder, Path.Combine(folder, "ee") }.Where(Directory.Exists).SelectMany(Directory.GetFiles).Any(file => SourceExtensions.Contains(Path.GetExtension(file).ToLowerInvariant()));

    private static void CopyFolder(string source, string target) {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })) {
            var copy = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, true);
        }
    }
}
