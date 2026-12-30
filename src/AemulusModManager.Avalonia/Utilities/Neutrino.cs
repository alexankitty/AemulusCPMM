using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class Neutrino {
    private const string ReleasesUrl = "https://api.github.com/repos/ps2max32/neutrino/releases?per_page=30";
    private const string ManifestName = "aemulus.json";

    private static string CacheDir => Path.Combine(AppPaths.DataDir, "Neutrino");

    public static async Task<string> Install(IrxRelease loader, string folder) {
        var ownVersion = VersionIn(loader.NeutrinoDir);
        var version = await Download(ownVersion);
        if (version == null)
            ParallelLogger.Log("[ERROR] Couldn't download Neutrino");
        if (!Directory.Exists(loader.NeutrinoDir))
            ParallelLogger.Log("[WARNING] The IRX loader release has no neutrino folder");
        Copy(version == null || version == ownVersion ? null : Path.Combine(CacheDir, version), loader.NeutrinoDir, Path.Combine(folder, IrxRelease.NeutrinoName), version != null);
        if (version != null) ParallelLogger.Log($"[INFO] Neutrino version: {version} installed.");
        return version ?? "";
    }

    public static string? FindNewest(IEnumerable<string> versions) => versions.Select(version => (Version: version, Match: Regex.Match(version, @"^v(\d+(?:\.\d+)+)(?:-([a-z]+)\.?(\d*))?$"))).Where(entry => entry.Match.Success)
        .OrderByDescending(entry => Version.Parse(entry.Match.Groups[1].Value)).ThenByDescending(entry => !entry.Match.Groups[2].Success)
        .ThenByDescending(entry => entry.Match.Groups[2].Value, StringComparer.Ordinal).ThenByDescending(entry => int.TryParse(entry.Match.Groups[3].Value, out var number) ? number : 0)
        .Select(entry => entry.Version).FirstOrDefault();

    private static string? VersionIn(string folder) => File.Exists(Path.Combine(folder, "neutrino.elf")) && File.Exists(Path.Combine(folder, "version.txt")) ? FindNewest([File.ReadAllText(Path.Combine(folder, "version.txt")).Trim()]) : null;

    private static async Task<string?> Download(string? ownVersion) {
        Directory.CreateDirectory(CacheDir);
        var last = FindNewest(Directory.GetDirectories(CacheDir).Select(folder => Path.GetFileName(folder)).Append(ownVersion).OfType<string>());
        try {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Aemulus");
            var addresses = JsonNode.Parse(await client.GetStringAsync(ReleasesUrl))!.AsArray().OfType<JsonNode>().Where(release => release["draft"]?.GetValue<bool>() != true)
                .Select(release => (Version: release["tag_name"]!.GetValue<string>(), Url: release["assets"]!.AsArray().Select(asset => asset!["browser_download_url"]!.GetValue<string>()).LastOrDefault(url => url.EndsWith(".7z"))))
                .Where(release => release.Url != null).ToDictionary(release => release.Version, release => release.Url!);
            var newest = FindNewest(addresses.Keys);
            if (newest == null || FindNewest([newest, last ?? newest]) == last) return last;

            ParallelLogger.Log($"[INFO] Downloading Neutrino {newest}");
            var archive = Path.Combine(CacheDir, "neutrino.7z");
            var target = Path.Combine(CacheDir, newest);
            await File.WriteAllBytesAsync(archive, await client.GetByteArrayAsync(addresses[newest]));
            var isExtracted = Archives.Extract(archive, $"{target}.new") && File.Exists(Path.Combine($"{target}.new", "neutrino.elf"));
            File.Delete(archive);
            if (isExtracted) Directory.Move($"{target}.new", target);
            foreach (var folder in Directory.GetDirectories(CacheDir).Where(folder => folder != (isExtracted ? target : Path.Combine(CacheDir, last ?? ""))))
                Directory.Delete(folder, true);
            if (!isExtracted) ParallelLogger.Log($"[WARNING] Couldn't unpack Neutrino {newest}");
            return isExtracted ? newest : last;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or IOException) {
            ParallelLogger.Log($"[WARNING] Couldn't check for a newer Neutrino ({ex.Message})");
            return last;
        }
    }

    private static void Copy(string? neutrinoDir, string loaderDir, string target, bool isComplete) {
        var manifestPath = Path.Combine(target, ManifestName);
        var last = ReadManifest(manifestPath);
        var files = new Dictionary<string, string>();
        foreach (var source in new[] { neutrinoDir, loaderDir }.OfType<string>().Where(Directory.Exists))
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                if (Path.GetRelativePath(source, file).Replace('\\', '/') is var name && (source != loaderDir || IsLoaderFile(name) || !files.ContainsKey(name))) files[name] = file;

        var written = new Dictionary<string, string>();
        foreach (var (name, file) in files) {
            var hash = HashOf(file);
            var copy = Path.Combine(target, name);
            if (File.Exists(copy) && HashOf(copy) is var current && current != hash) {
                var isKnown = last.TryGetValue(name, out var lastHash);
                if (name.StartsWith("config/") && !IsLoaderFile(name) && (!isKnown || current != lastHash)) {
                    ParallelLogger.Log($"[INFO] Kept your {IrxRelease.NeutrinoName}/{name}");
                    if (lastHash != null) written[name] = lastHash;
                    continue;
                }
            }
            if (!File.Exists(copy) || HashOf(copy) != hash) {
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy, true);
            }
            written[name] = hash;
        }
        if (isComplete)
            foreach (var (name, hash) in last.Where(entry => !files.ContainsKey(entry.Key) && File.Exists(Path.Combine(target, entry.Key)) && HashOf(Path.Combine(target, entry.Key)) == entry.Value))
                File.Delete(Path.Combine(target, name));
        else
            foreach (var (name, hash) in last)
                written.TryAdd(name, hash);
        if (written.Count > 0) File.WriteAllText(manifestPath, JsonSerializer.Serialize(written, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsLoaderFile(string name) => Path.GetFileName(name).StartsWith("irxme");

    private static Dictionary<string, string> ReadManifest(string path) {
        try {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (JsonException) {
            return new();
        }
    }

    private static string HashOf(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
