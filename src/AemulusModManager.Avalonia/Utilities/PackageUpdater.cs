using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Avalonia.Views;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.PackageUpdating;
using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using Newtonsoft.Json;
using Octokit;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using AemulusModManager.Avalonia.Converters;

namespace AemulusModManager.Avalonia;

public class PackageUpdater {
    private readonly HttpClient client;
    private readonly GitHubClient gitHubClient;
    private readonly DialogService _dialogService;
    private UpdateProgressBox? _progressBox;
    private string dataLocation;

    public bool DeleteOldVersions { get; init; }

    public PackageUpdater(DialogService dialogService) {
        client = new HttpClient();
        gitHubClient = new GitHubClient(new ProductHeaderValue("Aemulus"));
        _dialogService = dialogService;
        dataLocation = Utilities.AppPaths.DataDir;
    }

    private string ConvertUrl(string oldUrl) {
        try {
            var handler = new HttpClientHandler { AllowAutoRedirect = false };
            using var httpClient = new HttpClient(handler);
            httpClient.Timeout = TimeSpan.FromSeconds(10);
            var request = new HttpRequestMessage(HttpMethod.Head, oldUrl);
            var response = httpClient.Send(request);
            if ((int)response.StatusCode >= 300 && (int)response.StatusCode <= 399) {
                var location = response.Headers.Location?.ToString();
                return location ?? oldUrl;
            }
            return oldUrl;
        }
        catch {
            return oldUrl;
        }
    }

