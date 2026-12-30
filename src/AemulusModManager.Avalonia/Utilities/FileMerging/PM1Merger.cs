using System;
using System.Collections.Generic;
using AemulusModManager.Avalonia.Utilities;
using System.IO;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia.Utilities.FileMerging;

/// <summary>
/// Cross-platform port of PM1Merger.
/// </summary>
public static class PM1Merger {
    private static readonly string DataDir = AppPaths.DataDir;

    public static void Merge(List<string> ModList, string game, string? language, MergedScripts merged) {

        var foundFiles = new List<string[]>();
        BuildProgress.Begin(BuildSteps.Messages, ScriptCompiler.MergeWorkOf(ModList, "*.pm1", game));

        foreach (string dir in ModList) {
            string[] pm1Files = FileManagement.FindFiles(dir, "*.pm1");
            foreach (string file in pm1Files) {
                string filePath = ScriptCompiler.GetRelativePath(file, dir, game);
                string[]? previousFileArr = foundFiles.FindLast(p => p[0].Equals(filePath, StringComparison.OrdinalIgnoreCase));
                string? previousFile = previousFileArr?[2];

                // Merge pm1s if there are two with the same relative path
                if (previousFile != null) {
                    string ogPath = FileManagement.ResolveCase(Path.Combine(DataDir, "Original", game),
                        ScriptCompiler.GetRelativePath(file, dir, game, false));
                    MergePm1s(merged, previousFile, file, ogPath, game, language, Path.GetFileName(dir));
                    BuildProgress.Add(BuildProgress.ScriptWork);
                }
                foundFiles.Add(new[] { filePath, dir, merged.Find(file) });
            }
        }
    }

    private static void MergePm1s(MergedScripts merged, string previousFile, string file, string ogPath, string game, string? language, string modName) {
        if (!File.Exists(ogPath)) {
            ParallelLogger.Log($"[WARNING] Cannot find {ogPath}. Make sure you have unpacked the game's files if merging is needed");
            return;
        }

        ScriptCompiler.MergeWithPrevious(merged, previousFile, file, ogPath, game, language, modName, path => GetPm1Messages(path, game));
    }

    private static Dictionary<string, string>? GetPm1Messages(string file, string game) {
        // Decompile the pm1 to a msg using PM1MessageScriptEditor
        ScriptCompiler.RunPm1Editor(file, game);
        string msgFile = Path.ChangeExtension(file, "msg");
        return ScriptCompiler.GetMessages(msgFile, "pm1");
    }
}
