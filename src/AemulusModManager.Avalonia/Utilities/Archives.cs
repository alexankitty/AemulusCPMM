using System;
using System.IO;
using System.Linq;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace AemulusModManager.Utilities;

public static class Archives {
    private static readonly ExtractionOptions Options = new() { Overwrite = true, PreserveFileTime = true };

    static Archives() => DictionarySizeLimits.Lzma = DictionarySizeLimits.Lzma2 = DictionarySizeLimits.Ppmd = DictionarySizeLimits.Rar5 = 256L << 20;

    public static bool IsArchive(string file) => Path.GetExtension(file).ToLowerInvariant() is ".7z" or ".rar" or ".zip";

    public static bool Extract(string archivePath, string outputDir) {
        try {
            Directory.CreateDirectory(outputDir);
            var progress = new ProgressLog($"Extracting {Path.GetFileName(archivePath)}");
            using var archive = ArchiveFactory.OpenArchive(archivePath, new ReaderOptions { Progress = progress });
            progress.Total = archive.Entries.Sum(entry => entry.Size);
            if (archive.IsSolid || archive.Type == ArchiveType.SevenZip) {
                using var reader = archive.ExtractAllEntries();
                while (reader.MoveToNextEntry()) {
                    if (reader.Entry.IsDirectory) continue;
                    reader.WriteEntryToFile(PrepareTarget(outputDir, reader.Entry), Options);
                    progress.Add(reader.Entry.Size);
                }
            }
            else {
                foreach (var entry in archive.Entries.Where(entry => !entry.IsDirectory)) {
                    entry.WriteToFile(PrepareTarget(outputDir, entry), Options);
                    progress.Add(entry.Size);
                }
            }
            return true;
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Couldn't extract {archivePath} ({ex.Message})");
            return false;
        }
    }

    private static string PrepareTarget(string outputDir, IEntry entry) {
        var root = Path.GetFullPath(outputDir);
        var target = Path.GetFullPath(Path.Combine(root, entry.Key!.Replace('\\', '/').TrimStart('/')));
        if (!target.StartsWith(root + Path.DirectorySeparatorChar))
            throw new InvalidDataException($"{entry.Key} points outside of the package");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return target;
    }
}
