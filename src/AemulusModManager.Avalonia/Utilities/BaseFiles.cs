using System.IO;
using System.Linq;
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

    private static bool HasFiles(string game) => HasFilesIn(Path.Combine(AppPaths.OriginalDir, game), game);

    public static bool HasFilesIn(string folder, string game) => Directory.Exists(folder) && FileManagement.FindFiles(folder, game switch { "Persona 1 (PSP)" => "*.bin", "Persona 5 Strikers" => "*.rdb", _ => "*.bf" }).Length > 0;

    public static bool IsEmpty(string game) => !Directory.Exists(Path.Combine(AppPaths.OriginalDir, game)) || Directory.EnumerateFileSystemEntries(Path.Combine(AppPaths.OriginalDir, game)).All(entry => Path.GetFileName(entry) == MarkerName);

    public static string VariantOf(string game, string? language, string? version) => game switch {
        "Persona 4 Golden" => string.IsNullOrEmpty(language) ? "data_e.cpk" : language,
        "Persona 5 Royal (PS4)" => $"{language ?? "English"} {version ?? ">= 1.02"}",
        _ => "this game",
    };

    public static string FindProblem(string game, string variant) {
        if (!HasFiles(game)) return "Base files not found";
        return ReadMarker(game) switch {
            Unfinished => "Base files are incomplete",
            { } unpacked when unpacked != variant => $"Base files are for {unpacked}, not {variant}",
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
