using System.IO;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class BaseFiles {
    private const string Unfinished = "unfinished";
    public const string MarkerName = "unpacked.txt";

    private static string MarkerOf(string game) => Path.Combine(AppPaths.OriginalDir, game, MarkerName);

    private static string? ReadMarker(string game) => File.Exists(MarkerOf(game)) ? File.ReadAllText(MarkerOf(game)).Trim() : null;

    private static void WriteMarker(string game, string? content) {
        if (content == null) {
            File.Delete(MarkerOf(game));
            return;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(MarkerOf(game))!);
        File.WriteAllText(MarkerOf(game), content);
    }

    private static bool HasFiles(string game) => Directory.Exists(Path.Combine(AppPaths.OriginalDir, game)) && FileManagement.FindFiles(Path.Combine(AppPaths.OriginalDir, game), game == "Persona 1 (PSP)" ? "*.bin" : "*.bf").Length > 0;

    public static string FindProblem(string game, string variant) {
        if (!HasFiles(game)) return "Base files not found";
        return ReadMarker(game) switch {
            Unfinished => "The last unpack of the base files didn't finish",
            { } unpacked when unpacked != variant => $"The base files are for {unpacked}, not {variant}",
            _ => "",
        };
    }

    public static void Remember(string game, string variant) {
        if (ReadMarker(game) == null && HasFiles(game)) WriteMarker(game, variant);
    }

    public static string? Start(string game) {
        var before = ReadMarker(game);
        WriteMarker(game, Unfinished);
        return before;
    }

    public static void Finish(string game, string? content) => WriteMarker(game, content);
}
