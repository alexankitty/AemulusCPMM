using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Avalonia.Views;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.PackageUpdating;
using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using Avalonia.Threading;
using Newtonsoft.Json;

namespace AemulusModManager.Avalonia;

public class PackageDownloader {
    private string dataLocation = Utilities.AppPaths.DataDir;
    private HttpClient client = new HttpClient();
    private readonly SemaphoreSlim _installing = new(1);
    private CancellationTokenSource cancellationToken = new CancellationTokenSource();
    private UpdateProgressBox? _progressBox;
    private readonly DialogService _dialogService;


    public PackageDownloader(DialogService dialogService) {
        _dialogService = dialogService;
        App.Ipc?.RegisterMessageHandler(DownloadTaskIPC);
    }

    public async Task DownloadTaskIPC(string line) {
        Dispatcher.UIThread.Post(async () => await Download(line, true));
    }

    public async Task BrowserDownload(GameBananaRecord record, string gameName) {
        var yes = await _dialogService.ShowDownloadConfirm(record);
        if (yes) {
            GameBananaItemFile? file = null;
            if (record.Files.Count == 0) {
                await _dialogService.ShowNotification("No Aemulus compatible files found for this mod.", true);
                return;
            }
            else if (record.Files.Count == 1) {
                file = record.Files[0];
            }
            else if (record.Files.Count > 1) {
                var (url, _) = await _dialogService.ShowFileSelector(
                    record.Files.Cast<GameBananaItemFile>().ToList(), record.Title ?? "");
                file = record.Files.FirstOrDefault(entry => url != null && entry.DownloadUrl == url);
            }
            if (file is { DownloadUrl: { } downloadUrl, FileName: { } downloadFileName }) {
                await Install(downloadUrl, downloadFileName, gameName, file.Md5);
            }
        }
    }

    public async Task Download(string line, bool running) {
        var link = Regex.Match(Uri.UnescapeDataString(line), @"^aemulus:[^,]*?(\d+),([A-Za-z]+),(\d+)");
        if (!link.Success) {
            await _dialogService.ShowNotification($"Invalid 1-Click link: {line}", true, "Download Failed");
            return;
        }
        if (await GetData(link.Groups[2].Value, link.Groups[3].Value) is not { } mod) return;
        if (mod.Files?.FirstOrDefault(x => x.ID == link.Groups[1].Value) is not { DownloadUrl: { } url, FileName: { } fileName } file) {
            await _dialogService.ShowNotification($"{mod.Title} file no longer exists.", true, "Download Failed");
            return;
        }
        if (!await _dialogService.ShowDownloadConfirm(mod.Title ?? "Unknown", mod.Owner?.Name, mod.Image)) return;
        if (MainWindow.GameNameOf(mod.Game?.ID) is not { } gameName) {
            await _dialogService.ShowNotification($"{mod.Game?.Name} isn't supported.", true, "Download Failed");
            return;
        }
        await Install(url, fileName, gameName, file.Md5);
    }

    private async Task<GameBananaAPIV4?> GetData(string modType, string modId) {
        try {
            return JsonConvert.DeserializeObject<GameBananaAPIV4>(await client.GetStringAsync($"https://gamebanana.com/apiv6/{modType}/{modId}?_csvProperties=_sName,_aGame,_sProfileUrl,_aPreviewMedia,_sDescription,_aSubmitter,_aCategory,_aSuperCategory,_aFiles,_tsDateUpdated,_aAlternateFileSources,_bHasUpdates,_aLatestUpdates"));
        }
        catch (Exception e) {
            await _dialogService.ShowNotification($"Error while fetching data: {e.Message}", true);
            return null;
        }
    }

    private void ReportUpdateProgress(DownloadProgress progress) {
        if (_progressBox == null) return;
        _ = _dialogService.UpdateProgress(_progressBox, progress.Percentage,
            $"Downloading {progress.FileName}...",
            $"{Math.Round(progress.Percentage * 100, 2)}% " +
            $"({AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.DownloadedBytes)} of {AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.TotalBytes)})");
    }

    private async Task<bool> DownloadFile(string uri, string filePath, Progress<DownloadProgress> progress, CancellationTokenSource cts, string? md5) {
        var downloadFileName = Path.GetFileName(filePath);
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            _progressBox = _dialogService.CreateProgressBox(cts);
            await _dialogService.UpdateProgress(_progressBox, 0, "", $"Downloading {downloadFileName}");
            _progressBox.Title = "Update Progress";
            await _dialogService.ShowProgressBox(_progressBox);
            using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                await client.DownloadAsync(uri, fs, downloadFileName, progress, cts.Token, md5);
            }
            await CloseProgress();
            return true;
        }
        catch (Exception e) {
            await CloseProgress();
            if (File.Exists(filePath)) File.Delete(filePath);
            if (e is not OperationCanceledException || !cts.IsCancellationRequested)
                await _dialogService.ShowNotification($"Error whilst downloading {downloadFileName}: {e.Message}", true);
            return false;
        }
    }

    private async Task CloseProgress() {
        if (_progressBox == null) return;
        await _dialogService.CloseProgressBox(_progressBox);
        _progressBox = null;
    }

    private async Task Install(string uri, string downloadFileName, string gameName, string? md5) {
        await _installing.WaitAsync();
        try {
            var filePath = Path.Combine(dataLocation, "Downloads", Path.GetFileName(downloadFileName));
            if (!await DownloadFile(uri, filePath, new Progress<DownloadProgress>(ReportUpdateProgress), CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token), md5)) return;
            await Task.Run(() => PackageInstaller.Install(filePath, gameName));
            var refreshPath = Path.Combine(dataLocation, "refresh.aem");
            if (File.Exists(refreshPath)) File.Delete(refreshPath);
            File.WriteAllText(refreshPath, gameName);
        }
        catch (Exception e) {
            ParallelLogger.Log($"[ERROR] {downloadFileName} couldn't be installed: {e.Message}");
            await _dialogService.ShowNotification($"{downloadFileName} couldn't be installed. Check log for details", true, "Download Failed");
        }
        finally {
            _installing.Release();
        }
    }
}
