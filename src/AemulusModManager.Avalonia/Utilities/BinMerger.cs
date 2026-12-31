using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Avalonia.Utilities.FileMerging;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.AwbMerging;
using AemulusModManager.Utilities.FileMerging;

namespace AemulusModManager;

/// <summary>
/// Cross-platform port of BinMerger. Handles unpacking mod archives,
/// merging loose files into .bin/.pak/.pac archives via PAKPack,
/// and SPD/SPR merging.
/// </summary>
public static class binMerge {
    private static string DataDir => AppPaths.DataDir;

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bin", ".abin", ".fpc", ".arc", ".pak", ".pac", ".pack", ".gsd", ".tpc"
    };

    private static readonly HashSet<string> SkipExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".aem", ".tblpatch", ".xml", ".png", ".jpg", ".7z", ".bat", ".txt",
        ".zip", ".json", ".tbp", ".rar", ".exe", ".dll", ".flow", ".msg",
        ".back", ".bp", ".pnach", ".h"
    };

    private static readonly HashSet<string> DiscExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".elf", ".iso", ".bin", ".cue", ".img", ".chd", ".cso", ".zso", ".gz", ".mdf", ".mds", ".nrg"
    };

    private static readonly string[] SharedFolders = { "result", "panel", "crossword" };

    // Normalize a Windows-style path (with backslashes) to the current OS separator
    private static string NormalizePath(string path) => path.Replace('\\', Path.DirectorySeparatorChar);

    private static string OutputPath(string modDir, string originalDir, string relativePath) {
        var gamePath = Path.GetRelativePath(originalDir, FileManagement.ResolveCase(originalDir, relativePath));
        return FileManagement.ResolveCase(modDir, gamePath);
    }

    private static void CopyToOutput(string file, string target) {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        BuildProgress.Copy(file, target, true);
        ParallelLogger.Log($"[INFO] Copying over {file} to {target}");
    }

    public static bool IsDiscFile(string file) {
        return DiscExtensions.Contains(Path.GetExtension(file)) || Regex.IsMatch(Path.GetFileName(file), @"^S[A-Z]{3}_\d{3}\.\d{2}$", RegexOptions.IgnoreCase);
    }

    private static List<string> getModList(string dir) {
        var mods = new List<string>();
        var modsAem = FileManagement.ResolveCase(dir, "mods.aem");
        if (File.Exists(modsAem)) {
            foreach (var line in File.ReadAllLines(modsAem)) {
                if (!string.IsNullOrWhiteSpace(line))
                    mods.Add(line);
            }
        }
        return mods;
    }

    public static void DeleteDirectory(string path) {
        try {
            if (!Directory.Exists(path)) return;
            foreach (string entry in Directory.EnumerateFileSystemEntries(path)) {
                if (File.Exists(entry))
                    File.Delete(entry);
                else if (Directory.Exists(entry))
                    Directory.Delete(entry, true);
            }
            Directory.Delete(path);
        }
        catch (Exception ex) {
            ParallelLogger.Log("[ERROR] An error occurred: " + ex.Message);
        }
    }

    private static bool IsArchiveExtension(string ext) => ArchiveExtensions.Contains(ext);

    private static void UnpackSPD(string file) {
        ParallelLogger.Log($"[INFO] Unpacking {file}...");
        var spdFolder = Path.ChangeExtension(file, null);
        Directory.CreateDirectory(spdFolder);
        var ddsFiles = spdUtils.getDDSFiles(file);
        foreach (var dds in ddsFiles)
            File.WriteAllBytes(Path.Combine(spdFolder, $"{dds.name}.dds"), dds.file);
        var spdKeys = spdUtils.getSPDKeys(file);
        foreach (var key in spdKeys)
            File.WriteAllBytes(Path.Combine(spdFolder, $"{key.id}.spdspr"), key.file);
    }

    private static void UnpackSPR(string file, string game) {
        if (game == "Persona Q2") return;
        ParallelLogger.Log($"[INFO] Unpacking {file}...");
        var sprFolder = Path.ChangeExtension(file, null);
        Directory.CreateDirectory(sprFolder);
        var tmxNames = sprUtils.getTmxNames(file);
        foreach (var name in tmxNames.Keys) {
            byte[]? tmx = sprUtils.extractTmx(file, name);
            if (tmx != null) File.WriteAllBytes(Path.Combine(sprFolder, $"{name}.tmx"), tmx);
        }
    }

    private static void RecursiveUnpackArchives(string baseDir, string game, int depth = 0) {
        if (depth > 3 || !Directory.Exists(baseDir)) return;
        foreach (var f in Directory.GetFiles(baseDir, "*", SearchOption.AllDirectories)) {
            var ext = Path.GetExtension(f).ToLower();
            if (IsArchiveExtension(ext)) {
                ParallelLogger.Log($"[INFO] Unpacking {f}...");
                PAKPackHelper.Unpack(f);
                RecursiveUnpackArchives(Path.ChangeExtension(f, null), game, depth + 1);
            }
            else if (ext == ".spd") {
                UnpackSPD(f);
            }
            else if (ext == ".spr") {
                UnpackSPR(f, game);
            }
        }
    }

    private static bool IsSkipped(string relFromMod, string game, bool hasPlugins, List<string> sources) {
        if (SkipExtensions.Contains(Path.GetExtension(relFromMod))) return true;
        if (FileManagement.IsVersionControl(relFromMod)) return true;
        if (relFromMod.Contains("spdpatches", StringComparison.OrdinalIgnoreCase)) return true;
        if (Path.GetFileNameWithoutExtension(relFromMod).Equals("preview", StringComparison.OrdinalIgnoreCase)) return true;
        if (hasPlugins && !relFromMod.Contains(Path.DirectorySeparatorChar)) return true;
        if (sources.Any(source => relFromMod.StartsWith(source + Path.DirectorySeparatorChar))) return true;
        if (IrxPlugins.IsPluginFolder(relFromMod.Split(Path.DirectorySeparatorChar)[0], game)) return true;
        if (relFromMod.Contains("texture_override", StringComparison.OrdinalIgnoreCase)) return true;
        if (game == "Persona 3 Portable" && relFromMod.Contains("FMV", StringComparison.OrdinalIgnoreCase)) return true;
        return (game == "Persona 3 Portable" || game == "Persona 1 (PSP)") && relFromMod.Contains("cheats", StringComparison.OrdinalIgnoreCase);
    }

    private static long WorkOf(FileInfo file, bool hasModList) => BuildProgress.WorkOf(file) + (hasModList && IsArchiveExtension(file.Extension) ? BuildProgress.ToolWork : 0);

    public static long WorkOf(string mod, string game) {
        if (!Directory.Exists(mod)) return 0;
        var hasModList = getModList(mod).Count > 0;
        var sources = IrxRelease.GameIdOf(game) == null ? new List<string>() : IrxBuilder.SourceFoldersIn(mod);
        var hasPlugins = IrxRelease.GameIdOf(game) is { } gameId && PackageType.Find(mod, gameId, sources.Count > 0).HasPlugins;
        return ExternalTools.PrebuildWorkOf(mod) + new DirectoryInfo(mod).EnumerateFiles("*", SearchOption.AllDirectories).Where(file => !IsSkipped(Path.GetRelativePath(mod, file.FullName), game, hasPlugins, sources)).Sum(file => WorkOf(file, hasModList));
    }

    public static void Unpack(List<string> ModList, string modDir, bool useCpk, string cpkLang, string game, MergedScripts? merged = null) {
        var pakPackAvailable = PAKPackHelper.IsAvailable();
        if (!pakPackAvailable) {
            ParallelLogger.Log("[WARNING] PAKPack not available - archive unpacking will be skipped, but loose files will still be copied.");
        }
        ParallelLogger.Log("[INFO] Beginning to unpack...");

        var srcMov = Path.Combine(DataDir, "Original", game, "PATCH1", "MOVIE", "MOV000.USM");
        BuildProgress.Begin(BuildSteps.Copying, ModList.Sum(mod => WorkOf(mod, game)) + (game == "Persona 5 Royal (Switch)" ? BuildProgress.WorkOf(new FileInfo(srcMov)) : 0));
        long finished = 0;

        // Copy over base PATCH1 file for P5R Switch
        if (game == "Persona 5 Royal (Switch)") {
            if (File.Exists(srcMov)) {
                ParallelLogger.Log("[INFO] Copying over base PATCH1 file");
                var destMov = Path.Combine(modDir, "PATCH1", "MOVIE", "MOV000.USM");
                Directory.CreateDirectory(Path.GetDirectoryName(destMov)!);
                BuildProgress.Copy(srcMov, destMov, true);
            }
            else
                ParallelLogger.Log($"[WARNING] {srcMov} not found, try unpacking base files again");
            finished += BuildProgress.WorkOf(new FileInfo(srcMov));
        }

        foreach (var mod in ModList) {
            if (!Directory.Exists(mod)) {
                ParallelLogger.Log($"[ERROR] Cannot find {mod}");
                continue;
            }

            // Run prebuild script
            ExternalTools.RunPrebuild(mod);
            finished += ExternalTools.PrebuildWorkOf(mod);

            var modList = getModList(mod);
            var aemIgnore = FileManagement.ReadIgnoreList(mod);
            var sources = IrxRelease.GameIdOf(game) == null ? new List<string>() : IrxBuilder.SourceFoldersIn(mod);
            var hasPlugins = IrxRelease.GameIdOf(game) is { } gameId && PackageType.Find(mod, gameId, sources.Count > 0).HasPlugins;
            var originalDir = Path.Combine(DataDir, "Original", game);
            var cpkFolder = Path.GetFileNameWithoutExtension(cpkLang);
            var unpackedDir = Path.Combine(DataDir, "Unpacked");
            if (Directory.Exists(unpackedDir)) Directory.Delete(unpackedDir, true);
            string CopyToUnpack(string file) => MergedScripts.CopyFile(file, Path.Combine(unpackedDir, Path.GetRelativePath(mod, file)));
            string CpkPath(string path) => useCpk ? Regex.Replace(Regex.Replace(path, "data0000[0-6]", cpkFolder), "movie0000[0-2]", "movie") : path;

            foreach (var file in Directory.GetFiles(mod, "*", SearchOption.AllDirectories).Concat(merged?.FindNew(mod) ?? [])) {
                var ext = Path.GetExtension(file).ToLower();
                var relFromMod = Path.GetRelativePath(mod, file);

                // Skip metadata/excluded files
                if (IsSkipped(relFromMod, game, hasPlugins, sources)) continue;
                BuildProgress.Reach(finished);
                finished += WorkOf(new FileInfo(file), modList.Count > 0);

                var ogBinPath = FileManagement.ResolveCase(originalDir, relFromMod);

                if (aemIgnore.Any(file.Contains)) continue;
                if (AwbMerger.SoundArchiveExists(Path.GetDirectoryName(ogBinPath)!)) continue;

                var binPath = OutputPath(modDir, originalDir, CpkPath(relFromMod));
                if (game != "Persona 1 (PSP)" && modList.Count > 0 && File.Exists(ogBinPath)) {
                    if (ext == ".spd") {
                        UnpackSPD(CopyToUnpack(file));
                        continue;
                    }
                    if (ext == ".spr" && game != "Persona Q2") {
                        UnpackSPR(CopyToUnpack(file), game);
                        continue;
                    }
                    if (IsArchiveExtension(ext)) {
                        // Check if mods.aem specifies contents for this archive
                        var expectedPrefix = Path.ChangeExtension(relFromMod, null) + Path.DirectorySeparatorChar;
                        if (!modList.Exists(x => NormalizePath(x).StartsWith(expectedPrefix, StringComparison.OrdinalIgnoreCase)))
                            ParallelLogger.Log($"[WARNING] Using {binPath} as base since nothing was specified in mods.aem");
                        else if (pakPackAvailable) {
                            ParallelLogger.Log($"[INFO] Unpacking {file}...");
                            var copy = CopyToUnpack(file);
                            PAKPackHelper.Unpack(copy);
                            RecursiveUnpackArchives(Path.ChangeExtension(copy, null), game);
                            continue;
                        }
                    }
                }
                CopyToOutput(merged?.Find(file) ?? file, binPath);
            }

            // Copy over loose files specified by mods.aem
            foreach (var m in modList) {
                var srcFile = FileManagement.ResolveCase(mod, m);
                if (!File.Exists(srcFile)) srcFile = FileManagement.ResolveCase(unpackedDir, m);
                if (File.Exists(srcFile)) {
                    CopyToOutput(merged?.Find(srcFile) ?? srcFile, OutputPath(modDir, originalDir, CpkPath(NormalizePath(m))));
                    ParallelLogger.Log($"[INFO] Copying over {srcFile} as specified by mods.aem");
                }
            }

            if (Directory.Exists(unpackedDir)) Directory.Delete(unpackedDir, true);
        }
        ParallelLogger.Log("[INFO] Finished unpacking!");
    }

    public static (long Sounds, long Archives) FindMergeWork(List<string> mods, string game) {
        var originalDir = Path.Combine(DataDir, "Original", game);
        if (!Directory.Exists(originalDir)) return (0, 0);
        var archives = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new DirectoryInfo(originalDir).EnumerateFiles("*", SearchOption.AllDirectories).Where(file => IsArchiveExtension(file.Extension) || file.Extension.ToLowerInvariant() is ".acb" or ".awb" or ".spd" or ".spr"))
            archives[Path.ChangeExtension(Path.GetRelativePath(originalDir, file.FullName), null)] = file;
        var found = new HashSet<FileInfo>();
        long sounds = 0;
        long merges = 0;
        foreach (var (mod, file) in mods.Where(Directory.Exists).SelectMany(mod => new DirectoryInfo(mod).EnumerateFiles("*", SearchOption.AllDirectories).Select(file => (mod, file)))) {
            var relPath = Path.GetRelativePath(mod, file.FullName);
            if (IsSkipped(relPath, game, false, [])) continue;
            FileInfo? archive = null;
            for (var folder = Path.GetDirectoryName(relPath); !string.IsNullOrEmpty(folder) && archive == null; folder = Path.GetDirectoryName(folder))
                archive = archives.GetValueOrDefault(folder);
            if (archive == null) continue;
            var isSound = archive.Extension.ToLowerInvariant() is ".acb" or ".awb";
            var isNew = found.Add(archive);
            if (isSound) sounds += BuildProgress.WorkOf(file) + (isNew ? 2 * (BuildProgress.ToolWork + archive.Length) : 0);
            else merges += BuildProgress.ToolWork * (isNew ? 3 : 1);
        }
        return (sounds, merges);
    }

    private static long MergeWorkOf(string file, string game) {
        var ext = Path.GetExtension(file).ToLower();
        if (!IsArchiveExtension(ext) && ext != ".spd" && (ext != ".spr" || game == "Persona Q2")) return 0;
        var folder = FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
        if (!Directory.Exists(folder)) return 0;
        var count = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count();
        return IsArchiveExtension(ext) ? BuildProgress.ToolWork * (count + 2) : BuildProgress.WorkOf(new FileInfo(file)) * count;
    }

    public static void Merge(string modDir, string game) {
        ParallelLogger.Log("[INFO] Beginning to merge...");

        // Check if loose folder matches vanilla bin file - copy originals as base
        foreach (var d in Directory.GetDirectories(modDir, "*", SearchOption.AllDirectories)) {
            var relPath = Path.GetRelativePath(modDir, d);
            var ogPath = FileManagement.ResolveCase(Path.Combine(DataDir, "Original", game), relPath);

            CopyOriginalIfNeeded(d, ogPath, ".bin", game, "panel");
            CopyOriginalIfNeeded(d, ogPath, ".abin", game);
            CopyOriginalIfNeeded(d, ogPath, ".fpc", game);
            CopyOriginalIfNeeded(d, ogPath, ".gsd", game);
            CopyOriginalIfNeeded(d, ogPath, ".tpc", game);
            CopyOriginalIfNeeded(d, ogPath, ".arc", game);
            CopyOriginalIfNeeded(d, ogPath, ".pack", game);

            // .pac with special result.pac handling
            var pacPath = FindFileIgnoreExtCase(ogPath, ".pac");
            if (pacPath != null && !FileExistsIgnoreExtCase(d, ".pac")) {
                if (Path.GetFileNameWithoutExtension(pacPath).Equals("result", StringComparison.OrdinalIgnoreCase)) {
                    var resultDir = FileManagement.ResolveCase(d, "result");
                    if (!Directory.Exists(resultDir)) continue;
                    if (!FileManagement.FindFiles(resultDir, "*.GFS", false).Any()
                        && !FileManagement.FindFiles(resultDir, "*.GMD", false).Any())
                        continue;
                }
                CopyOriginal(d, pacPath);
            }

            // .pak with special crossword.pak handling
            var pakPath = FindFileIgnoreExtCase(ogPath, ".pak");
            if (pakPath != null && !FileExistsIgnoreExtCase(d, ".pak")) {
                if (Path.GetFileNameWithoutExtension(pakPath).Equals("crossword", StringComparison.OrdinalIgnoreCase)) {
                    if (!FileManagement.FindFiles(d, "*.dds").Any()
                        && !FileManagement.FindFiles(d, "*.spdspr").Any()
                        && !FileManagement.FindFiles(d, "*.bmd").Any()
                        && !FileManagement.FindFiles(d, "*.plg").Any())
                        continue;
                }
                CopyOriginal(d, pakPath);
            }

            // .spr (not for PQ2)
            if (game != "Persona Q2") {
                var sprPath = FindFileIgnoreExtCase(ogPath, ".spr");
                if (sprPath != null && !FileExistsIgnoreExtCase(d, ".spr"))
                    CopyOriginal(d, sprPath);
            }

            // .spd with special handling
            var spdPath = FindFileIgnoreExtCase(ogPath, ".spd");
            if (spdPath != null && !FileExistsIgnoreExtCase(d, ".spd")) {
                var spdName = Path.GetFileNameWithoutExtension(spdPath);
                if (spdName.Equals("result", StringComparison.OrdinalIgnoreCase)
                    || spdName.Equals("crossword", StringComparison.OrdinalIgnoreCase)) {
                    if (!FileManagement.FindFiles(d, "*.dds", false).Any()
                        && !FileManagement.FindFiles(d, "*.spdspr", false).Any())
                        continue;
                }
                CopyOriginal(d, spdPath);
            }
        }

        var files = Directory.GetFiles(modDir, "*", SearchOption.AllDirectories);
        BuildProgress.Begin(BuildSteps.Archives, files.Sum(file => MergeWorkOf(file, game)));
        long finished = 0;

        // Merge files into archives
        foreach (var file in files) {
            var ext = Path.GetExtension(file).ToLower();
            BuildProgress.Reach(finished);
            finished += MergeWorkOf(file, game);
            if (IsArchiveExtension(ext)) {
                var binFolder = FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
                if (Directory.Exists(binFolder)) {
                    MergeArchive(file, binFolder, game);
                }
            }
            else if (ext == ".spd") {
                var spdFolder = FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
                if (Directory.Exists(spdFolder)) {
                    ParallelLogger.Log($"[INFO] Merging {file}...");
                    foreach (var spdFile in Directory.GetFiles(spdFolder, "*", SearchOption.AllDirectories)) {
                        if (Path.GetExtension(spdFile).ToLower() == ".dds") {
                            ParallelLogger.Log($"[INFO] Replacing {spdFile} in {file}");
                            spdUtils.replaceDDS(file, spdFile);
                        }
                        else if (Path.GetExtension(spdFile).ToLower() == ".spdspr") {
                            spdUtils.replaceSPDKey(file, spdFile);
                            ParallelLogger.Log($"[INFO] Replacing {spdFile} in {file}");
                        }
                    }
                }
            }
            else if (game != "Persona Q2" && ext == ".spr") {
                var sprFolder = FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file));
                if (Directory.Exists(sprFolder)) {
                    ParallelLogger.Log($"[INFO] Merging {file}...");
                    foreach (var sprFile in Directory.GetFiles(sprFolder, "*", SearchOption.AllDirectories)) {
                        ParallelLogger.Log($"[INFO] Replacing {sprFile} in {file}");
                        sprUtils.replaceTmx(file, sprFile);
                    }
                }
            }
        }

        // Clean up unpacked folders
        foreach (var file in Directory.GetFiles(modDir, "*", SearchOption.AllDirectories)) {
            var ext = Path.GetExtension(file).ToLower();
            if ((IsArchiveExtension(ext) || ext == ".spd" || ext == ".spr")
                && Directory.Exists(FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)))
                && !SharedFolders.Contains(Path.GetFileNameWithoutExtension(file), StringComparer.OrdinalIgnoreCase)) {
                DeleteDirectory(FileManagement.ResolveCase(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file)));
            }
        }

        // Hardcoded cleanup cases
        var battleResult = FileManagement.ResolveCase(modDir, "battle");
        if (File.Exists(FileManagement.ResolveCase(battleResult, "result.pac")) && !File.Exists(FileManagement.ResolveCase(battleResult, "result", "result.spd"))
            && Directory.Exists(FileManagement.ResolveCase(battleResult, "result")))
            DeleteDirectory(FileManagement.ResolveCase(battleResult, "result"));
        if (Directory.Exists(FileManagement.ResolveCase(battleResult, "result", "result")))
            DeleteDirectory(FileManagement.ResolveCase(battleResult, "result", "result"));
        var crosswordDir = FileManagement.ResolveCase(modDir, "minigame", "crossword");
        if (Directory.Exists(FileManagement.ResolveCase(crosswordDir, "crossword")))
            DeleteDirectory(FileManagement.ResolveCase(crosswordDir, "crossword"));
        var panelDir = FileManagement.ResolveCase(modDir, "field", "panel");
        if (Directory.Exists(FileManagement.ResolveCase(panelDir, "panel")))
            DeleteDirectory(FileManagement.ResolveCase(panelDir, "panel"));
        if (Directory.Exists(panelDir) && !Directory.EnumerateFileSystemEntries(panelDir).Any())
            DeleteDirectory(panelDir);
        if (Directory.Exists(FileManagement.ResolveCase(crosswordDir, "crossword")))
            DeleteDirectory(FileManagement.ResolveCase(crosswordDir, "crossword"));
        if (Directory.Exists(crosswordDir)) {
            foreach (var file in Directory.GetFiles(crosswordDir, "*", SearchOption.AllDirectories))
                if (Path.GetExtension(file).ToLower() != ".pak")
                    File.Delete(file);
        }
        if (Directory.Exists(crosswordDir) && !Directory.EnumerateFileSystemEntries(crosswordDir).Any())
            DeleteDirectory(crosswordDir);

        ParallelLogger.Log("[INFO] Finished merging!");
    }

    /// <summary>
    /// Find a file by trying multiple extension casings (for case-sensitive Linux filesystems).
    /// Returns the actual path found, or null.
    /// </summary>
    private static string? FindFileIgnoreExtCase(string basePath, string ext) {
        var path = Path.ChangeExtension(basePath, ext);
        if (File.Exists(path)) return path;
        path = Path.ChangeExtension(basePath, ext.ToUpper());
        if (File.Exists(path)) return path;
        path = Path.ChangeExtension(basePath, ext.ToLower());
        if (File.Exists(path)) return path;
        // Fallback: search directory for case-insensitive match
        var dir = Path.GetDirectoryName(basePath);
        var stem = Path.GetFileNameWithoutExtension(basePath);
        if (dir != null && Directory.Exists(dir)) {
            var match = Directory.EnumerateFiles(dir)
                .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase)
                    && Path.GetExtension(f).Equals(ext, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return null;
    }

    /// <summary>
    /// Check if a file with the given extension exists at the target path (case-insensitive ext).
    /// </summary>
    private static bool FileExistsIgnoreExtCase(string basePath, string ext) {
        return FindFileIgnoreExtCase(basePath, ext) != null;
    }

    private static void CopyOriginalIfNeeded(string d, string ogPath, string ext, string game, string? skipDirName = null) {
        var fullOgPath = FindFileIgnoreExtCase(ogPath, ext);
        if (fullOgPath != null && !FileExistsIgnoreExtCase(d, ext)) {
            if (skipDirName != null && Path.GetFileNameWithoutExtension(fullOgPath)
                    .Equals(skipDirName, StringComparison.OrdinalIgnoreCase)) {
                if (!Directory.Exists(FileManagement.ResolveCase(d, skipDirName)))
                    return;
            }
            CopyOriginal(d, fullOgPath);
        }
    }

    private static void CopyOriginal(string d, string ogPath) {
        ParallelLogger.Log($"[INFO] Copying over {ogPath} to use as base.");
        Directory.CreateDirectory(Path.GetDirectoryName(d)!);
        File.Copy(ogPath, Path.Combine(Path.GetDirectoryName(d)!, Path.GetFileName(ogPath)), false);
    }

    private static int commonPrefixUtil(string str1, string str2) {
        int n1 = str1.Length, n2 = str2.Length;
        int result = 0;
        for (int i = 0; i < Math.Min(n1, n2); i++) {
            if (!str1[i].ToString().Equals(str2[i].ToString(), StringComparison.OrdinalIgnoreCase))
                break;
            result++;
        }
        return result;
    }

    /// <summary>
    /// Case-insensitive lookup in the archive's content list.
    /// Returns the actual archive-internal path, or null if not found.
    /// </summary>
    private static string? ContentsFind(List<string> contents, string path) {
        return contents.FirstOrDefault(c => c.Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    private static void MergeArchive(string archivePath, string binFolder, string game) {
        ParallelLogger.Log($"[INFO] Merging {archivePath}...");
        var bin = archivePath;

        // PAKPack uses forward-slash paths internally
        var contents = PAKPackHelper.GetFileContents(bin);
        ParallelLogger.Log($"[INFO] Archive {Path.GetFileName(bin)} has {contents.Count} entries");

        // Unpack archive to temp for nested operations
        var temp = $"{binFolder}_temp";
        PAKPackHelper.Unpack(bin, temp);
        BuildProgress.Add(BuildProgress.ToolWork);

        foreach (var f in Directory.GetFiles(binFolder, "*", SearchOption.AllDirectories)) {
            BuildProgress.Add(BuildProgress.ToolWork);
            // Get relative path from the archive folder, using forward slashes for PAKPack
            var relPath = Path.GetRelativePath(binFolder, f).Replace(Path.DirectorySeparatorChar, '/');

            // Try various prefix patterns used in Persona archives (case-insensitive)
            string? match;
            if ((match = ContentsFind(contents, $"../../../{relPath}")) != null) {
                PAKPackHelper.Replace(bin, match, f);
            }
            else if ((match = ContentsFind(contents, $"../../{relPath}")) != null) {
                PAKPackHelper.Replace(bin, match, f);
            }
            else if ((match = ContentsFind(contents, $"../{relPath}")) != null) {
                PAKPackHelper.Replace(bin, match, f);
            }
            else if ((match = ContentsFind(contents, relPath)) != null) {
                PAKPackHelper.Replace(bin, match, f);
            }
            else {
                // Need nested unpacking - find best matching content entry
                var longestPrefix = FindBestMatch(contents, relPath);

                if (string.IsNullOrEmpty(longestPrefix)) {
                    ParallelLogger.Log($"[WARNING] Could not find matching content for {relPath} in {bin}, skipping");
                    continue;
                }

                var lpExt = Path.GetExtension(longestPrefix).ToLower();
                if (IsArchiveExtension(lpExt)) {
                    HandleNestedArchive(bin, temp, f, relPath, longestPrefix, contents, game);
                }
                else if (lpExt == ".spd" && (Path.GetExtension(f).ToLower() == ".dds" || Path.GetExtension(f).ToLower() == ".spdspr")) {
                    var spdPath = Path.Combine(temp, longestPrefix.Replace("/", Path.DirectorySeparatorChar.ToString()));
                    if (File.Exists(spdPath.Replace("_temp", "")))
                        File.Copy(spdPath.Replace("_temp", ""), spdPath, true);
                    if (Path.GetExtension(f).ToLower() == ".dds")
                        spdUtils.replaceDDS(spdPath, f);
                    else
                        spdUtils.replaceSPDKey(spdPath, f);
                    ParallelLogger.Log($"[INFO] Replacing {spdPath} in {f}");
                    PAKPackHelper.Replace(bin, longestPrefix, spdPath);
                }
                else if (lpExt == ".spr" && Path.GetExtension(f).ToLower() == ".tmx") {
                    var path = longestPrefix.Replace("../", "");
                    var sprPath = Path.Combine(temp, path.Replace("/", Path.DirectorySeparatorChar.ToString()));
                    sprUtils.replaceTmx(sprPath, f);
                    PAKPackHelper.Replace(bin, longestPrefix, sprPath);
                }
            }
        }
        DeleteDirectory(temp);
    }

    private static string FindBestMatch(List<string> contents, string relPath) {
        string longestPrefix = "";
        int longestPrefixLen = 0;

        foreach (var c in contents) {
            int prefixLen = commonPrefixUtil(c, relPath);
            int otherPrefixLen = commonPrefixUtil(c, $"../../{relPath}");
            int otherOtherPrefixLen = commonPrefixUtil(c, $"../{relPath}");
            int maxLen = Math.Max(Math.Max(prefixLen, otherPrefixLen), otherOtherPrefixLen);

            if (maxLen > longestPrefixLen) {
                longestPrefix = c;
                longestPrefixLen = maxLen;
            }
            else if (maxLen == longestPrefixLen) {
                // Prefer archive/container extensions
                if (IsContainerExtension(Path.GetExtension(c)) && !IsContainerExtension(Path.GetExtension(longestPrefix)))
                    longestPrefix = c;
                else if (maxLen > 0 && c[longestPrefixLen] == '.')
                    longestPrefix = c;
            }
        }
        return longestPrefix;
    }

    private static bool IsContainerExtension(string ext) {
        return IsArchiveExtension(ext) || ext.Equals(".spd", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".spr", StringComparison.OrdinalIgnoreCase);
    }

    private static void HandleNestedArchive(string bin, string temp, string f, string relPath, string longestPrefix,
        List<string> contents, string game) {
        var file2 = Path.Combine(temp, longestPrefix.Replace("/", Path.DirectorySeparatorChar.ToString()));
        var contents2 = PAKPackHelper.GetFileContents(file2);

        var split = relPath.Split('/');
        var numPrefixFolders = longestPrefix.Split('/').Length;
        var binPath2 = string.Join("/", split.Skip(numPrefixFolders));

        var match2 = ContentsFind(contents2, binPath2);
        if (match2 != null) {
            PAKPackHelper.Replace(file2, match2, f);
            PAKPackHelper.Replace(bin, longestPrefix, file2);
        }
        else {
            // Try one more level of nesting
            var longestPrefix2 = FindBestMatch(contents2, binPath2);
            var lp2Ext = Path.GetExtension(longestPrefix2).ToLower();

            if (IsArchiveExtension(lp2Ext)) {
                var lpNoExt = Path.ChangeExtension(longestPrefix, null).Replace("/", Path.DirectorySeparatorChar.ToString());
                var lp2Normalized = longestPrefix2.Replace("/", Path.DirectorySeparatorChar.ToString());
                var file3 = Path.Combine(temp, lpNoExt, lp2Normalized);
                PAKPackHelper.Unpack(file2);
                var contents3 = PAKPackHelper.GetFileContents(file3);

                var split2 = binPath2.Split('/');
                var numPrefixFolders2 = longestPrefix2.Split('/').Length;
                var binPath3 = string.Join("/", split2.Skip(numPrefixFolders2));

                var match3 = ContentsFind(contents3, binPath3);
                if (match3 != null) {
                    PAKPackHelper.Replace(file3, match3, f);
                    PAKPackHelper.Replace(file2, longestPrefix2, file3);
                    PAKPackHelper.Replace(bin, longestPrefix, file2);
                }
            }
            else if (lp2Ext == ".spd" && (Path.GetExtension(f).ToLower() == ".dds" || Path.GetExtension(f).ToLower() == ".spdspr")) {
                PAKPackHelper.Unpack(file2);
                var lpNoExt = Path.ChangeExtension(longestPrefix, null).Replace("/", Path.DirectorySeparatorChar.ToString());
                var lp2Normalized = longestPrefix2.Replace("/", Path.DirectorySeparatorChar.ToString());
                var spdPath = Path.Combine(temp, lpNoExt, lp2Normalized);
                if (Path.GetExtension(f).ToLower() == ".dds")
                    spdUtils.replaceDDS(spdPath, f);
                else
                    spdUtils.replaceSPDKey(spdPath, f);
                ParallelLogger.Log($"[INFO] Replacing {spdPath} in {f}");
                PAKPackHelper.Replace(file2, longestPrefix2, spdPath);
                PAKPackHelper.Replace(bin, longestPrefix, file2);
            }
            else if (game != "Persona Q2" && lp2Ext == ".spr" && Path.GetExtension(f).ToLower() == ".tmx") {
                PAKPackHelper.Unpack(file2);
                var lpNoExt = Path.ChangeExtension(longestPrefix, null).Replace("/", Path.DirectorySeparatorChar.ToString());
                var lp2Normalized = longestPrefix2.Replace("/", Path.DirectorySeparatorChar.ToString());
                var sprPath = Path.Combine(temp, lpNoExt, lp2Normalized);
                sprUtils.replaceTmx(sprPath, f);
                PAKPackHelper.Replace(file2, longestPrefix2, sprPath);
                PAKPackHelper.Replace(bin, longestPrefix, file2);
            }
        }
    }

    public static long RestartWorkOf(string modDir, string game, string cpkLang) => BuildProgress.FileWork + (game == "Persona 4 Golden" ? new[] { cpkLang, "movie.cpk" }.Sum(cpk => 2 * BuildProgress.WorkOf(new FileInfo(Path.Combine(DataDir, "Original", game, cpk)))) : 0);

    public static void Restart(string modDir, bool emptySND, string game, string cpkLang, bool empty = false) {
        ParallelLogger.Log("[INFO] Deleting current mod build...");
        BuildProgress.Begin(BuildSteps.Removing, RestartWorkOf(modDir, game, cpkLang));

        // Revert appended cpks for P4G
        if (game == "Persona 4 Golden") {
            var path = Path.GetDirectoryName(modDir);
            if (path != null) {
                var origCpk = Path.Combine(DataDir, "Original", "Persona 4 Golden", cpkLang);
                var gameCpk = Path.Combine(path, cpkLang);
                if (File.Exists(origCpk) && File.Exists(gameCpk) && GetChecksumString(origCpk) != GetChecksumString(gameCpk)) {
                    ParallelLogger.Log($"[INFO] Reverting {cpkLang} back to original");
                    BuildProgress.Copy(origCpk, gameCpk, true);
                }
                var origMovie = Path.Combine(DataDir, "Original", "Persona 4 Golden", "movie.cpk");
                var gameMovie = Path.Combine(path, "movie.cpk");
                if (File.Exists(origMovie) && File.Exists(gameMovie) && GetChecksumString(origMovie) != GetChecksumString(gameMovie)) {
                    ParallelLogger.Log("[INFO] Reverting movie.cpk back to original");
                    BuildProgress.Copy(origMovie, gameMovie, true);
                }
                var data7 = Path.Combine(path, "data00007.pac");
                if (File.Exists(data7)) { ParallelLogger.Log("[INFO] Deleting data00007.pac"); File.Delete(data7); }
                var movie3 = Path.Combine(path, "movie00003.pac");
                if (File.Exists(movie3)) { ParallelLogger.Log("[INFO] Deleting movie00003.pac"); File.Delete(movie3); }
            }
        }

        if (!emptySND || game == "Persona 3 FES") {
            ParallelLogger.Log("[INFO] Keeping SND folder.");
            InstalledFiles.Remove($"{game} SND");
            if (Directory.Exists(modDir)) {
                foreach (var dir in Directory.GetDirectories(modDir)) {
                    if (!Path.GetFileName(dir).Equals("snd", StringComparison.OrdinalIgnoreCase) && !IrxPlugins.IsPluginFolder(dir, game))
                        DeleteDirectory(dir);
                }
                foreach (var file in Directory.GetFiles(modDir)) {
                    var ext = Path.GetExtension(file).ToLower();
                    if (ext is not (".elf" or ".iso" or ".chd") && !(game == "Persona 3 FES" && IsDiscFile(file)))
                        File.Delete(file);
                }
            }
        }
        else {
            if (Directory.Exists(modDir))
                DeleteDirectory(modDir);
            Directory.CreateDirectory(modDir);
        }

        if ((game == "Persona Q2" || game == "Persona Q") && empty) {
            File.Create(Path.Combine(modDir, "dummy.txt")).Dispose();
            MakeCpk(modDir);
        }
    }

    private static List<string> FindSoundFiles(string modDir) => Directory.GetDirectories(modDir).Where(dir => Path.GetFileName(dir).Equals("snd", StringComparison.OrdinalIgnoreCase)).SelectMany(dir => Directory.GetFiles(dir, "*", SearchOption.AllDirectories)).ToList();

    public static Dictionary<string, InstalledFiles.Stamp> StampSoundFiles(string modDir) => FindSoundFiles(modDir).ToDictionary(file => file, InstalledFiles.StampOf);

    public static void RecordSoundFiles(string modDir, string game, Dictionary<string, InstalledFiles.Stamp> before) => InstalledFiles.Record($"{game} SND", modDir, FindSoundFiles(modDir).Where(file => before.GetValueOrDefault(file) != InstalledFiles.StampOf(file)));

    public static string GetChecksumString(string filePath) => BuildProgress.HashOf(filePath, HashAlgorithmName.MD5);

    public static bool MakeCpk(string modDir) {
        var extension = Path.GetFileName(modDir) == "PATCH1" ? "CPK" : "cpk";
        var cpkPath = $"{modDir}.{extension}";
        ParallelLogger.Log($"[INFO] Building {Path.GetFileName(cpkPath)}...");
        try {
            CpkWriter.Write(modDir, cpkPath);
            return true;
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Failed to build {cpkPath}! ({ex.Message})");
            return false;
        }
    }

    public static long TextureWorkOf(List<string> mods) => mods.Sum(mod => BuildProgress.WorkOf(FileManagement.ResolveCase(mod, "texture_override")));

    public static void LoadTextures(List<string> mods, string texturesDir, string game) {
        var copied = new List<string>();
        InstalledFiles.Remove($"{game} textures");
        BuildProgress.Begin(BuildSteps.Textures, TextureWorkOf(mods));
        foreach (var dir in mods) {
            ParallelLogger.Log($"[INFO] Searching for textures in {dir}...");
            var texFolder = FileManagement.ResolveCase(dir, "texture_override");
            if (!Directory.Exists(texFolder)) {
                ParallelLogger.Log($"[INFO] No textures folder found in {dir}");
                continue;
            }
            foreach (var texture in Directory.GetFiles(texFolder, "*", SearchOption.AllDirectories)) {
                var relPath = Path.GetRelativePath(texFolder, texture);
                var destPath = Path.Combine(texturesDir, relPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                BuildProgress.Copy(texture, destPath, true);
                BuildProgress.Add(BuildProgress.FileWork);
                copied.Add(destPath);
                ParallelLogger.Log($"[INFO] Copied over {Path.GetFileName(texture)} to {destPath}");
            }
        }
        if (copied.Count > 0) InstalledFiles.Record($"{game} textures", texturesDir, copied);
    }

    public static long FmvWorkOf(List<string> mods) => mods.Sum(mod => BuildProgress.WorkOf(FileManagement.ResolveCase(mod, "FMV")));

    public static void LoadFMVs(List<string> mods, string modDir) {
        var copiedFmvs = new List<string>();
        BuildProgress.Begin(BuildSteps.Movies, FmvWorkOf(mods));
        foreach (var dir in mods) {
            var fmvDir = FileManagement.ResolveCase(dir, "FMV");
            if (!Directory.Exists(fmvDir)) continue;
            var destFmvDir = FileManagement.ResolveCase(modDir, "FMV");
            Directory.CreateDirectory(destFmvDir);

            foreach (var fmv in FileManagement.FindFiles(fmvDir, "*.pmsf", false)) {
                copiedFmvs.Add(Path.GetFileName(fmv));
                var destFmv = Path.Combine(destFmvDir, Path.GetFileName(fmv));
                try {
                    BuildProgress.Copy(fmv, destFmv, true);
                    BuildProgress.Add(BuildProgress.FileWork);
                    ParallelLogger.Log($"[INFO] Copying {fmv} over {destFmv}");
                }
                catch (Exception ex) {
                    ParallelLogger.Log($"[ERROR] Unable to copy {fmv} to {destFmv}: {ex.Message}");
                }
            }
        }
        var fmvOutputDir = FileManagement.ResolveCase(modDir, "FMV");
        if (Directory.Exists(fmvOutputDir)) {
            foreach (var file in Directory.EnumerateFiles(fmvOutputDir).Where(f => !copiedFmvs.Contains(Path.GetFileName(f)))) {
                try {
                    File.Delete(file);
                    ParallelLogger.Log($"[INFO] Deleting unwanted FMV {file}");
                }
                catch (Exception ex) {
                    ParallelLogger.Log($"[ERROR] Unable to delete unwanted FMV {file}: {ex.Message}");
                }
            }
        }
    }
}
