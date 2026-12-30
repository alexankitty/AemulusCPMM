using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AemulusModManager.Avalonia.Utilities;
using Microsoft.Win32;

namespace AemulusModManager.Utilities;

public class MovieOverlay {
    private const string VulkanRenderer = "14";
    private const string AutomaticRenderer = "-1";
    private const string RegistryPath = @"SOFTWARE\Khronos\Vulkan\ImplicitLayers";
    private const int SafeVersion = 2;
    private const string UsesOwnMovies = "The game plays its own movies";
    private static readonly Dictionary<string, string> Renderers = new() { ["3"] = "Direct3D 11", ["12"] = "OpenGL", ["15"] = "Direct3D 12", ["17"] = "Metal" };
    private static readonly Dictionary<string, string> SystemRenderers = new() { [AutomaticRenderer] = "Automatic", ["11"] = "Null", ["13"] = "Software" };

    private static string ManifestPath => OperatingSystem.IsWindows()
        ? Path.Combine(AppPaths.DataDir, WindowsManifestName)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "vulkan", "implicit_layer.d", "aemulus_pcsx2_movies.json");

    [SupportedOSPlatform("windows")]
    private static SecurityIdentifier CurrentUser => WindowsIdentity.GetCurrent().User!;

    [SupportedOSPlatform("windows")]
    private static string PlainFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), $"AemulusPackageManager-{CurrentUser.Value}");

    private readonly string _folder;
    private readonly JsonNode _manifest;

    private MovieOverlay(string folder, JsonNode manifest) {
        _folder = folder;
        _manifest = manifest;
    }

    public const string LayerName = "movie_layer.json";
    private const string WindowsFolder = "windows";
    private const string WindowsManifestName = "MovieOverlay.json";

    public static void Update(string? hostDir, string gameId, string? launcherPath, Pcsx2Folder? pcsx2, Pcsx2Game game) {
        try {
            var overlay = Find(hostDir, gameId);
            if (overlay == null || !overlay.Install(launcherPath)) Uninstall();
            else overlay.CheckRenderer(pcsx2, game);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't change PCSX2's movie overlay ({ex.Message})");
        }
    }

    private static MovieOverlay? Find(string? hostDir, string gameId) {
        if (string.IsNullOrEmpty(hostDir)) return null;
        var folder = Path.GetFullPath(FileManagement.ResolveCase(hostDir, IrxRelease.FolderName, gameId, "movies"));
        var windowsFolder = FileManagement.ResolveCase(folder, WindowsFolder);
        if (OperatingSystem.IsWindows() && File.Exists(Path.Combine(windowsFolder, LayerName))) folder = windowsFolder;
        var layerPath = Path.Combine(folder, LayerName);
        if (!File.Exists(layerPath)) return null;
        try {
            var manifest = JsonNode.Parse(File.ReadAllText(layerPath));
            var library = (string?)manifest?["layer"]?["library_path"];
            var extension = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
            if (library != null && library.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, library)))
                return new MovieOverlay(folder, manifest!);
            ParallelLogger.Log($"[WARNING] The movie overlay in {folder} has no version for this system. {UsesOwnMovies}.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[WARNING] Couldn't read {layerPath} ({ex.Message}). {UsesOwnMovies}.");
        }
        return null;
    }

    private void CheckRenderer(Pcsx2Folder? pcsx2, Pcsx2Game game) {
        if (pcsx2 == null) return;
        var renderer = new[] { new IniFile(pcsx2.GameSettingsPath(game)), pcsx2.Settings }.Select(settings => settings.GetAll("EmuCore/GS", "Renderer").LastOrDefault()).FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? AutomaticRenderer;
        if (renderer == VulkanRenderer || OperatingSystem.IsLinux() && !Renderers.ContainsKey(renderer)) return;
        ParallelLogger.Log($"[WARNING] The movie overlay needs PCSX2's Vulkan renderer, but this game is set to {Renderers.GetValueOrDefault(renderer) ?? SystemRenderers.GetValueOrDefault(renderer, renderer)}. {UsesOwnMovies} until you pick Vulkan in PCSX2's graphics settings.");
    }

    private bool Install(string? launcherPath) {
        var launcher = File.Exists(launcherPath) ? launcherPath : null;
        if (launcher != null && IsFlatpak(launcher)) {
            ParallelLogger.Log($"[WARNING] The movie overlay can't be used with a Flatpak of PCSX2, because its player can't run inside it. {UsesOwnMovies}. The AppImage works.");
            return false;
        }
        var layer = _manifest["layer"]!;
        var isSafe = int.TryParse(layer["implementation_version"]?.ToString(), out var version) && version >= SafeVersion;
        if (!isSafe) {
            if (launcher == null || !IsAppImage(launcher)) {
                ParallelLogger.Log($"[WARNING] {(OperatingSystem.IsLinux() ? "This version of the movie overlay only works with PCSX2's AppImage. Set PCSX2 Path in config to it and build again" : "This version of the movie overlay can't be added to PCSX2 here. It needs an updated package")}. {UsesOwnMovies}.");
                return false;
            }
            layer["enable_environment"] = new JsonObject { ["APPIMAGE"] = RealPath(launcher) };
        }
        layer["library_path"] = Path.GetFullPath(Path.Combine(_folder, (string)layer["library_path"]!));
        MakePlayerExecutable();
        var path = ManifestPath;
        if (OperatingSystem.IsWindows() && !Ascii.IsValid(path)) path = Path.Combine(PreparePlainFolder(), WindowsManifestName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, _manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (OperatingSystem.IsWindows()) {
            Register(path);
            RemoveManifests(path);
        }
        ParallelLogger.Log($"[INFO] {(isSafe ? "PCSX2" : Path.GetFileName(launcher))} shows the movie overlay now, however you start it");
        return true;
    }

    private static void Uninstall() {
        if (OperatingSystem.IsWindows()) {
            if (!RemoveManifests()) return;
        }
        else {
            if (!File.Exists(ManifestPath)) return;
            File.Delete(ManifestPath);
        }
        ParallelLogger.Log("[INFO] Removed the movie overlay from PCSX2");
    }

    [SupportedOSPlatform("windows")]
    private static bool RemoveManifests(string? keptPath = null) {
        var paths = new[] { ManifestPath, Path.Combine(PlainFolder, WindowsManifestName) }.Where(path => path != keptPath && File.Exists(path)).ToList();
        foreach (var path in paths) {
            Unregister(path);
            File.Delete(path);
        }
        if (Directory.Exists(PlainFolder) && !Directory.EnumerateFileSystemEntries(PlainFolder).Any()) Directory.Delete(PlainFolder);
        return paths.Count > 0;
    }

    [SupportedOSPlatform("windows")]
    private static string PreparePlainFolder() {
        var folder = new DirectoryInfo(PlainFolder);
        if (!Ascii.IsValid(folder.FullName)) throw new IOException($"Vulkan can't read it from {AppPaths.DataDir}, because of the special letters in that path");
        var security = new DirectorySecurity();
        security.SetOwner(CurrentUser);
        security.SetAccessRuleProtection(true, false);
        foreach (var identity in new[] { CurrentUser, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (!folder.Exists) folder.Create(security);
        folder.Refresh();
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || !CurrentUser.Equals(folder.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)))) throw new IOException($"{folder.FullName} belongs to someone else. Delete it and build again");
        folder.SetAccessControl(security);
        return folder.FullName;
    }

    [SupportedOSPlatform("windows")]
    private static void Register(string path) {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue(path, 0, RegistryValueKind.DWord);
    }

    [SupportedOSPlatform("windows")]
    private static void Unregister(string path) {
        using var key = Registry.CurrentUser.OpenSubKey(RegistryPath, true);
        key?.DeleteValue(path, false);
    }

    private static bool IsAppImage(string path) {
        if (!OperatingSystem.IsLinux()) return false;
        using var stream = File.OpenRead(path);
        var start = new byte[10];
        return stream.ReadAtLeast(start, start.Length, false) == start.Length && start.AsSpan(8).SequenceEqual("AI"u8);
    }

    private static string RealPath(string path) => Path.GetFullPath(path).Split('/', StringSplitOptions.RemoveEmptyEntries)
        .Aggregate("/", (folder, name) => Path.Combine(folder, name) is var next && File.ResolveLinkTarget(next, true) is { } target ? RealPath(target.FullName) : next);

    private static bool IsFlatpak(string path) {
        if (!OperatingSystem.IsLinux()) return false;
        var target = File.ResolveLinkTarget(path, true)?.FullName ?? path;
        return Path.GetFileName(target) == "flatpak" || new FileInfo(target).Length < 65536 && File.ReadAllText(target) is var text && text.StartsWith("#!") && text.Contains("flatpak run");
    }

    private void MakePlayerExecutable() {
        var player = Path.Combine(_folder, "movieplayer");
        if (!OperatingSystem.IsWindows() && File.Exists(player))
            File.SetUnixFileMode(player, File.GetUnixFileMode(player) | UnixFileMode.UserExecute);
    }
}
