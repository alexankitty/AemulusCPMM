using System;
using System.IO;
using System.Security.Cryptography;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager {
    public static class PreappfileAppend {
        public static string GetChecksumString(string filePath) {
            string checksumString = null;

            // get md5 checksum of file
            using (var md5 = MD5.Create()) {
                using (var stream = File.OpenRead(filePath)) {
                    // get hash
                    byte[] currentFileSum = md5.ComputeHash(stream);
                    // convert hash to string
                    checksumString = BitConverter.ToString(currentFileSum).Replace("-", "");
                }
            }

            return checksumString;
        }

        private static bool ValidateArchive(string path, string pac, string source) {
            var pacFile = Path.Combine(path, $"{pac}.pac");
            if (!File.Exists(pacFile)) return true;

            var validated = true;
            var unpackedDir = Path.Combine(path, pac);
            var sourceDir = Path.Combine(path, "mods", "preappfile", source);
            ExternalTools.Run(ExternalTools.Preappfile, new[] { pacFile });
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
            var backup = Path.Combine(AppPaths.OriginalDir, "Persona 4 Golden", cpk);
            // Backup cpk if not backed up already
            if (!File.Exists(backup)) {
                Utilities.ParallelLogger.Log($"[INFO] Backing up {cpk}");
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                File.Copy(gameCpk, backup);
            }
            // Copy original cpk back if different
            if (GetChecksumString(backup) != GetChecksumString(gameCpk)) {
                Utilities.ParallelLogger.Log($"[INFO] Reverting {cpk} back to original");
                File.Copy(backup, gameCpk, true);
            }
        }

        public static void Append(string path, string cpkLang) {
            // Check if required files are there
            if (!ExternalTools.IsAvailable(ExternalTools.Preappfile))
                return;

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
            ExternalTools.Run(ExternalTools.Preappfile, new[] { "-i", sourceDir, "-a", gameCpk, "-o", gameCpk, "--pac-index", pacIndex.ToString() });
        }
    }
}
