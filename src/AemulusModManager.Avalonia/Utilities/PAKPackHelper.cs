using System.Collections.Generic;
using System.IO;
using AemulusModManager.Utilities;

namespace AemulusModManager;

/// <summary>
/// Cross-platform wrapper for PAKPack operations.
/// </summary>
public static class PAKPackHelper {
    public static bool IsAvailable() => File.Exists(ExternalTools.PAKPack);

    public static void Unpack(string archive, string? outputDir = null) => ExternalTools.Run(ExternalTools.PAKPack, outputDir == null ? new[] { "unpack", archive } : new[] { "unpack", archive, outputDir });

    public static void Replace(string archive, string entry, string file) {
        var output = $"{archive}.aemtmp";
        if (ExternalTools.Run(ExternalTools.PAKPack, new[] { "replace", archive, entry, file, output }) == 0 && File.Exists(output))
            File.Move(output, archive, true);
        else {
            ParallelLogger.Log($"[ERROR] Couldn't replace {entry} in {archive}");
            File.Delete(output);
        }
    }

    public static List<string> GetFileContents(string path) {
        var contents = new List<string>();
        ExternalTools.Run(ExternalTools.PAKPack, new[] { "list", path }, line => {
            if (!line.Contains(' '))
                contents.Add(line);
        });
        return contents;
    }
}