    public async Task<bool> CheckForUpdate(DisplayedMetadata[] rows, string game, CancellationTokenSource cancellationToken, bool downloadingMissing = false) {
        var updated = false;
        var gameBananaRows = rows.Where(row => Converters.UrlConverter.ConvertUrl(row.link) == "GameBanana").Select(row => (Row: row, Link: ReadGameBananaLink(row.link))).Where(entry => entry.Link.Id != "").ToList();
        foreach (var type in gameBananaRows.GroupBy(entry => entry.Link.Type)) {
            try {
                var items = await FetchGameBananaItems(type.Key, type.Select(entry => entry.Link.Id).Distinct());
                foreach (var (row, link) in type) {
                    if (!items.TryGetValue(link.Id, out var item))
                        AemulusModManager.Utilities.ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates, because {row.link} isn't on GameBanana");
                    else if (await GameBananaUpdate(item, row, game, new Progress<DownloadProgress>(ReportUpdateProgress), CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token), downloadingMissing))
                        updated = true;
                }
            }
            catch (Exception e) {
                AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Error whilst checking GameBanana for updates: {e.Message}");
            }
        }
        try {
            DisplayedMetadata[] gitHubRows = rows.Where(row => Converters.UrlConverter.ConvertUrl(row.link) == "GitHub").ToArray();
            if (gitHubRows.Length > 0) {
                foreach (DisplayedMetadata row in gitHubRows) {
                    try {
                        Uri? uri = CreateUri(row.link);
                        if (uri == null) continue;
                        Release latestRelease = await gitHubClient.Repository.Release.GetLatest(uri.Segments[1].Replace("/", ""), uri.Segments[2].Replace("/", ""));
                        if (await GitHubUpdate(latestRelease, row, game, new Progress<DownloadProgress>(ReportUpdateProgress), cancellationToken, downloadingMissing))
                            updated = true;
                    }
                    catch (Exception e) {
                        AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Error whilst updating/checking for updates for {row.name}: {e.Message}");
                    }
                }
            }
        }
        catch (HttpRequestException e) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Connection error whilst checking for updates: {e.Message}");
        }
        catch (Exception e) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Error whilst checking for updates: {e.Message}");
        }
        return updated;
    }

    private (string Type, string Id) ReadGameBananaLink(string link) {
        var (type, id) = SplitGameBananaLink(link);
        return type is "Gamefile" or "Skin" or "Gui" or "Texture" or "Effect" ? SplitGameBananaLink(ConvertUrl(link)) : (type, id);
    }

    private (string Type, string Id) SplitGameBananaLink(string link) {
        var match = Regex.Match(CreateUri(link)?.AbsolutePath ?? "", @"^/([a-z]+)s/(?:download/)?(\d+)", RegexOptions.IgnoreCase);
        return match.Success ? (char.ToUpper(match.Groups[1].Value[0]) + match.Groups[1].Value[1..].ToLower(), match.Groups[2].Value) : ("", "");
    }

    private async Task<Dictionary<string, GameBananaAPIV4>> FetchGameBananaItems(string type, IEnumerable<string> ids) {
        var items = new Dictionary<string, GameBananaAPIV4>();
        foreach (var chunk in ids.Chunk(100)) {
            var wanted = chunk.ToList();
            while (wanted.Count > 0) {
                using var response = await client.GetAsync($"https://gamebanana.com/apiv6/{type}/Multi?_csvProperties=_idRow,_aModManagerIntegrations,_sName,_bHasUpdates,_aLatestUpdates,_aFiles,_aPreviewMedia,_aAlternateFileSources&_csvRowIds={string.Join(',', wanted)}");
                var text = await response.Content.ReadAsStringAsync();
                if (response.IsSuccessStatusCode) {
                    foreach (var item in JsonConvert.DeserializeObject<List<GameBananaAPIV4>>(text.Replace("\"_aModManagerIntegrations\": []", "\"_aModManagerIntegrations\": {}")) ?? new())
                        items[item.ID] = item;
                    break;
                }
                var missing = Regex.Matches(text, $@"{type}\.(\d+)\b").Select(match => match.Groups[1].Value).ToHashSet();
                if (wanted.RemoveAll(missing.Contains) == 0) response.EnsureSuccessStatusCode();
            }
        }
        return items;
    }

    public async Task<bool> CheckForAemulusUpdate(string aemulusVersion, CancellationTokenSource cancellationToken) {
        try {
            Uri? uri = CreateUri("https://github.com/TekkaGB/AemulusModManager");
            if (uri == null) return false;
            Release release = await gitHubClient.Repository.Release.GetLatest(uri.Segments[1].Replace("/", ""), uri.Segments[2].Replace("/", ""));
            Match onlineVersionMatch = Regex.Match(release.TagName, @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
            string? onlineVersion = null;
            if (onlineVersionMatch.Success) {
                onlineVersion = onlineVersionMatch.Groups["version"].Value;
            }
            if (PackageVersion.IsNewer(onlineVersion, aemulusVersion)) {
                AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] An update is available for Aemulus ({onlineVersion})");
                var yes = await _dialogService.ShowNotification(
                    $"Aemulus has a new update ({release.TagName}):\n{release.Body}\n\nPlease download the latest version from GitHub.", true);
                // Self-update via Onova is Windows-only; on Linux, just notify the user
            }
            else {
                AemulusModManager.Utilities.ParallelLogger.Log("[INFO] No updates available for Aemulus");
            }
        }
        catch (Exception e) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Error whilst checking for updates: {e.Message}");
        }
        return false;
    }

    private void ReportUpdateProgress(DownloadProgress progress) {
        if (_progressBox == null) return;
        _ = _dialogService.UpdateProgress(_progressBox, progress.Percentage,
            $"Downloading {progress.FileName}...",
            $"{Math.Round(progress.Percentage * 100, 2)}% " +
            $"({AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.DownloadedBytes)} of {AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.TotalBytes)})");
    }

    private async Task<bool> GameBananaUpdate(GameBananaAPIV4 item, DisplayedMetadata row, string game, Progress<DownloadProgress> progress, CancellationTokenSource cancellationToken, bool downloadingMissing) {
        var updated = false;
        if (!downloadingMissing && item.HasUpdates != null && (bool)item.HasUpdates) {
            GameBananaItemUpdate[] updates = item.Updates ?? Array.Empty<GameBananaItemUpdate>();
            int updateIndex = 0;
            string? onlineVersion = ExtractVersion(updates, ref updateIndex);

            Match localVersionMatch = Regex.Match(row.version ?? "", @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
            string? localVersion = localVersionMatch.Success ? localVersionMatch.Groups["version"].Value : null;

            if (row.skippedVersion != null) {
                if (row.skippedVersion == "all" || !PackageVersion.IsNewer(onlineVersion, row.skippedVersion)) {
                    AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] No updates available for {row.name}");
                    return false;
                }
            }
            if (PackageVersion.IsNewer(onlineVersion, localVersion)) {
                AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] An update is available for {row.name} ({onlineVersion})");
                var packageXmlPath = Utilities.FileManagement.ResolveCase(dataLocation, "Packages", game, row.path ?? "", "Package.xml");
                var (yesNo, _) = await _dialogService.ShowChangelog(updates[updateIndex], row.name,
                    $"Would you like to update {row.name} to version {onlineVersion}?",
                    row, onlineVersion ?? "", packageXmlPath, false);
                if (!yesNo) {
                    AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Cancelled update for {row.name}");
                    return false;
                }
                await GameBananaDownload(item, row, game, progress, cancellationToken, downloadingMissing, updates, onlineVersion, updateIndex);
                updated = true;
            }
            else {
                AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] No updates available for {row.name}");
            }
        }
        else if (downloadingMissing) {
            var yes = await _dialogService.ShowDownloadConfirm(row.name, item.Owner?.Name, item.Image);
            if (yes) {
                await GameBananaDownload(item, row, game, progress, cancellationToken, downloadingMissing, null, null, 0);
            }
        }
        else {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] No updates available for {row.name}");
        }
        return updated;
    }

    private string? ExtractVersion(GameBananaItemUpdate[] updates, ref int updateIndex) {
        string? onlineVersion = null;
        Match match;
        for (int i = 0; i < Math.Min(updates.Length, 2); i++) {
            if (updates[i].Version is string version) {
                match = Regex.Match(version, @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
                if (match.Success) { updateIndex = i; return match.Groups["version"].Value; }
            }
            match = Regex.Match(updates[i].Title ?? "", @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
            if (match.Success) { updateIndex = i; return match.Groups["version"].Value; }
        }
        return onlineVersion;
    }

    private async Task GameBananaDownload(GameBananaAPIV4 item, DisplayedMetadata row, string game, Progress<DownloadProgress> progress, CancellationTokenSource cancellationToken, bool downloadingMissing, GameBananaItemUpdate[]? updates, string? onlineVersion, int updateIndex) {
        string? downloadUrl = null;
        string? fileName = null;
        List<GameBananaItemFile> aemulusCompatibleFiles = (item.Files ?? new()).Where(x => x.ID != null && item.ModManagerIntegrations?.ContainsKey(x.ID) == true).ToList();
        if (aemulusCompatibleFiles.Count > 1) {
            var (url, name) = await _dialogService.ShowFileSelector(aemulusCompatibleFiles, row.name);
            downloadUrl = url;
            fileName = name;
        }
        else if (aemulusCompatibleFiles.Count == 1) {
            downloadUrl = aemulusCompatibleFiles[0].DownloadUrl;
            fileName = aemulusCompatibleFiles[0].FileName;
        }
        else if (!downloadingMissing) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] An update is available for {row.name} ({onlineVersion}) but there are no downloads directly from GameBanana.");
            await _dialogService.ShowAltLinks(item.AlternateFileSources, row.name, game, true);
            return;
        }
        if (downloadUrl != null && fileName != null) {
            await DownloadFile(downloadUrl, fileName, game, row, onlineVersion, progress, cancellationToken, downloadingMissing);
        }
        else {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Cancelled update for {row.name}");
        }
    }

    private async Task<bool> GitHubUpdate(Release release, DisplayedMetadata row, string game, Progress<DownloadProgress> progress, CancellationTokenSource cancellationToken, bool downloadingMissing) {
        var updated = false;
        if (downloadingMissing) {
            var yes = await _dialogService.ShowDownloadConfirm(row.name, row.author);
            if (yes) {
                await GithubDownload(release, row, game, progress, cancellationToken, downloadingMissing);
            }
        }
        else {
            Match onlineVersionMatch = Regex.Match(release.TagName, @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
            string? onlineVersion = onlineVersionMatch.Success ? onlineVersionMatch.Groups["version"].Value : null;

            Match localVersionMatch = Regex.Match(row.version ?? "", @"(?<version>([0-9]+\.?)+)[^a-zA-Z]*");
            string? localVersion = localVersionMatch.Success ? localVersionMatch.Groups["version"].Value : null;

            if (row.skippedVersion != null) {
                if (row.skippedVersion == "all" || !PackageVersion.IsNewer(onlineVersion, row.skippedVersion)) {
                    AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] No updates available for {row.name}");
                    return false;
                }
            }
            if (PackageVersion.IsNewer(onlineVersion, localVersion)) {
                AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] An update is available for {row.name} ({release.TagName})");
                var yes = await _dialogService.ShowNotification(
                    $"{row.name} has an update ({release.TagName}):\n{release.Body}\n\nWould you like to update?", false);
                if (!yes) return false;
                await GithubDownload(release, row, game, progress, cancellationToken, downloadingMissing);
                updated = true;
            }
            else {
                AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] No updates available for {row.name}");
            }
        }
        return updated;
    }

    private async Task GithubDownload(Release release, DisplayedMetadata row, string game, Progress<DownloadProgress> progress, CancellationTokenSource cancellationToken, bool downloadingMissing) {
        string? downloadUrl, fileName;
        if (release.Assets.Count > 1) {
            var (url, name) = await _dialogService.ShowFileSelector(release.Assets, row.name);
            downloadUrl = url;
            fileName = name;
        }
        else if (release.Assets.Count == 1) {
            downloadUrl = release.Assets.First().BrowserDownloadUrl;
            fileName = release.Assets.First().Name;
        }
        else {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] An update is available for {row.name} ({release.TagName}) but no downloadable files are available.");
            var yes = await _dialogService.ShowNotification(
                $"{row.name} has an update ({release.TagName}) but no downloadable files.\nWould you like to go to the page to manually download the update?", false);
            if (yes) {
                Process.Start(new ProcessStartInfo(row.link) { UseShellExecute = true });
            }
            return;
        }
        if (downloadUrl != null && fileName != null) {
            await DownloadFile(downloadUrl, fileName, game, row, release.TagName, progress, CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token), downloadingMissing);
        }
        else {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Cancelled update for {row.name}");
        }
    }

    private async Task DownloadFile(string uri, string fileName, string game, DisplayedMetadata row, string? version, Progress<DownloadProgress> progress, CancellationTokenSource cancellationToken, bool downloadingMissing) {
        var filePath = Path.Combine(dataLocation, "Downloads", fileName);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            _progressBox = _dialogService.CreateProgressBox(cancellationToken);
            await _dialogService.UpdateProgress(_progressBox, 0, $"Downloading {fileName}", "");
            _progressBox.Title = $"{row.name} {(downloadingMissing ? "Download" : "Update")} Progress";
            await _dialogService.ShowProgressBox(_progressBox);
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Downloading {fileName}");
            using (var fs = new FileStream(filePath, System.IO.FileMode.Create, FileAccess.Write, FileShare.None)) {
                await client.DownloadAsync(uri, fs, fileName, progress, cancellationToken.Token);
            }
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Finished downloading {fileName}");
            await CloseProgress();
            await Task.Run(() => {
                var installed = PackageInstaller.Install(filePath, game);
                if (!downloadingMissing) PackageInstaller.ReplaceOld(game, row.path, row.id, installed, DeleteOldVersions);
            });
        }
        catch (OperationCanceledException) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[INFO] Cancelled downloading {fileName}");
        }
        catch (Exception e) {
            AemulusModManager.Utilities.ParallelLogger.Log($"[ERROR] Error whilst downloading {fileName}: {e.Message}");
        }
        finally {
            await CloseProgress();
            if (File.Exists(filePath)) File.Delete(filePath);
        }
    }

    private async Task CloseProgress() {
        if (_progressBox == null) return;
        await _dialogService.CloseProgressBox(_progressBox);
        _progressBox = null;
    }

    private Uri? CreateUri(string url) {
        if ((Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || Uri.TryCreate("http://" + url, UriKind.Absolute, out uri)) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) {
            return uri;
        }
        return null;
    }
}
