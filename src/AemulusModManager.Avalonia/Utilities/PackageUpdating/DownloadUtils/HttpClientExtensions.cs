using AemulusModManager.Utilities;
using AemulusModManager.Utilities.PackageUpdating;
using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AemulusModManager {
    // Taken from https://stackoverflow.com/a/46497896 
    public static class HttpClientExtensions {
        private const int MaxFailures = 6;

        public static async Task DownloadAsync(this HttpClient client, string requestUri, FileStream destination, string fileName, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default, string? md5 = null) {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
            long? contentLength = null;
            RangeConditionHeaderValue? sameFile = null;
            var canResume = false;
            long furthest = 0;
            for (var failures = 0; ;) {
                try {
                    using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                    if (canResume && destination.Position > 0) {
                        request.Headers.Range = new RangeHeaderValue(destination.Position, null);
                        if (string.IsNullOrEmpty(md5)) request.Headers.IfRange = sameFile;
                    }
                    // Get the http headers first to examine the content length
                    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    response.EnsureSuccessStatusCode();
                    var isResumed = response.StatusCode == HttpStatusCode.PartialContent;
                    if (isResumed && (response.Content.Headers.ContentRange is not { } range || range.From != destination.Position || range.Length != contentLength)) throw new InvalidDataException("file changed during the download");
                    if (!isResumed) {
                        destination.SetLength(0);
                        hash.GetHashAndReset();
                        contentLength = response.Content.Headers.ContentLength;
                        sameFile = response.Headers.ETag is { IsWeak: false } tag ? new RangeConditionHeaderValue(tag) : response.Content.Headers.LastModified is { } modified ? new RangeConditionHeaderValue(modified) : null;
                        canResume = contentLength.HasValue && (!string.IsNullOrEmpty(md5) || sameFile != null);
                    }

                    using var download = await response.Content.ReadAsStreamAsync(cancellationToken);
                    // Ignore progress reporting when no progress reporter was 
                    // passed or when the content length is unknown
                    // Convert absolute progress (bytes downloaded) into relative progress (0% - 100%)
                    var start = destination.Position;
                    var relativeProgress = progress == null || !contentLength.HasValue ? null : new Progress<long>(newBytes => progress.Report(new DownloadProgress((float)(start + newBytes) / contentLength.Value, start + newBytes, contentLength.Value, fileName)));
                    // Use extension method to report progress while downloading
                    await download.CopyToAsync(destination, 81920, relativeProgress, cancellationToken, hash);
                    if (!string.IsNullOrEmpty(md5) && !Convert.ToHexString(hash.GetHashAndReset()).Equals(md5, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("damaged download");
                    if (contentLength.HasValue) progress?.Report(new DownloadProgress(1, contentLength.Value, contentLength.Value, fileName));
                    return;
                }
                catch (Exception e) when (IsConnectionProblem(e, cancellationToken) && Math.Max(furthest, destination.Position) > 0) {
                    failures = destination.Position > furthest ? 1 : failures + 1;
                    furthest = Math.Max(furthest, destination.Position);
                    if (failures > MaxFailures) throw;
                    ParallelLogger.Log($"[WARNING] {fileName} stopped at {StringConverters.FormatSize(destination.Position)} ({e.Message}), {(canResume ? "resuming" : "restarting")}");
                    await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, 1 << failures)), cancellationToken);
                }
            }
        }

        private static bool IsConnectionProblem(Exception e, CancellationToken cancellationToken) => e is ConnectionLostException || e is OperationCanceledException && !cancellationToken.IsCancellationRequested || e is HttpRequestException { StatusCode: null or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError };
    }

}
