using System;
using System.IO;
using System.Linq;
using AemulusModManager.Utilities.Chd;
using DiscUtils.Iso9660;
using DiscUtils.Streams;

namespace AemulusModManager.Utilities;

public static class DiscFiles {
    private const int CvmHeaderSize = 0x1800;

    public static Stream Open(string path) => ChdStream.IsChd(path) ? new ChdStream(path) : File.OpenRead(path);

    public static int Extract(string isoPath, string outputDir, Func<string, bool> isWanted) {
        using var stream = Open(isoPath);
        return Extract(stream, outputDir, isWanted);
    }

    public static int ExtractCvm(string isoPath, string cvmName, string outputDir, Func<string, bool> isWanted) {
        using var stream = Open(isoPath);
        using var disc = new CDReader(stream, true);
        var name = disc.GetFiles(@"\").FirstOrDefault(file => ToRelativePath(file).Equals(cvmName, StringComparison.OrdinalIgnoreCase));
        if (name == null) return 0;
        using var cvm = disc.OpenFile(name, FileMode.Open, FileAccess.Read);
        using var content = new SubStream(cvm, CvmHeaderSize, cvm.Length - CvmHeaderSize);
        return Extract(content, outputDir, isWanted);
    }

    private static int Extract(Stream stream, string outputDir, Func<string, bool> isWanted) {
        using var disc = new CDReader(stream, true);
        var count = 0;
        var files = disc.GetFiles(@"\", "*.*", SearchOption.AllDirectories).Where(file => isWanted(ToRelativePath(file))).ToList();
        BuildProgress.Begin(BuildSteps.Unpacking, BuildProgress.IsRunning ? files.Sum(file => disc.GetFileLength(file) + BuildProgress.FileWork) : 0);
        foreach (var file in files) {
            var relativePath = ToRelativePath(file);
            var target = Path.Combine(outputDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = disc.OpenFile(file, FileMode.Open, FileAccess.Read);
            using var output = File.Create(target);
            BuildProgress.CopyTo(input, output);
            BuildProgress.Add(BuildProgress.FileWork);
            count++;
        }
        return count;
    }

    private static string ToRelativePath(string discPath) => discPath.Split(';')[0].TrimEnd('.').Trim('\\').Replace('\\', Path.DirectorySeparatorChar);
}
