using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities.KT {
    public static class Merger {
        public static void DeleteDirectory(string path) {
            foreach (string directory in Directory.GetDirectories(path)) {
                DeleteDirectory(directory);
            }

            try {
                Directory.Delete(path, true);
            }

            catch (IOException) {
                Directory.Delete(path, true);
            }

            catch (UnauthorizedAccessException) {
                Directory.Delete(path, true);
            }
        }

        public static string[] original_data = new string[] { "0x0018d31b.file", "0x272c6efb.file", "0x282630a0.file",
                "0x321d1476.file", "0x37552941.file", "0x3ab77c3b.file", "0x468421e2.file", "0x55b31a83.file",
                "0x5af9ec1e.file", "0x677fed08.file", "0x8a4bdbd7.file", "0x99596bfb.file", "0x9bdb529c.file",
                "0xab0a4b3d.file", "0xbb926ba0.file", "0xc42cd365.file", "0xcb51f50c.file", "0xd2b2d491.file" };

        private static string BackupDir => Path.Combine(AppPaths.OriginalDir, "Persona 5 Strikers", "motor_rsc");

        public static bool IsGameFolder(string? path) => Directory.Exists(path) && original_data.Any(file => File.Exists(FileManagement.ResolveCase(path, "data", file))) && FileManagement.FindFiles(path, "*.rdb", false).Any();

        public static bool IsBackedUp() {
            return Directory.Exists(BackupDir)
                && original_data.All(file => File.Exists(Path.Combine(BackupDir, "data", file)))
                && FileManagement.FindFiles(BackupDir, "*.rdb", false).Any();
        }

        public static void Backup(string modPath) {
            Directory.CreateDirectory(Path.Combine(BackupDir, "data"));
            foreach (var file in original_data) {
                var source = FileManagement.ResolveCase(modPath, Path.Combine("data", file));
                ParallelLogger.Log($"[INFO] Backing up {source}");
                if (File.Exists(source))
                    File.Copy(source, Path.Combine(BackupDir, "data", file), true);
                else
                    ParallelLogger.Log($"[ERROR] Couldn't find {source}");
            }
            foreach (var rdb in FileManagement.FindFiles(modPath, "*.rdb", false)) {
                ParallelLogger.Log($"[INFO] Backing up {rdb}");
                File.Copy(rdb, Path.Combine(BackupDir, Path.GetFileName(rdb)), true);
            }
        }

        public static string GetChecksumString(string filePath) {
            string checksumString;

            // get md5 checksum of file
            using (var md5 = MD5.Create()) {
                using (var stream = new BufferedStream(File.OpenRead(filePath), 12000000)) {
                    // get hash
                    byte[] currentFileSum = md5.ComputeHash(stream);
                    // convert hash to string
                    checksumString = BitConverter.ToString(currentFileSum).Replace("-", "");
                }
            }

            return checksumString;
        }
        private static bool IsSame(string file, string original) => File.Exists(file) && new FileInfo(file).Length == new FileInfo(original).Length && File.GetLastWriteTime(file) == File.GetLastWriteTime(original);

        public static void Restart(string modPath) {
            ParallelLogger.Log($"[INFO] Restoring directory to original state...");
            var dataDir = FileManagement.ResolveCase(modPath, "data");
            // Just in case its missing for some reason
            Directory.CreateDirectory(dataDir);
            var backup = new DirectoryInfo(Path.Combine(BackupDir, "data"));
            BuildProgress.Begin(BuildSteps.Restoring, Directory.GetFiles(dataDir).Length * BuildProgress.FileWork + (backup.Exists ? backup.GetFiles().Where(file => !IsSame(file.FullName, Path.Combine(dataDir, file.Name))).Sum(file => file.Length) : 0));
            // Clear data directory
            Parallel.ForEach(Directory.GetFiles(dataDir), file => {
                var original = Path.Combine(BackupDir, "data", Path.GetFileName(file));
                BuildProgress.Add(BuildProgress.FileWork);
                // Delete if not found in Original
                if (!File.Exists(original)) {
                    ParallelLogger.Log($@"[INFO] Deleting {file}...");
                    try {
                        File.Delete(file);
                    }
                    catch (Exception e) {
                        ParallelLogger.Log($"[ERROR] Couldn't delete {file} ({e.Message})");
                    }
                }
                // Overwrite if file size/date modified are different
                else if (!IsSame(file, original)) {
                    ParallelLogger.Log($@"[INFO] Reverting {file} to original...");
                    try {
                        BuildProgress.Copy(original, file, true);
                    }
                    catch (Exception e) {
                        ParallelLogger.Log($"[ERROR] Couldn't overwrite {file} ({e.Message})");
                    }
                }
            });

            // Copy over original files that may have accidentally been deleted
            foreach (var file in original_data) {
                var original = Path.Combine(BackupDir, "data", file);
                if (!File.Exists(Path.Combine(dataDir, file)) && File.Exists(original)) {
                    ParallelLogger.Log($"[INFO] Restoring {file}...");
                    try {
                        BuildProgress.Copy(original, Path.Combine(dataDir, file), true);
                    }
                    catch (Exception e) {
                        ParallelLogger.Log($"[ERROR] Couldn't copy over {file} ({e.Message})");
                    }
                }
            }

            // Copy over backed up original rdbs
            foreach (var file in FileManagement.FindFiles(modPath, "*.rdb", false)) {
                ParallelLogger.Log($@"[INFO] Reverting {file} to original...");
                try {
                    File.Copy(Path.Combine(BackupDir, Path.GetFileName(file)), file, true);
                }
                catch (Exception e) {
                    ParallelLogger.Log($"[ERROR] Couldn't overwrite {file} ({e.Message})");
                }
            }

        }
        public static long WorkOf(List<string> ModList) => ModList.Where(Directory.Exists).Sum(mod => ExternalTools.PrebuildWorkOf(mod) + BuildProgress.WorkOf(FileManagement.ResolveCase(mod, "data"), file => !FileManagement.IsVersionControl(Path.GetRelativePath(mod, file))));

        public static void Merge(List<string> ModList, string modDir) {
            var outputDir = FileManagement.ResolveCase(modDir, "data");
            BuildProgress.Begin(BuildSteps.Copying, WorkOf(ModList));
            foreach (var mod in ModList) {
                if (!Directory.Exists(mod)) {
                    ParallelLogger.Log($"[ERROR] Cannot find {mod}");
                    continue;
                }

                ExternalTools.RunPrebuild(mod);
                BuildProgress.Add(ExternalTools.PrebuildWorkOf(mod));

                var dataDir = FileManagement.ResolveCase(mod, "data");
                if (!Directory.Exists(dataDir)) {
                    ParallelLogger.Log($"[WARNING] No data folder found in {mod}, skipping...");
                    continue;
                }

                // Copy over .files, hashing them when neccessary
                foreach (var file in Directory.GetFiles(dataDir, "*", SearchOption.AllDirectories).Where(file => !FileManagement.IsVersionControl(Path.GetRelativePath(dataDir, file)))) {
                    string fileName = Path.GetFileName(file);
                    if (Path.GetExtension(file).ToLower() != ".file")
                        fileName = Hash(Path.GetFileName(file));
                    var target = Path.Combine(outputDir, fileName.ToLower());
                    ParallelLogger.Log($"[INFO] Copying over {file} to {target}");
                    try {
                        BuildProgress.Copy(file, target, true);
                        BuildProgress.Add(BuildProgress.FileWork);
                    }
                    catch (Exception e) {
                        ParallelLogger.Log($"[ERROR] Couldn't copy over {file} ({e.Message})");
                    }
                }
            }

        }

        public static void Patch(string modDir) {
            var dataDir = FileManagement.ResolveCase(modDir, "data");
            var rdbs = FileManagement.FindFiles(modDir, "*.rdb", false);
            BuildProgress.Begin(BuildSteps.FileLists, rdbs.Length * BuildProgress.ScriptWork);
            foreach (var rdb in rdbs) {
                ParallelLogger.Log($"[INFO] Patching {rdb}...");
                ExternalTools.Run(ExternalTools.RdbTool, new[] { "patch", rdb, rdb, dataDir }, text => ParallelLogger.Log($"[INFO] {text}"), modDir);
                BuildProgress.Add(BuildProgress.ScriptWork);
            }
        }

        public static void UpperAll(string modDir) {
            Utilities.ParallelLogger.Log($"[INFO] Attempting to rename all in {modDir} to uppercase for platform support.");
            foreach (var dir in Directory.GetDirectories(modDir).Where(dir => !IrxPlugins.IsPluginFolder(dir, "Persona 3 FES")))
                UpperEntry(dir);
            foreach (var file in Directory.GetFiles(modDir).Where(file => !binMerge.IsDiscFile(file)))
                UpperEntry(file);
        }

        private static void UpperEntry(string entry) {
            var target = Path.Combine(Path.GetDirectoryName(entry)!, Path.GetFileName(entry).ToUpperInvariant());
            if (File.Exists(entry)) {
                if (entry != target) File.Move(entry, target, true);
                return;
            }
            foreach (var child in Directory.GetFileSystemEntries(entry))
                UpperEntry(child);
            if (entry != target) MoveDirectory(entry, target);
        }

        private static void MoveDirectory(string source, string target) {
            if (OperatingSystem.IsWindows() || !Directory.Exists(target)) {
                Directory.Move(source, $"{target}_aemupper");
                Directory.Move($"{target}_aemupper", target);
                return;
            }
            foreach (var dir in Directory.GetDirectories(source))
                MoveDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
            foreach (var file in Directory.GetFiles(source))
                File.Move(file, Path.Combine(target, Path.GetFileName(file)), true);
            Directory.Delete(source);
        }

        public static string Hash(string file) {
            string fileName = Path.GetFileNameWithoutExtension(file);
            if (Regex.IsMatch(fileName, "[a-fA-F0-9]") && fileName.Length == 8)
                return $"0x{fileName}.file";

            string ext = $"R_{Path.GetExtension(file).ToUpper().Replace(".", "")}";
            byte[] HASH_PREFIX = { 0xEF, 0xBC, 0xBB };
            byte[] HASH_SUFFIX = { 0xEF, 0xBC, 0xBD };
            byte HASH_KEY = 0x1F;
            // R_<ext><prefix><fileName><suffix>
            byte[] hash = Encoding.UTF8.GetBytes(ext).Concat(HASH_PREFIX).Concat(Encoding.UTF8.GetBytes(fileName)).Concat(HASH_SUFFIX).ToArray();

            int iv = hash[0] * HASH_KEY;
            int key = HASH_KEY;
            byte[] text = SliceArray(hash, 1, hash.Length);
            unchecked {
                foreach (var ch in text) {
                    var state = key;
                    key *= HASH_KEY;
                    iv += HASH_KEY * state * (sbyte)ch;
                }
            }
            // Convert hash to byte string and switch endianness
            byte[] ivBytes = BitConverter.GetBytes((uint)iv);
            Array.Reverse(ivBytes);
            return $"0x{BitConverter.ToString(ivBytes).ToLower().Replace("-", "")}.file";
        }

        private static byte[] SliceArray(byte[] source, int start, int end) {
            int length = end - start;
            byte[] dest = new byte[length];
            Array.Copy(source, start, dest, 0, length);
            return dest;
        }
    }
}
