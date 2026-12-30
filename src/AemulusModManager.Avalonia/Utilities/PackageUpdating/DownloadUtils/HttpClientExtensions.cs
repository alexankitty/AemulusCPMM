using AemulusModManager.Utilities.PackageUpdating.DownloadUtils;
using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace AemulusModManager {
    // Taken from https://stackoverflow.com/a/46497896 
    public static class HttpClientExtensions {
        public static async Task DownloadAsync(this HttpClient client, string requestUri, Stream destination, string fileName, IProgress<DownloadProgress>? progress = null, CancellationToken cancellationToken = default, string? md5 = null) {
            // Get the http headers first to examine the content length
            using (var response = await client.GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)) {
                response.EnsureSuccessStatusCode();
                var contentLength = response.Content.Headers.ContentLength;

                using (var download = await response.Content.ReadAsStreamAsync(cancellationToken)) {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

                    // Ignore progress reporting when no progress reporter was 
                    // passed or when the content length is unknown
                    // Convert absolute progress (bytes downloaded) into relative progress (0% - 100%)
                    var relativeProgress = progress == null || !contentLength.HasValue ? null : new Progress<long>(totalBytes => progress.Report(new DownloadProgress((float)totalBytes / contentLength.Value, totalBytes, contentLength.Value, fileName)));
                    // Use extension method to report progress while downloading
                    await download.CopyToAsync(destination, 81920, relativeProgress, cancellationToken, hash);
                    if (!string.IsNullOrEmpty(md5) && !Convert.ToHexString(hash.GetHashAndReset()).Equals(md5, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download is damaged. Please try again");
                    if (contentLength.HasValue) progress?.Report(new DownloadProgress(1, contentLength.Value, contentLength.Value, fileName));
                }
            }
        }
    }

}
