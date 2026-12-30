using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AemulusModManager.Avalonia.Utilities.FileMerging;

public sealed class MergedScripts : IDisposable {
    private static readonly string Root = Path.Combine(AppPaths.DataDir, "MergedScripts");
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private int _folderCount;

    public MergedScripts() => Dispose();

    public string AddFolder() => Directory.CreateDirectory(Path.Combine(Root, $"{++_folderCount}")).FullName;

    public static string CopyFile(string file, string copy) {
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(file, copy, true);
        File.SetAttributes(copy, FileAttributes.Normal);
        return copy;
    }

    public void Add(string packageFile, string mergedFile) => _files[packageFile] = mergedFile;

    public string Find(string packageFile) => _files.GetValueOrDefault(packageFile, packageFile);

    public IEnumerable<string> FindNew(string package) => _files.Keys.Where(file => !Path.GetRelativePath(package, file).StartsWith("..") && !File.Exists(file));

    public void Dispose() {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
