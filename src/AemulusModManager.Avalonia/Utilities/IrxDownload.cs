using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace AemulusModManager.Utilities;

public record IrxDownload(string Version, IReadOnlyList<string> Urls) {
    public const string DefaultUrl = "https://github.com/Primogenitor33/ps2-irx-me";
    private static readonly string[] AssetSuffixes = { "-pcsx2.zip", "-console.zip" };

    public static async Task<IrxDownload?> FindNewest(string? url) {
        url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim();
        if (RepositoryOf(url) is not { } repository) return new IrxDownload(PackageVersion.Find(RemoteFiles.NameOf(url).Replace("ps2-irx-me", "")) ?? "", [url]);
        using var client = CreateClient();
        using var response = await client.GetAsync($"https://api.github.com/repos/{repository}/releases/latest");
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        try {
            var release = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            var addresses = release["assets"]!.AsArray().Select(asset => asset!["browser_download_url"]!.GetValue<string>()).ToList();
            var urls = AssetSuffixes.Select(suffix => addresses.FirstOrDefault(address => address.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))).OfType<string>().ToList();
            return urls.Count == 0 ? null : new IrxDownload(PackageVersion.Find(release["tag_name"]!.GetValue<string>()) ?? "", urls);
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException or InvalidOperationException) {
            throw new HttpRequestException($"unexpected answer from {repository}");
        }
    }

    public async Task<List<string>> Fetch(string folder) {
        using var client = CreateClient();
        var archives = new List<string>();
        foreach (var url in Urls) {
            var archive = Path.Combine(folder, RemoteFiles.NameOf(url));
            await File.WriteAllBytesAsync(archive, await client.GetByteArrayAsync(url));
            archives.Add(archive);
        }
        return archives;
    }

    public static IReadOnlyList<string> SourcesOf(string? url, string version) {
        url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim();
        var newest = IrxBuilder.ParseSource(url)?.DownloadUrl ?? url;
        return version != "" && RepositoryOf(url) is { } repository ? [$"https://github.com/{repository}/archive/refs/tags/v{version}.zip", newest] : [newest];
    }

    private static string? RepositoryOf(string url) => Regex.Match(url, @"^https://github\.com/([\w.-]+/[\w.-]+?)(?:\.git)?/?$") is { Success: true } match ? match.Groups[1].Value : null;

    private static HttpClient CreateClient() {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Aemulus");
        return client;
    }
}
