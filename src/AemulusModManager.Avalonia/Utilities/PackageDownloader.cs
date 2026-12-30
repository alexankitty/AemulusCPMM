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
using AemulusModManager.Utilities.PackageUpdating;
using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using Avalonia.Threading;
using Newtonsoft.Json;

namespace AemulusModManager.Avalonia;

public class PackageDownloader {
    private string? URL_TO_ARCHIVE;
    private string? URL;
    private string? DL_ID;
    private string? fileName;
    private string dataLocation = Utilities.AppPaths.DataDir;
    private bool cancelled;
    private HttpClient client = new HttpClient();
    private GameBananaAPIV4 response = new GameBananaAPIV4();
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
            string? downloadUrl = null;
            string? downloadFileName = null;
            if (record.Files.Count == 0) {
                await _dialogService.ShowNotification("No Aemulus compatible files found for this mod.", true);
                return;
            }
            else if (record.Files.Count == 1) {
                downloadUrl = record.Files[0].DownloadUrl;
                downloadFileName = record.Files[0].FileName;
            }
            else if (record.Files.Count > 1) {
                var (url, name) = await _dialogService.ShowFileSelector(
                    record.Files.Cast<GameBananaItemFile>().ToList(), record.Title ?? "");
                downloadUrl = url;
                downloadFileName = name;
            }
            if (downloadUrl != null && downloadFileName != null) {
                await DownloadFile(downloadUrl, downloadFileName, new Progress<DownloadProgress>(ReportUpdateProgress),
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token));
                if (!cancelled) {
                    await Task.Run(() => PackageInstaller.Install(Path.Combine(dataLocation, "Downloads", downloadFileName), gameName));
                    var refreshPath = Path.Combine(dataLocation, "refresh.aem");
                    if (File.Exists(refreshPath)) File.Delete(refreshPath);
                    File.WriteAllText(refreshPath, gameName);
                }
            }
        }
    }

    public async Task Download(string line, bool running) {
        if (ParseProtocol(line)) {
            if (await GetData()) {
                var yes = await _dialogService.ShowDownloadConfirm(
                    response.Title ?? "Unknown", response.Owner?.Name, response.Image);
                if (yes) {
                    await DownloadFile(URL_TO_ARCHIVE!, fileName!, new Progress<DownloadProgress>(ReportUpdateProgress),
                        CancellationTokenSource.CreateLinkedTokenSource(cancellationToken.Token));
                    if (cancelled) return;
                    var gameName = response.Game?.Name ?? "";
                    gameName = gameName switch {
                        "Persona 4 Golden PC (32 Bit)" => "Persona 4 Golden",
                        "Persona 3 Portable (PSP)" => "Persona 3 Portable",
                        "Shin Megami Tensei: Persona (PSP)" => "Persona 1 (PSP)",
                        "Persona 5 Royal" => "Persona 5 Royal (PS4)",
                        "Persona Q: Shadow of the Labryinth" => "Persona Q",
                        _ => gameName
                    };
                    await Task.Run(() => PackageInstaller.Install(Path.Combine(dataLocation, "Downloads", fileName!), gameName));
                    var refreshPath = Path.Combine(dataLocation, "refresh.aem");
                    if (File.Exists(refreshPath)) File.Delete(refreshPath);
                    File.WriteAllText(refreshPath, gameName);
                }
            }
        }
    }

    private async Task<bool> GetData() {
        try {
            string responseString = await client.GetStringAsync(URL);
            response = JsonConvert.DeserializeObject<GameBananaAPIV4>(responseString) ?? new GameBananaAPIV4();
            fileName = (response.Files ?? new()).Where(x => x.ID == DL_ID).ToArray()[0].FileName;
            return true;
        }
        catch (Exception e) {
            await _dialogService.ShowNotification($"Error while fetching data: {e.Message}", true);
            return false;
        }
    }

    private void ReportUpdateProgress(DownloadProgress progress) {
        if (_progressBox == null) return;
        _ = _dialogService.UpdateProgress(_progressBox, progress.Percentage,
            $"Downloading {progress.FileName}...",
            $"{Math.Round(progress.Percentage * 100, 2)}% " +
            $"({AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.DownloadedBytes)} of {AemulusModManager.Utilities.PackageUpdating.StringConverters.FormatSize(progress.TotalBytes)})");
    }

    private bool ParseProtocol(string line) {
        try {
            line = line.Replace("aemulus:", "");
            string[] data = line.Split(',');
            URL_TO_ARCHIVE = data[0];
            var match = Regex.Match(URL_TO_ARCHIVE, @"\d*$");
            DL_ID = match.Value;
            string MOD_TYPE = data[1];
            string MOD_ID = data[2];
            URL = $"https://gamebanana.com/apiv6/{MOD_TYPE}/{MOD_ID}?_csvProperties=_sName,_aGame,_sProfileUrl,_aPreviewMedia,_sDescription,_aSubmitter,_aCategory,_aSuperCategory,_aFiles,_tsDateUpdated,_aAlternateFileSources,_bHasUpdates,_aLatestUpdates";
            return true;
        }
        catch (Exception e) {
            _ = _dialogService.ShowNotification($"Error while parsing {line}: {e.Message}", true);
            return false;
        }
    }

    private async Task DownloadFile(string uri, string downloadFileName, Progress<DownloadProgress> progress, CancellationTokenSource cts) {
        cancelled = false;
        try {
            var downloadsDir = Path.Combine(dataLocation, "Downloads");
            Directory.CreateDirectory(downloadsDir);
            var filePath = Path.Combine(downloadsDir, downloadFileName);
            if (File.Exists(filePath)) {
                try { File.Delete(filePath); }
                catch (Exception e) {
                    await _dialogService.ShowNotification($"Couldn't delete existing {filePath} ({e.Message})", true);
                    return;
                }
            }
            _progressBox = _dialogService.CreateProgressBox(cts);
            await _dialogService.UpdateProgress(_progressBox, 0, "", $"Downloading {downloadFileName}");
            _progressBox.Title = "Update Progress";
            await _dialogService.ShowProgressBox(_progressBox);
            using (var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None)) {
                await client.DownloadAsync(uri, fs, downloadFileName, progress, cts.Token);
            }
            await _dialogService.CloseProgressBox(_progressBox);
        }
        catch (OperationCanceledException) {
            var filePath = Path.Combine(dataLocation, "Downloads", downloadFileName);
            if (File.Exists(filePath)) File.Delete(filePath);
            if (_progressBox != null) {
                await _dialogService.CloseProgressBox(_progressBox);
                cancelled = true;
            }
        }
        catch (Exception e) {
            if (_progressBox != null) {
                await _dialogService.CloseProgressBox(_progressBox);
                cancelled = true;
            }
            await _dialogService.ShowNotification($"Error whilst downloading {downloadFileName}: {e.Message}", true);
        }
    }
}
