using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities.SpdPatching;
using AemulusModManager.Utilities;


namespace AemulusModManager {
    public static class SpdPatcher {
        public static long WorkOf(List<string> ModList) => ModList.Select(dir => FileManagement.ResolveCase(dir, "spdpatches")).Where(Directory.Exists).Sum(dir => FileManagement.FindFiles(dir, "*.spdp").Length) * BuildProgress.ToolWork;

        public static void Patch(List<string> ModList, string modDir, bool useCpk, string cpkLang, string game) {
            Utilities.ParallelLogger.Log("[INFO] Patching files...");
            BuildProgress.Begin(BuildSteps.TexturePatches, WorkOf(ModList));
            long finished = 0;

            // Load EnabledPatches in order
            foreach (string dir in ModList) {
                Utilities.ParallelLogger.Log($"[INFO] Searching for/applying spd patches in {dir}...");
                var patchDir = FileManagement.ResolveCase(dir, "spdpatches");
                if (!Directory.Exists(patchDir)) {
                    Utilities.ParallelLogger.Log($"[INFO] No spdpatches folder found in {dir}");
                    continue;
                }

                var patchList = new List<SpdPatches>();
                // Apply spd json patching
                foreach (var t in FileManagement.FindFiles(patchDir, "*.spdp")) {
                    BuildProgress.Reach(finished);
                    finished += BuildProgress.ToolWork;
                    SpdPatches? patches = null;
                    try {
                        patches = JsonConvert.DeserializeObject<SpdPatches>(File.ReadAllText(t));
                    }
                    catch (Exception ex) {
                        Utilities.ParallelLogger.Log($"[ERROR] Couldn't deserialize {t} ({ex.Message}), skipping...");
                        continue;
                    }
                    if (patches?.Version != 1) {
                        Utilities.ParallelLogger.Log($"[ERROR] Invalid version for {t}, skipping...");
                        continue;
                    }
                    if (patches.Patches != null) {
                        foreach (var patch in patches.Patches) {
                            if (patch.SpdPath == null) {
                                Utilities.ParallelLogger.Log($"[ERROR] A patch in {t} has no SpdPath, skipping...");
                                continue;
                            }
                            var outputFile = FileManagement.ResolveCase(modDir, patch.SpdPath);
                            // Copy over original file
                            if (!File.Exists(outputFile)) {
                                var originalFile = FileManagement.ResolveCase(Path.Combine(AppPaths.OriginalDir, game), patch.SpdPath);
                                if (File.Exists(originalFile)) {
                                    Directory.CreateDirectory(Path.GetDirectoryName(outputFile)!);
                                    File.Copy(originalFile, outputFile, true);
                                }
                                else {
                                    Utilities.ParallelLogger.Log($"[WARNING] {patch.SpdPath} not found in output directory or Original directory.");
                                    continue;
                                }
                            }

                            if (ExternalTools.Run(ExternalTools.SpdPatcher, new[] { t, outputFile, outputFile }) == 0)
                                Utilities.ParallelLogger.Log($"[INFO] Patched {patch.SpdPath} with {Path.GetFileName(t)}");
                            break;
                        }
                    }
                }

            }

        }
    }


}
