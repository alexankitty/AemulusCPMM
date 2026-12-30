using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager.Utilities.AwbMerging {
    internal class AwbMerger {
        private static void RunAcbEditor(string path) => ExternalTools.Run(ExternalTools.AcbEditor, new[] { path });

        private static void RunAwbUnpacker(string path, string extension) {
            if (ExternalTools.Run(ExternalTools.AwbUnpacker, new[] { path }) != 0) return;

            string awbPath = Path.ChangeExtension(path, null);
            Directory.CreateDirectory(awbPath);

            foreach (var file in Directory.GetFiles($"{path}_extracted_files")) {
                var index = int.Parse(Path.GetFileNameWithoutExtension(file), NumberStyles.HexNumber);
                File.Move(file, Path.Combine(awbPath, $"{index:D5}_streaming{extension}"), true);
            }
            Directory.Delete($"{path}_extracted_files", true);
        }

        private static void RunAwbRepacker(string path) {
            var files = Directory.GetFiles(path).Order(StringComparer.Ordinal).Select(Path.GetFullPath);
            var outputDir = Directory.CreateTempSubdirectory("aemulus-awb-").FullName;
            if (ExternalTools.Run(ExternalTools.AwbRepacker, files, workingDir: outputDir) == 0)
                File.Move(Path.Combine(outputDir, "OUT.AWB"), Path.ChangeExtension(path, ".awb"), true);
            Directory.Delete(outputDir, true);
        }

        private static string FindArchive(string path, string extension) {
            var archive = Path.ChangeExtension(path, extension);
            return FileManagement.ResolveCase(Path.GetDirectoryName(archive) ?? "", Path.GetFileName(archive));
        }

        public static bool AcbExists(string path) {
            return File.Exists(FindArchive(path, ".acb"));
        }

        public static bool AwbExists(string path) {
            return File.Exists(FindArchive(path, ".awb"));
        }

        public static bool SoundArchiveExists(string path) {
            return AcbExists(path) || AwbExists(path);
        }

        private static void CopyAndUnpackArchive(string acbPath, string ogAcbPath, string extension) {
            string ogAwbPath = FindArchive(ogAcbPath, ".awb");
            ogAcbPath = FindArchive(ogAcbPath, ".acb");
            acbPath = Path.ChangeExtension(acbPath, ".acb");
            string awbPath = Path.ChangeExtension(acbPath, ".awb");
            Directory.CreateDirectory(Path.GetDirectoryName(acbPath)!);

            if (AwbExists(ogAwbPath)) {
                Utilities.ParallelLogger.Log($"[INFO] Copying over {ogAwbPath} to use as base.");
                File.Copy(ogAwbPath, awbPath, true);
            }
            else if (
                AwbExists(
                    ogAwbPath = Path.Combine(
                        Path.GetDirectoryName(ogAwbPath)!,
                        $"{Path.GetFileNameWithoutExtension(ogAwbPath)}_streamfiles.awb"
                    )
                )
            ) {
                awbPath = Path.Combine(Path.GetDirectoryName(acbPath)!, Path.GetFileName(ogAwbPath));
                Utilities.ParallelLogger.Log($"[INFO] Copying over {ogAwbPath} to use as base.");
                File.Copy(ogAwbPath, awbPath, true);
            }

            if (AcbExists(ogAcbPath)) {
                Utilities.ParallelLogger.Log($"[INFO] Copying over {ogAcbPath} to use as base.");
                File.Copy(ogAcbPath, acbPath, true);
                Utilities.ParallelLogger.Log($"[INFO] Unpacking {acbPath}");
                RunAcbEditor(acbPath);
            }
            else {
                Utilities.ParallelLogger.Log($"[INFO] Unpacking {awbPath}");
                RunAwbUnpacker(awbPath, extension);
            }
        }

        private static long WorkOf(string archive) => BuildProgress.ToolWork + BuildProgress.WorkOf(new FileInfo(FindArchive(archive, ".acb"))) + BuildProgress.WorkOf(new FileInfo(FindArchive(archive, ".awb")));

        public static void Merge(List<string> ModList, string game, string modDir) {
            List<string> acbs = new List<string>();
            var found = new List<(string RelativePath, string OgAcbPath, List<string> Files)>();
            foreach (string mod in ModList) {
                List<string> directories = new List<string>(
                    Directory.EnumerateDirectories(mod, "*", SearchOption.AllDirectories)
                );
                string[] AemIgnore = FileManagement.ReadIgnoreList(mod);

                foreach (string dir in directories) {
                    string relativePath = Path.GetRelativePath(mod, dir);
                    string ogAcbPath = FileManagement.ResolveCase(Path.Combine(AppPaths.OriginalDir, game), relativePath);

                    if (SoundArchiveExists(ogAcbPath)) {
                        List<string> files = new List<string>(Directory.GetFiles(dir).Where(file => !AemIgnore.Any(file.Contains)));
                        if (files.Count > 0) found.Add((relativePath, ogAcbPath, files));
                    }
                }
            }
            BuildProgress.Begin(BuildSteps.Sounds, found.Sum(entry => entry.Files.Sum(file => BuildProgress.WorkOf(new FileInfo(file)))) + 2 * found.DistinctBy(entry => entry.OgAcbPath).Sum(entry => WorkOf(entry.OgAcbPath)));
            foreach (var (relativePath, ogAcbPath, files) in found) {
                string acbPath = FileManagement.ResolveCase(modDir, relativePath);
                foreach (string file in files) {
                    if (!Directory.Exists(acbPath)) {
                        CopyAndUnpackArchive(acbPath, ogAcbPath, Path.GetExtension(file));
                        acbs.Add(acbPath);
                        BuildProgress.Add(WorkOf(ogAcbPath));
                    }
                    string fileName =
                        Path.GetFileNameWithoutExtension(file).IndexOf('_') == -1
                            ? $@"{Path.GetFileNameWithoutExtension(file).PadLeft(5, '0')}{Path.GetExtension(file)}"
                            : $@"{Path.GetFileName(file).Substring(0, Path.GetFileName(file).IndexOf('_')).PadLeft(5, '0')}_streaming{Path.GetExtension(file)}";
                    File.Copy(file, Path.Combine(acbPath, fileName), true);
                    BuildProgress.Add(BuildProgress.WorkOf(new FileInfo(file)));
                    Utilities.ParallelLogger.Log(
                        $"[INFO] Copying over {file} to {acbPath}"
                    );
                }
            }
            foreach (string acb in acbs) {
                BuildProgress.Add(WorkOf(acb));
                Utilities.ParallelLogger.Log($"[INFO] Repacking {acb}");
                if (AcbExists(acb))
                    RunAcbEditor(acb);
                else
                    RunAwbRepacker(acb);
                Directory.Delete(acb, true);
            }
        }
    }
}
