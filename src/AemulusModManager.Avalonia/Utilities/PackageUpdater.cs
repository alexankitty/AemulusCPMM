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
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace AemulusModManager.Avalonia;

public class PackageUpdater {
    private readonly HttpClient client;
    private readonly GitHubClient gitHubClient;
    private readonly DialogService _dialogService;
    private UpdateProgressBox? _progressBox;
    private string dataLocation;

    public bool DeleteOldVersions { get; init; }
    public bool ShowNotes { get; init; } = true;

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

    public async Task<bool> CheckForUpdate(DisplayedMetadata[] rows, string game, CancellationTokenSource cancellationToken, bool isChosen = false) {
        var updated = false;
        var links = rows.Select(row => (Row: row, Site: Converters.UrlConverter.ConvertUrl(row.link), Link: ReadGameBananaLink(row.link))).ToList();
        foreach (var (row, _, _) in links.Where(entry => isChosen && !(entry.Site == "GitHub" || entry.Site == "GameBanana" && entry.Link.Id != "")))
            ParallelLogger.Log($"[INFO] Can't check {row.name} for updates, because {(string.IsNullOrEmpty(row.link) ? "it has no link" : $"{row.link} isn't a mod on GameBanana or a repository on GitHub")}");
        foreach (var type in links.Where(entry => entry.Site == "GameBanana" && entry.Link.Id != "").GroupBy(entry => entry.Link.Type)) {
            try {
                var items = await FetchGameBananaItems(type.Key, type.Select(entry => entry.Link.Id).Distinct());
                foreach (var (row, _, link) in type) {
                    if (!items.TryGetValue(link.Id, out var item))
                        ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates, because {row.link} isn't on GameBanana");
                    else if (await OfferGameBananaUpdate(item, link, row, game, isChosen, cancellationToken))
                        updated = true;
                }
            }
            catch (Exception e) {
                ParallelLogger.Log($"[ERROR] Error whilst checking GameBanana for updates: {e.Message}");
            }
        }
        foreach (var (row, _, _) in links.Where(entry => entry.Site == "GitHub")) {
            try {
                if (await OfferGitHubUpdate(row, game, isChosen, cancellationToken)) updated = true;
            }
            catch (Exception e) {
                ParallelLogger.Log($"[ERROR] Error whilst checking {row.name} for updates: {e.Message}");
            }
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
                using var response = await client.GetAsync($"https://gamebanana.com/apiv6/{type}/Multi?_csvProperties=_idRow,_bIsTrashed,_bIsPrivate,_bIsObsolete,_sObsolescenceNotice,_aModManagerIntegrations,_sName,_bHasUpdates,_aLatestUpdates,_aFiles&_csvRowIds={string.Join(',', wanted)}");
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
            string? onlineVersion = PackageVersion.Find(release.TagName);
            if (PackageVersion.IsNewer(onlineVersion, aemulusVersion)) {
                ParallelLogger.Log($"[INFO] An update is available for Aemulus ({onlineVersion})");
                var yes = await _dialogService.ShowNotification(
                    $"Aemulus has a new update ({release.TagName}):\n{release.Body}\n\nPlease download the latest version from GitHub.", true);
                // Self-update via Onova is Windows-only; on Linux, just notify the user
            }
            else {
                ParallelLogger.Log("[INFO] No updates available for Aemulus");
            }
        }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] Error whilst checking for updates: {e.Message}");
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

    private async Task<bool> OfferGameBananaUpdate(GameBananaAPIV4 item, (string Type, string Id) link, DisplayedMetadata row, string game, bool isChosen, CancellationTokenSource cancellationToken) {
        if (item.IsTrashed == true || item.IsPrivate == true || item.Files == null) {
            ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates, because its page on GameBanana was removed or is private");
            return false;
        }
        var notes = UpdateNotes.Convert(item.Updates);
        var problem = "";
        async Task LoadNotes() {
            try {
                notes = await UpdateNotes.FromGameBanana(client, link.Type, link.Id, VersionOf(row, game), cancellationToken.Token);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested) {
                problem = "\n\nGameBanana didn't send all of the notes, so older ones can be missing.";
                ParallelLogger.Log($"[WARNING] Couldn't load all update notes of {row.name} ({e.Message})");
            }
        }
        if (notes.Count > 0 && UpdateNotes.NewestVersion(notes) == "") await LoadNotes();
        if (!IsOffered(row, game, UpdateNotes.NewestVersion(notes), isChosen)) return false;
        if (ShowNotes && problem == "") await LoadNotes();

        var version = UpdateNotes.NewestVersion(notes);
        if (!await Confirm(row, game, version, notes, $"{(item.IsObsolete == true ? $"\n\n{(GameBananaRecord.ConvertHtmlToText(item.ObsolescenceNotice ?? "") is { Length: > 0 } notice ? notice : "Its page says that it's obsolete.")}" : "")}{problem}")) return false;

        var files = item.Files.Where(file => file.ID != null && file.DownloadUrl != null && file.FileName != null && item.ModManagerIntegrations?.ContainsKey(file.ID) == true).ToList();
        if (files.Count == 0) return await OfferPage(row, version);
        var url = files[0].DownloadUrl;
        if (files.Count > 1) (url, _) = await _dialogService.ShowFileSelector(files, row.name);
        if (files.Find(file => file.DownloadUrl == url) is not { } chosen) return Cancel(row);
        return await Download(chosen.DownloadUrl!, chosen.FileName!, chosen.Md5, files.Count > 1, row, game, version, cancellationToken);
    }

    private async Task<bool> OfferGitHubUpdate(DisplayedMetadata row, string game, bool isChosen, CancellationTokenSource cancellationToken) {
        if (Regex.Match(CreateUri(row.link)?.AbsolutePath ?? "", "^/([^/]+)/([^/]+)") is not { Success: true } link) {
            ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates, because {row.link} isn't a repository");
            return false;
        }
        var (owner, repository) = (link.Groups[1].Value, link.Groups[2].Value);
        var release = await gitHubClient.Repository.Release.GetLatest(owner, repository);
        var version = PackageVersion.Find(release.TagName) ?? "";
        if (!IsOffered(row, game, version, isChosen)) return false;
        var notes = ShowNotes ? await UpdateNotes.FromGitHub(gitHubClient, owner, repository, VersionOf(row, game)) : [];
        if (!await Confirm(row, game, version, notes, "")) return false;

        if (release.Assets.Count == 0) return await OfferPage(row, version);
        var url = release.Assets[0].BrowserDownloadUrl;
        if (release.Assets.Count > 1) (url, _) = await _dialogService.ShowFileSelector(release.Assets, row.name);
        if (release.Assets.FirstOrDefault(asset => asset.BrowserDownloadUrl == url) is not { } chosen) return Cancel(row);
        return await Download(chosen.BrowserDownloadUrl, chosen.Name, null, release.Assets.Count > 1, row, game, version, cancellationToken);
    }

    private static string VersionOf(DisplayedMetadata row, string game) => PackageInstaller.InstalledVersion(game, row.path) is { Length: > 0 } version ? version : row.version ?? "";

    private static bool IsOffered(DisplayedMetadata row, string game, string version, bool isChosen) {
        var installed = VersionOf(row, game);
        var isUnknown = PackageVersion.Find(installed) == null;
        var skipped = isChosen ? "" : row.skippedVersion ?? "";
        if (version == "")
            ParallelLogger.Log($"[INFO] {row.name} has no updates with a version on its page");
        else if (!isUnknown && !PackageVersion.IsNewer(version, installed))
            ParallelLogger.Log($"[INFO] {row.name} is up to date ({installed})");
        else if (skipped == "all" || skipped != "" && !PackageVersion.IsNewer(version, skipped))
            ParallelLogger.Log($"[INFO] {row.name} has an update ({version}) that you skipped. Right-click it and check for updates to get it anyway");
        else if (isUnknown && !isChosen)
            ParallelLogger.Log($"[INFO] Can't tell if {row.name} is up to date, because it doesn't say its version. The newest is {version}. Right-click it and check for updates to get it");
        else {
            ParallelLogger.Log($"[INFO] An update is available for {row.name} ({version})");
            return true;
        }
        return false;
    }

    private async Task<bool> Confirm(DisplayedMetadata row, string game, string version, List<UpdateNote> notes, string remark) {
        var installed = VersionOf(row, game);
        var isUnknown = PackageVersion.Find(installed) == null;
        var question = isUnknown ? $"{row.name} doesn't say which version it is. The newest one is {version}. Would you like to install it over yours?" : $"Would you like to update {row.name} from version {installed} to {version}?";
        var answer = await _dialogService.ShowChangelog(row.name, question + remark, ShowNotes ? UpdateNotes.Since(notes, installed) : []);
        if (answer == UpdateAnswer.Yes) return true;
        if (answer == UpdateAnswer.Skip) PackageInstaller.SetElement(game, row.path, "skippedVersion", version);
        return Cancel(row);
    }

    private async Task<bool> OfferPage(DisplayedMetadata row, string version) {
        ParallelLogger.Log($"[INFO] {row.name} {version} has no file that Aemulus can install");
        if (await _dialogService.ShowNotification($"{row.name} {version} has no file that Aemulus can install by itself.\n\nWould you like to open its page?", false))
            Process.Start(new ProcessStartInfo(row.link) { UseShellExecute = true });
        return false;
    }

    private static bool Cancel(DisplayedMetadata row) {
        ParallelLogger.Log($"[INFO] Cancelled update for {row.name}");
        return false;
    }

    private async Task<bool> Download(string url, string serverFileName, string? md5, bool wasPicked, DisplayedMetadata row, string game, string version, CancellationTokenSource cancellationToken) {
        var fileName = Path.GetFileName(serverFileName);
        var filePath = Path.Combine(dataLocation, "Downloads", fileName);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            _progressBox = _dialogService.CreateProgressBox(cancellation);
            await _dialogService.UpdateProgress(_progressBox, 0, $"Downloading {fileName}", "");
            _progressBox.Title = $"{row.name} Update Progress";
            await _dialogService.ShowProgressBox(_progressBox);
            ParallelLogger.Log($"[INFO] Downloading {fileName}");
            using (var stream = new FileStream(filePath, System.IO.FileMode.Create, FileAccess.Write, FileShare.None))
                await client.DownloadAsync(url, stream, fileName, new Progress<DownloadProgress>(ReportUpdateProgress), cancellation.Token, md5);
            ParallelLogger.Log($"[INFO] Finished downloading {fileName}");
            await CloseProgress();
            if (await Task.Run(() => PackageInstaller.Update(filePath, game, row.path, row.id, version, wasPicked, DeleteOldVersions)) is { Length: > 0 } problem)
                await _dialogService.ShowNotification(problem);
            return true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
            return Cancel(row);
        }
        catch (Exception e) {
            await CloseProgress();
            ParallelLogger.Log($"[ERROR] Couldn't update {row.name}: {e.Message}");
            await _dialogService.ShowNotification($"{row.name} couldn't be updated, so your version stays as it is.\n\n{fileName}: {e.Message}");
            return false;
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
