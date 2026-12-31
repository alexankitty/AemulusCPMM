using System;
using System.Diagnostics;

namespace AemulusModManager.Utilities;

public static class WebPage {
    public static void Open(string? link) {
        var url = link?.Contains("://") == false ? $"https://{link}" : link;
        if (!RemoteFiles.IsWebLink(url ?? "")) return;
        try {
            Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true });
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Couldn't open {url}: {ex.Message}");
        }
    }
}
