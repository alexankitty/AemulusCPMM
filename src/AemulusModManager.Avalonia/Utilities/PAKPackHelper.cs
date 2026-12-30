using System.Collections.Generic;
using System.IO;
using AemulusModManager.Utilities;

namespace AemulusModManager;

/// <summary>
/// Cross-platform wrapper for PAKPack operations.
/// </summary>
public static class PAKPackHelper {
    public static bool IsAvailable() => File.Exists(ExternalTools.PAKPack);

    public static void PAKPackCMD(string args) => ExternalTools.Run(ExternalTools.PAKPack, args);

    public static List<string> GetFileContents(string path) {
        var contents = new List<string>();
        ExternalTools.Run(ExternalTools.PAKPack, new[] { "list", path }, line => {
            if (!line.Contains(' '))
                contents.Add(line);
        });
        return contents;
    }
}
