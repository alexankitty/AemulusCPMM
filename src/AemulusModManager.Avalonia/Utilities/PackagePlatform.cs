using System;
using System.Linq;

namespace AemulusModManager.Utilities;

public static class PackagePlatform {
    private const string Pcsx2 = "pcsx2";
    private const string Ps2 = "ps2";

    public static readonly string?[] Choices = [null, Pcsx2, Ps2];

    public static int IndexOf(string? platform) => RunsOn(platform, Pcsx2) == RunsOn(platform, Ps2) ? 0 : RunsOn(platform, Pcsx2) ? 1 : 2;

    public static string FindProblem(string? platform, bool isConsole) => RunsOn(platform, isConsole ? Ps2 : Pcsx2) ? "" : isConsole ? "PCSX2 Only" : "PS2 Only";

    public static bool IsConsoleOnly(string? platform) => !RunsOn(platform, Pcsx2);

    private static bool RunsOn(string? platform, string name) {
        var names = (platform ?? "").ToLowerInvariant().Split(',', StringSplitOptions.TrimEntries);
        return names.Contains(name) || !names.Any(other => other is Pcsx2 or Ps2);
    }
}
