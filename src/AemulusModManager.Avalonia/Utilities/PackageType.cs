using System;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record PackageType(string Name, string Description, bool HasPlugins = false) {
    public static readonly PackageType Legacy = new("Legacy", "Only has files and patches, which work without the IRX loader");
    public static readonly PackageType Irx = new("IRX", "Has plugins for the IRX loader", HasPlugins: true);
    public static readonly PackageType IrxWithFiles = new("IRX + HostFS", "Has plugins for the IRX loader, and files that are built like any other package's", HasPlugins: true);

    public static PackageType Find(string package, string gameId) {
        var pluginDir = FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);
        if (!Directory.Exists(pluginDir)) return Legacy;
        return Directory.GetDirectories(package).Any(folder => !Path.GetFileName(folder).Equals(IrxRelease.FolderName, StringComparison.OrdinalIgnoreCase) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any()) ? IrxWithFiles : Irx;
    }
}
