using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AemulusModManager.Utilities;

public enum IrxProblem { None, NeedsNewerLoader, NeedsRebuild, OtherGame, NotBuilt }

public static class IrxCompatibility {
    private const string CoreLibrary = "irxme";
    private const string RamMagic = "RAM1";
    private const string RamSupport = "main RAM";
    private const int RamGameOffset = 8;
    private const int RamGameSize = 24;

    public static IrxProblem Find(string plugin, IrxRelease loader, string gameId) {
        var corePath = Path.Combine(loader.PluginDir, IrxRelease.CoreName);
        if (!File.Exists(corePath) || new IrxModule(corePath).Exports.FirstOrDefault(library => library.Name == CoreLibrary) is not { } core) return IrxProblem.None;

        var data = File.ReadAllBytes(plugin);
        if (Path.GetExtension(plugin).ToLowerInvariant() == ".ram") {
            if (data.Length < RamGameOffset + RamGameSize || Encoding.ASCII.GetString(data, 0, RamMagic.Length) != RamMagic) return IrxProblem.NeedsRebuild;
            if (!File.ReadAllText(corePath, Encoding.Latin1).Contains(RamSupport)) return IrxProblem.NeedsNewerLoader;
            return IsOtherGame(Encoding.ASCII.GetString(data, RamGameOffset, RamGameSize).TrimEnd('\0'), gameId) ? IrxProblem.OtherGame : IrxProblem.None;
        }

        if (new IrxModule(plugin).ImportTables.FirstOrDefault(library => library.Name == CoreLibrary) is not { } wanted) return IrxProblem.None;
        if (IsOtherGame(Regex.Match(Encoding.Latin1.GetString(data), @"IRXME=(\w+)").Groups[1].Value, gameId)) return IrxProblem.OtherGame;
        var (wantedMajor, coreMajor) = (wanted.Version >> 8, core.Version >> 8);
        if (wantedMajor != coreMajor) return wantedMajor > coreMajor ? IrxProblem.NeedsNewerLoader : IrxProblem.NeedsRebuild;
        return wanted.Functions > core.Functions ? IrxProblem.NeedsNewerLoader : IrxProblem.None;
    }

    private static bool IsOtherGame(string builtFor, string gameId) => builtFor != "" && builtFor != gameId;
}
