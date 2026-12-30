using System.Collections.Generic;
using AemulusModManager.Avalonia.Utilities;
using System;
using System.IO;
using System.Linq;
using AemulusModManager.Utilities;
using System.Text;
using System.Text.RegularExpressions;

namespace AemulusModManager.Avalonia.Utilities.FileMerging;

/// <summary>
/// Cross-platform port of FlowMerger. Compiles .flow files to .bf using AtlusScriptCompiler CLI.
/// Each package's scripts are compiled in a copy (MergedScripts), so nothing in the package changes.
/// BinMerger.Unpack later copies the result to the output folder (Restart wipes output between FlowMerger and Unpack).
/// </summary>
public static class FlowMerger {
    private static readonly string DataDir = AppPaths.DataDir;

    private static readonly Regex ImportPattern = new(@"(\bimport\s*\(\s*"")([^""]+)(""\s*\))");

    public static long WorkOf(List<string> ModList) => ModList.Sum(dir => FileManagement.FindFiles(dir, "*.flow").Length) * BuildProgress.ScriptWork;

    public static void Merge(List<string> ModList, string game, string? language, MergedScripts merged) {

        var compiledFiles = new List<string[]>();
        BuildProgress.Begin(BuildSteps.Scripts, WorkOf(ModList));
        long finished = 0;

        foreach (string dir in ModList) {
            Regex pattern = new Regex(@"^.*\.(flow|bf)$", RegexOptions.IgnoreCase);
            var flowFiles = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                    .Where(s => pattern.IsMatch(s)).ToList();

            if (!flowFiles.Any(s => Path.GetExtension(s).Equals(".flow", StringComparison.OrdinalIgnoreCase))) {
                compiledFiles.AddRange(flowFiles.Select(bf => new[] { ScriptCompiler.GetRelativePath(bf, dir, game), dir, bf }));
                continue;
            }

            var copyDir = merged.AddFolder();
            foreach (var file in flowFiles.Concat(FileManagement.FindFiles(dir, "*.msg")))
                MergedScripts.CopyFile(file, Path.Combine(copyDir, Path.GetRelativePath(dir, file)));

            string[] aemIgnore = FileManagement.ReadIgnoreList(dir);

            HashSet<string> importedFiles = new HashSet<string>();

            foreach (string file in flowFiles) {
                if (Path.GetExtension(file).Equals(".bf", StringComparison.OrdinalIgnoreCase))
                    continue; // Skip bf files in import search
                importedFiles.UnionWith(GetImportedFiles(file));
            }

            foreach (string file in flowFiles) {
                BuildProgress.Reach(finished);
                if (Path.GetExtension(file).Equals(".flow", StringComparison.OrdinalIgnoreCase)) finished += BuildProgress.ScriptWork;
                if (importedFiles.Contains(file)) {
                    ParallelLogger.Log($"[DEBUG] Skipping {file} since it's imported by another flow file.");
                    continue;
                }

                ParallelLogger.Log($"[INFO] Processing {file}...");

                string bf = Path.ChangeExtension(file, "bf");
                string filename = Path.GetFileNameWithoutExtension(file);
                string dirname = Path.GetDirectoryName(file) ?? "";
                string filePath = ScriptCompiler.GetRelativePath(bf, dir, game);

                // If the current file is a bf check if it has a corresponding flow
                if (file.Equals(bf, StringComparison.OrdinalIgnoreCase)) {

                    if (File.Exists(FileManagement.ResolveCase(dirname, $"{filename}.flow")))
                        continue; // Skip bf if flow exists (flow will be compiled)
                    // Standalone bf - add as base, BinMerger.Unpack will copy it to output
                    compiledFiles.Add([filePath, dir, file]);
                    continue;
                }

                if (aemIgnore.Any(file.Contains))
                    continue;

                string[]? previousFileArr = compiledFiles.FindLast(p => p[0].Equals(filePath, StringComparison.OrdinalIgnoreCase));
                string? previousFile = previousFileArr?[2];

                // Get the path of the file in original
                string ogPath = FileManagement.ResolveCase(Path.Combine(DataDir, "Original", game),
                    ScriptCompiler.GetRelativePath(bf, dir, game, false));
                string ownBf = FileManagement.ResolveCase(dirname, filename + Path.GetExtension(ogPath));
                string newBf = Path.Combine(copyDir, Path.GetRelativePath(dir, ownBf));

                // Copy a previously compiled bf so it can be merged with this flow
                string baseBf = previousFile ?? ogPath;
                if (!File.Exists(baseBf)) {
                    ParallelLogger.Log($"[INFO] Cannot find {baseBf}. Make sure you have unpacked the game's files if merging is needed.");
                    if (File.Exists(ownBf))
                        compiledFiles.Add([filePath, dir, ownBf]);
                    continue;
                }
                if (baseBf != newBf)
                    MergedScripts.CopyFile(baseBf, newBf);

                var flowCopy = Path.Combine(copyDir, Path.GetRelativePath(dir, file));
                FixImports(flowCopy, new HashSet<string>());
                if (!ScriptCompiler.Compile(flowCopy, newBf, game, language, Path.GetFileName(dir))) {
                    File.Delete(newBf);
                    if (!File.Exists(ownBf))
                        continue;
                    MergedScripts.CopyFile(ownBf, newBf);
                    compiledFiles.Add([filePath, dir, ownBf]);
                    if (new[] { ogPath, baseBf }.Where(File.Exists).Any(other => File.ReadAllBytes(ownBf).AsSpan().SequenceEqual(File.ReadAllBytes(other))))
                        ParallelLogger.Log($"[WARNING] {ownBf} is the same as the game's or another package's");
                    continue;
                }

                compiledFiles.Add([filePath, dir, newBf]);
                merged.Add(ownBf, newBf);
            }
        }
    }

    private static void FixImports(string flowPath, HashSet<string> visited) {
        if (!visited.Add(flowPath)) return;
        var folder = Path.GetDirectoryName(flowPath)!;
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(flowPath));
        var fixedText = ImportPattern.Replace(text, match => {
            var target = Path.GetFullPath(FileManagement.ResolveCase(folder, match.Groups[2].Value));
            if (!File.Exists(target)) return match.Value;
            if (Path.GetExtension(target).Equals(".flow", StringComparison.OrdinalIgnoreCase)) FixImports(target, visited);
            return match.Groups[1].Value + Path.GetRelativePath(folder, target).Replace('\\', '/') + match.Groups[3].Value;
        });
        if (fixedText != text) File.WriteAllBytes(flowPath, Encoding.Latin1.GetBytes(fixedText));
    }

    public static HashSet<string> GetImportedFiles(string flowPath) {
        var directory = Path.GetDirectoryName(flowPath) ?? "";
        HashSet<string> importedFiles = new HashSet<string>();
        if (!File.Exists(flowPath)) {
            ParallelLogger.Log($"[ERROR] Flow file not found: {flowPath}");
            return importedFiles;
        }
        Regex importPattern = new Regex(@"(?:\s*import*'|"")([^""'()]+.flow)");
        foreach (string line in File.ReadLines(flowPath)) {
            Match match = importPattern.Match(line);
            if (match.Success) {
                importedFiles.Add(Path.GetFullPath(FileManagement.ResolveCase(directory, match.Groups[1].Value)));
            }
        }
        return importedFiles;
    }
}
