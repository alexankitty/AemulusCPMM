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

public record ModFile(string Url, string Name, string? Md5 = null, bool WasPicked = false);

public class PackageUpdater {
    private readonly HttpClient client;
    private readonly GitHubClient gitHubClient;
    private readonly DialogService _dialogService;
    private UpdateProgressBox? _progressBox;
    private string dataLocation;

    public bool DeleteOldVersions { get; init; }
    public bool ShowNotes { get; init; } = true;
    public bool IsConfirmed { get; init; }
    public bool HasAnswered { get; private set; }
    public bool HasNoFile { get; private set; }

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
            ParallelLogger.Log($"[INFO] Can't check {row.name} for updates ({(string.IsNullOrEmpty(row.link) ? "no link" : "unsupported link")})");
        foreach (var type in links.Where(entry => entry.Site == "GameBanana" && entry.Link.Id != "").GroupBy(entry => entry.Link.Type)) {
            try {
                var items = await FetchGameBananaItems(type.Key, type.Select(entry => entry.Link.Id).Distinct());
                foreach (var (row, _, link) in type) {
                    if (!items.TryGetValue(link.Id, out var item))
                        ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates (not on GameBanana)");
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
                using var response = await client.GetAsync($"https://gamebanana.com/apiv6/{type}/Multi?_csvProperties=_idRow,_bIsTrashed,_bIsPrivate,_bIsObsolete,_sObsolescenceNotice,_aModManagerIntegrations,_sName,_bHasUpdates,_aLatestUpdates,_aFiles,_aAlternateFileSources&_csvRowIds={string.Join(',', wanted)}");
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
            ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates (page removed or private)");
            return false;
        }
        var notes = UpdateNotes.Convert(item.Updates);
        var problem = "";
        async Task LoadNotes() {
            try {
                notes = await UpdateNotes.FromGameBanana(client, link.Type, link.Id, VersionOf(row, game), cancellationToken.Token);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested) {
                problem = "\n\nSome older notes are missing.";
                ParallelLogger.Log($"[WARNING] Couldn't load all update notes of {row.name} ({e.Message})");
            }
        }
        if (notes.Count > 0 && UpdateNotes.NewestVersion(notes) == "") await LoadNotes();
        if (!IsOffered(row, game, UpdateNotes.NewestVersion(notes), isChosen)) return false;
        if (ShowNotes && problem == "") await LoadNotes();

        var version = UpdateNotes.NewestVersion(notes);
        if (!await Confirm(row, game, version, notes, $"{(item.IsObsolete == true ? $"\n\n{(GameBananaRecord.ConvertHtmlToText(item.ObsolescenceNotice ?? "") is { Length: > 0 } notice ? notice : "This mod is obsolete.")}" : "")}{problem}")) return false;

        var files = FilesOf(item);
        if (files.Count == 0) return await OfferPage($"{row.name} {version}", row.link, "Manual Update");
        return await Pick(files, row.name, row.link, item.AlternateFileSources?.Count > 0) is { } file ? await Update(file, row, game, version, cancellationToken) : Cancel(row.name);
    }

    private async Task<bool> OfferGitHubUpdate(DisplayedMetadata row, string game, bool isChosen, CancellationTokenSource cancellationToken) {
        if (Regex.Match(CreateUri(row.link)?.AbsolutePath ?? "", "^/([^/]+)/([^/]+)") is not { Success: true } link) {
            ParallelLogger.Log($"[WARNING] Couldn't check {row.name} for updates (not a repository)");
            return false;
        }
        var (owner, repository) = (link.Groups[1].Value, link.Groups[2].Value);
        var release = await gitHubClient.Repository.Release.GetLatest(owner, repository);
        var version = PackageVersion.Find(release.TagName) ?? "";
        if (!IsOffered(row, game, version, isChosen)) return false;
        var notes = ShowNotes ? await UpdateNotes.FromGitHub(gitHubClient, owner, repository, VersionOf(row, game)) : [];
        if (!await Confirm(row, game, version, notes, "")) return false;

        if (release.Assets.Count == 0) return await OfferPage($"{row.name} {version}", row.link, "Manual Update");
        return await Pick(release.Assets, row.name, row.link) is { } file ? await Update(file, row, game, version, cancellationToken) : Cancel(row.name);
    }

    private static List<GameBananaItemFile> FilesOf(GameBananaAPIV4 item) => (item.Files ?? []).Where(file => file.ID != null && file.DownloadUrl != null && file.FileName != null && item.ModManagerIntegrations?.ContainsKey(file.ID) == true).ToList();

    private async Task<ModFile?> Pick(List<GameBananaItemFile> files, string name, string page, bool hasOtherSources) {
        var url = files[0].DownloadUrl;
        var isAsked = files.Count > 1 || hasOtherSources;
        if (isAsked) (url, _) = await _dialogService.ShowFileSelector(files, name, page, hasOtherSources);
        HasNoFile = url == page;
        return files.Find(file => file.DownloadUrl == url) is { } chosen ? new ModFile(chosen.DownloadUrl!, chosen.FileName!, chosen.Md5, isAsked) : null;
    }

    private async Task<ModFile?> Pick(IReadOnlyList<ReleaseAsset> assets, string name, string page) {
        var url = assets[0].BrowserDownloadUrl;
        if (assets.Count > 1) (url, _) = await _dialogService.ShowFileSelector(assets, name, page);
        HasNoFile = url == page;
        return assets.FirstOrDefault(asset => asset.BrowserDownloadUrl == url) is { } chosen ? new ModFile(chosen.BrowserDownloadUrl, chosen.Name, WasPicked: assets.Count > 1) : null;
    }

    public async Task<List<InstalledPackage>> Install(string link, string name, string game, CancellationTokenSource cancellationToken) {
        const string title = "Missing Mods";
        ParallelLogger.Log($"[INFO] Looking for {name} at {link}");
        try {
            List<GameBananaItemFile> files = [];
            var hasOtherSources = false;
            IReadOnlyList<ReleaseAsset> assets = [];
            if (Converters.UrlConverter.ConvertUrl(link) == "GitHub") {
                if (Regex.Match(CreateUri(link)?.AbsolutePath ?? "", "^/([^/]+)/([^/]+)") is { Success: true } repository)
                    assets = await FindAssets(repository.Groups[1].Value, repository.Groups[2].Value);
            }
            else if (ReadGameBananaLink(link) is { Id: not "" } page && (await FetchGameBananaItems(page.Type, [page.Id])).TryGetValue(page.Id, out var item) && item.IsTrashed != true && item.IsPrivate != true)
                (files, hasOtherSources) = (FilesOf(item), item.AlternateFileSources?.Count > 0);
            if (files.Count + assets.Count > 0) {
                if (await (files.Count > 0 ? Pick(files, name, link, hasOtherSources) : Pick(assets, name, link)) is not { } file) {
                    ParallelLogger.Log($"[INFO] {(HasNoFile ? "Opened the page of" : "Cancelled")} {name}");
                    return [];
                }
                if (await Fetch(file, name, $"Installing {name}", title, "installed", path => PackageInstaller.Install(path, game), cancellationToken) is not { } installed) return [];
                if (installed.Count > 0) return installed;
            }
            await OfferPage(name, link, title);
        }
        catch (Exception e) {
            await ShowFailure(name, title, "installed", e);
        }
        return [];
    }

    private async Task<IReadOnlyList<ReleaseAsset>> FindAssets(string owner, string repository) {
        try {
            return (await gitHubClient.Repository.Release.GetLatest(owner, repository)).Assets;
        }
        catch (NotFoundException) {
            return [];
        }
    }

    private static string VersionOf(DisplayedMetadata row, string game) => PackageInstaller.InstalledVersion(game, row.path) is { Length: > 0 } version ? version : row.version ?? "";

    private static bool IsOffered(DisplayedMetadata row, string game, string version, bool isChosen) {
        var installed = VersionOf(row, game);
        var isUnknown = PackageVersion.Find(installed) == null;
        var skipped = isChosen ? "" : row.skippedVersion ?? "";
        if (version == "")
            ParallelLogger.Log($"[INFO] {row.name} has no version on its page");
        else if (!isUnknown && !PackageVersion.IsNewer(version, installed))
            ParallelLogger.Log($"[INFO] {row.name} is up to date ({installed})");
        else if (skipped == "all" || skipped != "" && !PackageVersion.IsNewer(version, skipped))
            ParallelLogger.Log($"[INFO] {row.name} {version} is skipped");
        else if (isUnknown && !isChosen)
            ParallelLogger.Log($"[INFO] {row.name} has no version. Newest: {version}");
        else {
            ParallelLogger.Log($"[INFO] An update is available for {row.name} ({version})");
            return true;
        }
        return false;
    }

    private async Task<bool> Confirm(DisplayedMetadata row, string game, string version, List<UpdateNote> notes, string remark) {
        if (IsConfirmed) return true;
        var installed = VersionOf(row, game);
        var isUnknown = PackageVersion.Find(installed) == null;
        var question = isUnknown ? $"Update {row.name} to {version}? Your version is unknown." : $"Update {row.name} from {installed} to {version}?";
        var answer = await _dialogService.ShowChangelog(row.name, question + remark, ShowNotes ? UpdateNotes.Since(notes, installed) : []);
        if (answer == UpdateAnswer.Yes) return true;
        if (answer == UpdateAnswer.Skip) PackageInstaller.SetElement(game, row.path, "skippedVersion", version);
        return Cancel(row.name);
    }

    private async Task<bool> OfferPage(string name, string link, string title) {
        HasAnswered = HasNoFile = true;
        ParallelLogger.Log($"[INFO] {name} has no installable file");
        if (await _dialogService.ShowNotification($"{name} has no installable file.\n\nOpen its page?", false, title))
            Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
        return false;
    }

    private bool Cancel(string name) {
        HasAnswered = true;
        ParallelLogger.Log($"[INFO] Cancelled update for {name}");
        return false;
    }

    private async Task ShowFailure(string name, string title, string action, Exception e) {
        HasAnswered = true;
        ParallelLogger.Log($"[ERROR] {name} couldn't be {action}: {e.Message}");
        await _dialogService.ShowNotification($"{name} couldn't be {action}. Check log for details", true, title);
    }

    private async Task<bool> Update(ModFile file, DisplayedMetadata row, string game, string version, CancellationTokenSource cancellationToken) {
        const string title = "Mod Update";
        if (await Fetch(file, row.name, $"{row.name} Update Progress", title, "updated", path => PackageInstaller.Update(path, game, row.path, row.id, version, file.WasPicked, DeleteOldVersions), cancellationToken) is not { } problem) return false;
        if (problem != "") await _dialogService.ShowNotification(problem, true, title);
        return true;
    }

    private async Task<T?> Fetch<T>(ModFile file, string name, string progressTitle, string title, string action, Func<string, T> install, CancellationTokenSource cancellationToken) where T : class {
        var fileName = Path.GetFileName(file.Name);
        var filePath = Path.Combine(dataLocation, "Downloads", fileName);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            _progressBox = _dialogService.CreateProgressBox(cancellation);
            await _dialogService.UpdateProgress(_progressBox, 0, $"Downloading {fileName}", "");
            _progressBox.Title = progressTitle;
            await _dialogService.ShowProgressBox(_progressBox);
            ParallelLogger.Log($"[INFO] Downloading {fileName}");
            using (var stream = new FileStream(filePath, System.IO.FileMode.Create, FileAccess.Write, FileShare.None))
                await client.DownloadAsync(file.Url, stream, fileName, new Progress<DownloadProgress>(ReportUpdateProgress), cancellation.Token, file.Md5);
            ParallelLogger.Log($"[INFO] Finished downloading {fileName}");
            await CloseProgress();
            return await Task.Run(() => install(filePath));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
            HasAnswered = true;
            ParallelLogger.Log($"[INFO] Cancelled {name}");
            return null;
        }
        catch (Exception e) {
            await CloseProgress();
            await ShowFailure(name, title, action, e);
            return null;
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
