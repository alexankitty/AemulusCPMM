using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;
using CriFsV2Lib;
using CriFsV2Lib.Definitions;
using CriFsV2Lib.Definitions.Structs;
using CriFsV2Lib.Definitions.Interfaces;
using CriFsV2Lib.Definitions.Utilities;
using CriFsV2Lib.Encryption.Game;

namespace AemulusModManager;

public static class PacUnpacker {
    internal class FileToExtract : IBatchFileExtractorItem {
        public string FullPath { get; set; }
        public CpkFile File { get; set; }
        public FileToExtract(string fullPath, CpkFile file) {
            FullPath = fullPath;
            File = file;
        }
    }

    private static readonly HashSet<string> P3FExtensions = new(StringComparer.OrdinalIgnoreCase) { ".BIN", ".PAK", ".PAC", ".TBL", ".SPR", ".BF", ".BMD", ".PM1", ".FPC" };

    private static string AppDir => AppPaths.ExeDir;
    private static string DataDir => AppPaths.DataDir;

    // P1PSP
    public static async Task<bool> UnzipAndUnBin(string iso) {
        var outputDir = Path.Combine(DataDir, "Original", "Persona 1 (PSP)");
        Directory.CreateDirectory(outputDir);
        if (!File.Exists(iso)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {iso}. Please correct the file path in config.");
            return false;
        }

        ParallelLogger.Log($"[INFO] Extracting files from {iso}");
        await Task.Run(() => DiscFiles.Extract(iso, outputDir, _ => true));

        var ebootPath = Path.Combine(outputDir, "PSP_GAME", "SYSDIR", "EBOOT.BIN");
        var ebootEncPath = Path.Combine(outputDir, "PSP_GAME", "SYSDIR", "EBOOT_ENC.BIN");

        if (File.Exists(ebootPath)) {
            File.Move(ebootPath, ebootEncPath, true);

            ParallelLogger.Log("[INFO] Decrypting EBOOT.BIN");
            await RunProcess(ExternalTools.DecEboot, $"\"{ebootEncPath}\" \"{ebootPath}\"");
            if (File.Exists(ebootPath))
                File.Delete(ebootEncPath);
            else {
                ParallelLogger.Log("[WARNING] EBOOT.BIN could not be decrypted. Copy decrypted EBOOT.BIN manually.");
                File.Move(ebootEncPath, ebootPath, true);
            }
        }

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P3F
    public static async Task<bool> Unzip(string iso) {
        if (!File.Exists(iso)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {iso}. Please correct the file path in config.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 3 FES");
        Directory.CreateDirectory(outputDir);

        foreach (var folder in new[] { "BTL", "DATA" }) {
            ParallelLogger.Log($"[INFO] Extracting base files from {folder}.CVM in {iso}");
            var count = await Task.Run(() => DiscFiles.ExtractCvm(iso, $"{folder}.CVM", Path.Combine(outputDir, folder), file => P3FExtensions.Contains(Path.GetExtension(file))));
            if (count == 0)
                ParallelLogger.Log($"[ERROR] No base files found in {folder}.CVM. Check that the ISO is Persona 3 FES");
        }

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P3P
    public static async Task<bool> UnzipAndUnpackCPK(string iso) {
        var outputDir = Path.Combine(DataDir, "Original", "Persona 3 Portable");
        Directory.CreateDirectory(outputDir);
        if (!File.Exists(iso)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {iso}. Please correct the file path in config.");
            return false;
        }

        ParallelLogger.Log($"[INFO] Extracting umd0.cpk from {iso}");
        await Task.Run(() => DiscFiles.Extract(iso, outputDir, file => file.Equals(Path.Combine("PSP_GAME", "USRDIR", "umd0.cpk"), StringComparison.OrdinalIgnoreCase)));

        var csvPath = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_umd0.csv");
        var umd0Path = Path.Combine(outputDir, "PSP_GAME", "USRDIR", "umd0.cpk");

        if (File.Exists(csvPath) && File.Exists(umd0Path)) {
            var fileList = File.ReadAllLines(csvPath);
            ParallelLogger.Log("[INFO] Extracting files from umd0.cpk");
            CriFsUnpack(umd0Path, outputDir, fileList);
        }
        else {
            ParallelLogger.Log("[ERROR] Couldn't find umd0.cpk or filter CSV.");
        }

        ExtractWantedFiles(Path.Combine(outputDir, "data"));

        // Cleanup extracted ISO structure
        var pspGameDir = Path.Combine(outputDir, "PSP_GAME");
        if (Directory.Exists(pspGameDir))
            Directory.Delete(pspGameDir, true);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P4G
    public static bool Unpack(string directory, string cpk) {
        var outputDir = Path.Combine(DataDir, "Original", "Persona 4 Golden");
        Directory.CreateDirectory(outputDir);
        if (!Directory.Exists(directory)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {directory}. Please correct the file path in config.");
            return false;
        }

        List<string> pacs = new();
        switch (cpk) {
            case "data_e.cpk":
                pacs.Add("data00004.pac");
                pacs.Add("data_e.cpk");
                break;
            case "data.cpk":
                pacs.Add("data00000.pac");
                pacs.Add("data00001.pac");
                pacs.Add("data00003.pac");
                pacs.Add("data.cpk");
                break;
            case "data_k.cpk":
                pacs.Add("data00005.pac");
                pacs.Add("data_k.cpk");
                break;
            case "data_c.cpk":
                pacs.Add("data00006.pac");
                pacs.Add("data_c.cpk");
                break;
        }

        if (!ExternalTools.IsAvailable(ExternalTools.Preappfile))
            return false;

        List<string> globs = new() { "*[!0-9].bin", "*2[0-1][0-9].bin", "*.arc", "*.pac", "*.pack", "*.bf", "*.bmd", "*.pm1" };
        BuildProgress.Begin(BuildSteps.Unpacking, pacs.Count * globs.Count * BuildProgress.ScriptWork);
        foreach (var pac in pacs) {
            ParallelLogger.Log($"[INFO] Unpacking files for {pac}...");
            foreach (var glob in globs) {
                BuildProgress.Add(BuildProgress.ScriptWork);
                var args = new[] { "-i", FileManagement.ResolveCase(directory, pac), "-o", Path.Combine(outputDir, Path.GetFileNameWithoutExtension(pac)), "--unpack-filter", glob };
                ExternalTools.Run(ExternalTools.Preappfile, args, text => ParallelLogger.Log($"[INFO] {text}"));
            }
        }

        foreach (var pac in pacs) {
            var pacDir = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(pac));
            ExtractWantedFiles(pacDir);
        }

        // Backup CPK
        foreach (var cpkFile in new[] { cpk, "movie.cpk" }) {
            var srcPath = FileManagement.ResolveCase(directory, cpkFile);
            var dstPath = Path.Combine(outputDir, cpkFile);
            if (File.Exists(srcPath) && !File.Exists(dstPath)) {
                ParallelLogger.Log($"[INFO] Backing up {cpkFile}");
                BuildProgress.Begin(BuildSteps.Unpacking, new FileInfo(srcPath).Length);
                BuildProgress.Copy(srcPath, dstPath, true);
            }
        }

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P5
    public static async Task<bool> UnpackP5CPK(string directory) {
        if (!Directory.Exists(directory)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {directory}. Please correct the file path in config.");
            return false;
        }

        // Handle split ps3.cpk
        var ps3Cpk = FileManagement.ResolveCase(directory, "ps3.cpk");
        if (!File.Exists(ps3Cpk) &&
            File.Exists(FileManagement.ResolveCase(directory, "ps3.cpk.66600")) &&
            File.Exists(FileManagement.ResolveCase(directory, "ps3.cpk.66601")) &&
            File.Exists(FileManagement.ResolveCase(directory, "ps3.cpk.66602"))) {
            ParallelLogger.Log("[INFO] Combining ps3.cpk parts");
            using var output = File.Create(ps3Cpk);
            foreach (var part in new[] { "ps3.cpk.66600", "ps3.cpk.66601", "ps3.cpk.66602" }) {
                using var input = File.OpenRead(FileManagement.ResolveCase(directory, part));
                await input.CopyToAsync(output);
            }
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 5");
        Directory.CreateDirectory(outputDir);

        var dataCsv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_data.csv");
        var ps3Csv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_ps3.csv");

        if (!File.Exists(dataCsv) || !File.Exists(ps3Csv)) {
            ParallelLogger.Log("[ERROR] Couldn't find CSV files used for unpacking in Dependencies/FilteredCpkCsv");
            return false;
        }

        var dataCpk = FileManagement.ResolveCase(directory, "data.cpk");
        if (File.Exists(dataCpk)) {
            ParallelLogger.Log("[INFO] Extracting data.cpk");
            CriFsUnpack(dataCpk, outputDir, File.ReadAllLines(dataCsv));
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find data.cpk in {directory}.");

        if (File.Exists(ps3Cpk)) {
            ParallelLogger.Log("[INFO] Extracting ps3.cpk");
            CriFsUnpack(ps3Cpk, outputDir, File.ReadAllLines(ps3Csv));
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find ps3.cpk in {directory}.");

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P5R (PS4)
    public static async Task<bool> UnpackP5RCPKs(string directory, string language, string version) {
        if (!Directory.Exists(directory)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {directory}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 5 Royal (PS4)");
        Directory.CreateDirectory(outputDir);

        var dataCsv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_dataR.csv");
        var ps4Csv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_ps4R.csv");

        if (!File.Exists(dataCsv) || !File.Exists(ps4Csv)) {
            ParallelLogger.Log("[ERROR] Couldn't find CSV files used for unpacking in Dependencies/FilteredCpkCsv");
            return false;
        }

        var dataRCpk = FileManagement.ResolveCase(directory, "dataR.cpk");
        if (File.Exists(dataRCpk)) {
            ParallelLogger.Log("[INFO] Extracting dataR.cpk");
            CriFsUnpack(dataRCpk, outputDir, File.ReadAllLines(dataCsv));
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find dataR.cpk in {directory}.");

        var ps4RCpk = FileManagement.ResolveCase(directory, "ps4R.cpk");
        if (File.Exists(ps4RCpk)) {
            ParallelLogger.Log("[INFO] Extracting ps4R.cpk");
            CriFsUnpack(ps4RCpk, outputDir, File.ReadAllLines(ps4Csv));
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find ps4R.cpk in {directory}.");

        // Localized CPK
        if (language != "English") {
            var localizedCpk = language switch {
                "French" => "dataR_F.cpk",
                "Italian" => "dataR_I.cpk",
                "German" => "dataR_G.cpk",
                "Spanish" => "dataR_S.cpk",
                _ => ""
            };
            if (!string.IsNullOrEmpty(localizedCpk)) {
                var localizedCsv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_dataR_Localized.csv");
                if (File.Exists(localizedCsv)) {
                    var fullPath = FileManagement.ResolveCase(directory, localizedCpk);
                    if (File.Exists(fullPath)) {
                        ParallelLogger.Log($"[INFO] Extracting {localizedCpk}");
                        CriFsUnpack(fullPath, outputDir, File.ReadAllLines(localizedCsv));
                    }
                    else
                        ParallelLogger.Log($"[ERROR] Couldn't find {localizedCpk} in {directory}.");
                }
            }
        }

        // Patch files for >= 1.02
        if (version == ">= 1.02") {
            var patchCsv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_patch2R.csv");
            if (File.Exists(patchCsv)) {
                var patchCpk = FileManagement.ResolveCase(directory, "patch2R.cpk");
                if (File.Exists(patchCpk)) {
                    ParallelLogger.Log("[INFO] Extracting patch2R.cpk");
                    CriFsUnpack(patchCpk, outputDir, File.ReadAllLines(patchCsv));
                }
                else
                    ParallelLogger.Log($"[ERROR] Couldn't find patch2R.cpk in {directory}.");

                if (language != "English") {
                    var patchSuffix = language switch {
                        "French" => "_F",
                        "Italian" => "_I",
                        "German" => "_G",
                        "Spanish" => "_S",
                        _ => ""
                    };
                    if (!string.IsNullOrEmpty(patchSuffix)) {
                        var localPatchCsv = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", $"filtered_patch2R{patchSuffix}.csv");
                        var localPatchCpk = FileManagement.ResolveCase(directory, $"patch2R{patchSuffix}.cpk");
                        if (File.Exists(localPatchCsv) && File.Exists(localPatchCpk)) {
                            ParallelLogger.Log($"[INFO] Extracting patch2R{patchSuffix}.cpk");
                            CriFsUnpack(localPatchCpk, outputDir, File.ReadAllLines(localPatchCsv));
                        }
                    }
                }
            }
        }

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P5R Switch
    public static async Task<bool> UnpackP5RSwitchCPKs(string directory, string language) {
        if (!Directory.Exists(directory)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {directory}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 5 Royal (Switch)");
        Directory.CreateDirectory(outputDir);

        var patch1 = FileManagement.ResolveCase(directory, "PATCH1.CPK");
        if (File.Exists(patch1)) {
            ParallelLogger.Log("[INFO] Extracting PATCH1.CPK");
            CriFsUnpack(patch1, outputDir);
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find PATCH1.CPK in {directory}.");

        var allUseu = FileManagement.ResolveCase(directory, "ALL_USEU.CPK");
        if (File.Exists(allUseu)) {
            ParallelLogger.Log("[INFO] Extracting ALL_USEU.CPK (This will take awhile)");
            CriFsUnpack(allUseu, outputDir);
        }
        else
            ParallelLogger.Log($"[ERROR] Couldn't find ALL_USEU.CPK in {directory}.");

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P5R PC
    public static async Task<bool> UnpackP5RPCCPKs(string directory, string language) {
        if (!Directory.Exists(directory)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {directory}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 5 Royal (PC)");
        Directory.CreateDirectory(outputDir);

        var localCpk = language switch {
            "French" => "FR.CPK",
            "Italian" => "IT.CPK",
            "German" => "DE.CPK",
            "Spanish" => "ES.CPK",
            _ => "EN.CPK"
        };
        foreach (var name in new[] { "BASE.CPK", localCpk }) {
            var cpk = FileManagement.ResolveCase(directory, name);
            if (File.Exists(cpk)) {
                ParallelLogger.Log($"[INFO] Extracting {name} (This will take awhile)");
                CriFsUnpack(cpk, outputDir);
            }
            else
                ParallelLogger.Log($"[ERROR] Couldn't find {name} in {directory}.");
        }

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // P4G Vita
    public static async Task<bool> UnpackP4GCPK(string cpk) {
        if (!File.Exists(cpk)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {cpk}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona 4 Golden (Vita)");
        Directory.CreateDirectory(outputDir);

        var csvPath = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_p4gdata.csv");
        if (!File.Exists(csvPath)) {
            ParallelLogger.Log("[ERROR] Couldn't find CSV file used for unpacking in Dependencies/FilteredCpkCsv");
            return false;
        }

        ParallelLogger.Log("[INFO] Extracting data.cpk");
        CriFsUnpack(cpk, outputDir, File.ReadAllLines(csvPath));

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // PQ
    public static async Task<bool> UnpackPQCPK(string cpk) {
        if (!File.Exists(cpk)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {cpk}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona Q");
        Directory.CreateDirectory(outputDir);

        var csvPath = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_data_pq.csv");
        if (!File.Exists(csvPath)) {
            ParallelLogger.Log("[ERROR] Couldn't find CSV file used for unpacking in Dependencies/FilteredCpkCsv");
            return false;
        }

        ParallelLogger.Log("[INFO] Extracting data.cpk");
        CriFsUnpack(cpk, outputDir, File.ReadAllLines(csvPath));

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    // PQ2
    public static async Task<bool> UnpackPQ2CPK(string cpk) {
        if (!File.Exists(cpk)) {
            ParallelLogger.Log($"[ERROR] Couldn't find {cpk}. Please correct the file path.");
            return false;
        }

        var outputDir = Path.Combine(DataDir, "Original", "Persona Q2");
        Directory.CreateDirectory(outputDir);

        var csvPath = Path.Combine(AppDir, "Dependencies", "FilteredCpkCsv", "filtered_data_pq2.csv");
        if (!File.Exists(csvPath)) {
            ParallelLogger.Log("[ERROR] Couldn't find CSV file used for unpacking in Dependencies/FilteredCpkCsv");
            return false;
        }

        ParallelLogger.Log("[INFO] Extracting data.cpk");
        CriFsUnpack(cpk, outputDir, File.ReadAllLines(csvPath));

        ExtractWantedFiles(outputDir);

        ParallelLogger.Log("[INFO] Finished unpacking base files!");
        return true;
    }

    private static void CriFsUnpack(string cpk, string dir, string[]? fileList = null) {
        using var fileStream = new FileStream(cpk, System.IO.FileMode.Open, FileAccess.Read);
        using var reader = CriFsLib.Instance.CreateCpkReader(fileStream, true);
        var files = reader.GetFiles();
        fileStream.Close();

        bool extractAll = fileList == null;
        var queued = 0;
        using var extractor = CriFsLib.Instance.CreateBatchExtractor<FileToExtract>(cpk, P5RCrypto.DecryptionFunction);
        for (int x = 0; x < files.Length; x++) {
            string filePath = string.IsNullOrEmpty(files[x].Directory)
                ? files[x].FileName
                : $"{files[x].Directory}/{files[x].FileName}";

            if (extractAll || fileList!.Contains(filePath)) {
                extractor.QueueItem(new FileToExtract(Path.Combine(dir, filePath), files[x]));
                queued++;
                ParallelLogger.Log($"[INFO] Extracting {filePath}");
            }
        }

        BuildProgress.Begin(BuildSteps.Unpacking, queued * BuildProgress.FileWork);
        var waiting = Task.Run(() => extractor.WaitForCompletion());
        while (Task.WaitAny(new[] { waiting }, 100) < 0) BuildProgress.Reach(extractor.ItemsProcessed * BuildProgress.FileWork);
        waiting.GetAwaiter().GetResult();
        ArrayRental.Reset();
    }

    private static void ExtractWantedFiles(string directory, bool isNested = false) {
        if (!Directory.Exists(directory))
            return;

        if (!PAKPackHelper.IsAvailable()) {
            ParallelLogger.Log("[WARNING] PAKPack not found, skipping archive extraction. Some files may be missing.");
            return;
        }

        var extensions = new[] { ".arc", ".bin", ".pac", ".pak", ".abin", ".gsd", ".tpc" };
        var files = Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
            .Where(s => extensions.Any(ext => s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));

        if (!isNested) BuildProgress.Begin(BuildSteps.Unpacking, files.Count() * BuildProgress.ToolWork);
        foreach (string file in files) {
            if (!isNested) BuildProgress.Add(BuildProgress.ToolWork);
            List<string> contents = PAKPackHelper.GetFileContents(file).Select(x => x.ToLower()).ToList();
            bool containersFound = contents.Exists(x =>
                x.EndsWith(".bin") || x.EndsWith(".pac") || x.EndsWith(".pak") ||
                x.EndsWith(".abin") || x.EndsWith(".arc"));

            if (contents.Exists(x =>
                x.EndsWith(".bf") || x.EndsWith(".bmd") || x.EndsWith(".pm1") ||
                x.EndsWith(".dat") || x.EndsWith(".ctd") || x.EndsWith(".ftd") ||
                x.EndsWith(".spd") || x.EndsWith(".acb") || x.EndsWith(".awb") || containersFound)) {
                ParallelLogger.Log($"[INFO] Unpacking {file}");
                PAKPackHelper.Unpack(file);

                if (containersFound)
                    ExtractWantedFiles(Path.Combine(
                        Path.GetDirectoryName(file)!,
                        Path.GetFileNameWithoutExtension(file)), true);
            }
        }
    }

    private static Task RunProcess(string fileName, string arguments) => Task.Run(() => ExternalTools.Run(fileName, arguments));
}
