using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AemulusModManager.Utilities;

public static class RemoteFiles {
    public static bool IsUrl(string name) => !Path.IsPathRooted(name) && Uri.TryCreate(name, UriKind.Absolute, out var uri) && !uri.IsFile;

    public static bool IsWebLink(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

    public static string NameOf(string url) => Path.GetFileName(Uri.UnescapeDataString(new Uri(url).AbsolutePath).TrimEnd('/'));

    public static async Task<string> Fetch(string url, string folder, CancellationToken cancellation) {
        Directory.CreateDirectory(folder);
        var error = "";
        foreach (var (tool, args) in new[] { (ExternalTools.FindInPath("kioclient", "kioclient6", "kioclient5"), new[] { "copy", url, folder }), (ExternalTools.FindInPath("gio"), ["copy", url, folder]) }) {
            if (tool == null) continue;
            using var process = Process.Start(new ProcessStartInfo(tool, args) { RedirectStandardError = true, UseShellExecute = false })!;
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try {
                await process.WaitForExitAsync(cancellation);
            }
            catch (OperationCanceledException) {
                process.Kill(true);
                throw;
            }
            if (process.ExitCode == 0 && Directory.EnumerateFileSystemEntries(folder).FirstOrDefault() is { } path) return path;
            if (error == "") error = (await errors).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault()?.Replace($"{Path.GetFileName(tool)}: ", "") ?? $"{Path.GetFileName(tool)} failed";
        }
        throw new IOException(error == "" ? "Aemulus needs KDE's kioclient or GNOME's gio for that" : error);
    }
}
