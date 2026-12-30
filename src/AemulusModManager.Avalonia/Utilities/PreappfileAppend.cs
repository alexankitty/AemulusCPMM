using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager {
    public static class PreappfileAppend {
        public static string GetChecksumString(string filePath) => BuildProgress.HashOf(filePath, HashAlgorithmName.MD5);

        private const int CheckSteps = 2;

        private static string BackupOf(string cpk) => Path.Combine(AppPaths.OriginalDir, "Persona 4 Golden", cpk);

        public static long WorkOf(string path, string cpkLang) => new[] { cpkLang, "movie.cpk" }.Sum(cpk => (File.Exists(BackupOf(cpk)) ? 2 : 3) * BuildProgress.WorkOf(new FileInfo(Path.Combine(path, cpk)))) + (1 + CheckSteps) * BuildProgress.WorkOf(Path.Combine(path, "mods", "preappfile"));

        private static bool ValidateArchive(string path, string pac, string source) {
            var pacFile = Path.Combine(path, $"{pac}.pac");
            if (!File.Exists(pacFile)) return true;

            var validated = true;
            var unpackedDir = Path.Combine(path, pac);
            var sourceDir = Path.Combine(path, "mods", "preappfile", source);
            ExternalTools.Run(ExternalTools.Preappfile, new[] { pacFile });
            BuildProgress.Add(CheckSteps * BuildProgress.WorkOf(sourceDir));
            foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories)) {
                if (File.Exists(FileManagement.ResolveCase(unpackedDir, Path.GetRelativePath(sourceDir, file))))
                    Utilities.ParallelLogger.Log($"[INFO] Validated that {file} was appended");
                else {
                    Utilities.ParallelLogger.Log($"[WARNING] {file} not appended");
                    validated = false;
                }
            }
            if (Directory.Exists(unpackedDir))
                Directory.Delete(unpackedDir, true);
            return validated;
        }

        public static void Validate(string path, string cpkLang, bool retry = true) {
            var validated = ValidateArchive(path, "data00007", Path.GetFileNameWithoutExtension(cpkLang));
            validated &= ValidateArchive(path, "movie00003", "movie");
            if (validated) return;
            if (!retry) {
                Utilities.ParallelLogger.Log("[ERROR] Some files still couldn't be appended");
                return;
            }
            Utilities.ParallelLogger.Log("[WARNING] Not all appended files were validated, trying again");
            Append(path, cpkLang);
            Validate(path, cpkLang, false);
        }

        private static void RevertToOriginal(string path, string cpk) {
            var gameCpk = Path.Combine(path, cpk);
            var backup = BackupOf(cpk);
            // Backup cpk if not backed up already
            if (!File.Exists(backup)) {
                Utilities.ParallelLogger.Log($"[INFO] Backing up {cpk}");
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                BuildProgress.Copy(gameCpk, backup, false);
            }
            // Copy original cpk back if different
            if (GetChecksumString(backup) != GetChecksumString(gameCpk)) {
                Utilities.ParallelLogger.Log($"[INFO] Reverting {cpk} back to original");
                BuildProgress.Copy(backup, gameCpk, true);
            }
        }

        public static void Append(string path, string cpkLang) {
            // Check if required files are there
            if (!ExternalTools.IsAvailable(ExternalTools.Preappfile))
                return;
            BuildProgress.Begin(BuildSteps.GameCpk, WorkOf(path, cpkLang));

            foreach (var cpk in new[] { cpkLang, "movie.cpk" }) {
                if (!File.Exists(Path.Combine(path, cpk))) {
                    Utilities.ParallelLogger.Log($"[ERROR] Couldn't find {Path.Combine(path, cpk)} for appending.");
                    return;
                }
                RevertToOriginal(path, cpk);
            }
            // Delete modified pacs
            foreach (var pac in new[] { "data00007.pac", "movie00003.pac" }) {
                if (File.Exists(Path.Combine(path, pac))) {
                    Utilities.ParallelLogger.Log($"[INFO] Deleting {pac}");
                    File.Delete(Path.Combine(path, pac));
                }
            }

            AppendFolder(path, Path.GetFileNameWithoutExtension(cpkLang), cpkLang, 7);
            AppendFolder(path, "movie", "movie.cpk", 3);
        }

        private static void AppendFolder(string path, string source, string cpk, int pacIndex) {
            var sourceDir = Path.Combine(path, "mods", "preappfile", source);
            if (!Directory.Exists(sourceDir)) return;
            var gameCpk = Path.Combine(path, cpk);
            Utilities.ParallelLogger.Log($"[INFO] Appending to {cpk}");
            BuildProgress.Watch(Path.Combine(path, pacIndex == 7 ? "data00007.pac" : "movie00003.pac"), BuildProgress.WorkOf(sourceDir), () => ExternalTools.Run(ExternalTools.Preappfile, new[] { "-i", sourceDir, "-a", gameCpk, "-o", gameCpk, "--pac-index", pacIndex.ToString() }));
        }
    }
}
