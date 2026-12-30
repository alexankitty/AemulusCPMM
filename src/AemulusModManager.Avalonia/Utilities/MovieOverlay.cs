using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public class MovieOverlay {
    private const string VulkanRenderer = "14";
    private const string AutomaticRenderer = "-1";
    private const string UsesOwnMovies = "The game plays its own movies";
    private static readonly Dictionary<string, string> Renderers = new() { ["3"] = "Direct3D 11", ["12"] = "OpenGL", ["15"] = "Direct3D 12", ["17"] = "Metal" };
    private static readonly Dictionary<string, string> SystemRenderers = new() { [AutomaticRenderer] = "Automatic", ["11"] = "Null", ["13"] = "Software" };

    private readonly string _folder;
    private readonly string _layerName;

    private MovieOverlay(string folder, string layerName) {
        _folder = folder;
        _layerName = layerName;
    }

    public static MovieOverlay? Find(string? hostDir, string gameId) {
        if (string.IsNullOrEmpty(hostDir)) return null;
        var folder = Path.GetFullPath(FileManagement.ResolveCase(hostDir, IrxRelease.FolderName, gameId, "movies"));
        var layerPath = Path.Combine(folder, "movie_layer.json");
        if (!File.Exists(layerPath)) return null;
        try {
            var layer = JsonNode.Parse(File.ReadAllText(layerPath))?["layer"];
            var name = (string?)layer?["name"];
            var library = (string?)layer?["library_path"];
            var extension = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
            if (name != null && library != null && library.EndsWith(extension, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(folder, library)))
                return new MovieOverlay(folder, name);
            ParallelLogger.Log($"[WARNING] The movie overlay in {folder} has no version for this system. {UsesOwnMovies}.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[WARNING] Couldn't read {layerPath} ({ex.Message}). {UsesOwnMovies}.");
        }
        return null;
    }

    public void CheckRenderer(Pcsx2Folder? pcsx2, Pcsx2Game game) {
        if (pcsx2 == null) return;
        var renderer = new[] { new IniFile(pcsx2.GameSettingsPath(game)), pcsx2.Settings }.Select(settings => settings.GetAll("EmuCore/GS", "Renderer").LastOrDefault()).FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? AutomaticRenderer;
        if (renderer == VulkanRenderer || OperatingSystem.IsLinux() && !Renderers.ContainsKey(renderer)) return;
        ParallelLogger.Log($"[WARNING] The movie overlay needs PCSX2's Vulkan renderer, but this game is set to {Renderers.GetValueOrDefault(renderer) ?? SystemRenderers.GetValueOrDefault(renderer, renderer)}. {UsesOwnMovies} until you pick Vulkan in PCSX2's graphics settings.");
    }

    public void AddTo(ProcessStartInfo info) {
        if (IsFlatpak(info.FileName)) {
            ParallelLogger.Log($"[WARNING] The movie overlay can't be used with a Flatpak of PCSX2, because its player can't run inside it. {UsesOwnMovies}. The AppImage works.");
            return;
        }
        if (!IsProgram(info.FileName)) {
            ParallelLogger.Log($"[WARNING] The movie overlay can only be used when the launcher in config is PCSX2's own program, not {Path.GetFileName(info.FileName)}. {UsesOwnMovies}.");
            return;
        }
        MakePlayerExecutable();
        info.UseShellExecute = false;
        AddValue(info, string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VK_LAYER_PATH")) ? "VK_ADD_LAYER_PATH" : "VK_LAYER_PATH", _folder);
        AddValue(info, "VK_INSTANCE_LAYERS", _layerName);
        ParallelLogger.Log("[INFO] Starting PCSX2 with the movie overlay");
    }

    private static void AddValue(ProcessStartInfo info, string name, string value) {
        var values = (info.Environment.TryGetValue(name, out var current) ? current ?? "" : "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (!values.Contains(value))
            info.Environment[name] = string.Join(Path.PathSeparator, values.Append(value));
    }

    private static bool IsProgram(string path) => OperatingSystem.IsWindows() ? Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) : (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0;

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
