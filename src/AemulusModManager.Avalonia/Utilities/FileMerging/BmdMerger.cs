using System;
using System.Collections.Generic;
using AemulusModManager.Avalonia.Utilities;
using System.IO;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Utilities.FileMerging;

/// <summary>
/// Cross-platform port of BmdMerger. Uses CLI decompile/recompile for BMD merging
/// instead of in-process AtlusScriptLibrary.
/// </summary>
public static class BmdMerger {
    private static readonly string DataDir = AppPaths.DataDir;

    public static void Merge(List<string> ModList, string game, string? language, MergedScripts merged) {

        var foundBmds = new List<string[]>();
        BuildProgress.Begin(BuildSteps.Messages, ScriptCompiler.MergeWorkOf(ModList, "*.bmd", game));

        foreach (string dir in ModList) {
            string[] bmdFiles = FileManagement.FindFiles(dir, "*.bmd");
            foreach (string file in bmdFiles) {
                string filePath = ScriptCompiler.GetRelativePath(file, dir, game);
                string[]? previousFileArr = foundBmds.FindLast(p => p[0].Equals(filePath, StringComparison.OrdinalIgnoreCase));
                string? previousFile = previousFileArr?[2];

                // Merge bmds if there are two with the same relative path
                if (previousFile != null) {
                    string ogPath = FileManagement.ResolveCase(Path.Combine(DataDir, "Original", game),
                        ScriptCompiler.GetRelativePath(file, dir, game, false));
                    MergeBmds(merged, previousFile, file, ogPath, game, language, Path.GetFileName(dir));
                    BuildProgress.Add(BuildProgress.ScriptWork);
                }
                foundBmds.Add(new[] { filePath, dir, merged.Find(file) });
            }
        }
    }

    private static void MergeBmds(MergedScripts merged, string previousFile, string file, string ogPath, string game, string? language, string modName) {
        if (!File.Exists(ogPath)) {
            ParallelLogger.Log($"[WARNING] Cannot find {ogPath}. Make sure you have unpacked the game's files if merging is needed.");
            return;
        }

        ScriptCompiler.MergeWithPrevious(merged, previousFile, file, ogPath, game, language, modName, path => DecompileAndGetMessages(path, game, language));
    }

    private static Dictionary<string, string>? DecompileAndGetMessages(string bmdPath, string game, string? language) {
        if (!File.Exists(bmdPath)) {
            ParallelLogger.Log($"[ERROR] BMD file not found: {bmdPath}");
            return null;
        }

        // Decompile BMD to MSG
        if (!ScriptCompiler.Decompile(bmdPath, game, language)) {
            ParallelLogger.Log($"[ERROR] Failed to decompile {bmdPath}");
            return null;
        }

        var msgPath = Path.ChangeExtension(bmdPath, ".msg");
        return ScriptCompiler.GetMessages(msgPath, "bmd");
    }
}
