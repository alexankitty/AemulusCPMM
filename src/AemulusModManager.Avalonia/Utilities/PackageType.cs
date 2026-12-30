using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record PackageType(string Name, string Description, bool HasPlugins = false, bool IsOutdated = false) {
    private const string OldLibrary = "p3sdk";
    private const string OldFolder = "p3irx";

    public static readonly PackageType Legacy = new("Legacy", "Only has files and patches, which work without the IRX loader");
    public static readonly PackageType Irx = new("IRX", "Has plugins for the IRX loader", HasPlugins: true);
    public static readonly PackageType IrxWithFiles = new("IRX + files", "Has plugins for the IRX loader, and files that are built like any other package's", HasPlugins: true);
    public static readonly PackageType OldIrx = new("Old IRX", "Its plugins are for the older p3irx loader and won't be used. It needs an updated version", IsOutdated: true);

    public static readonly string[] PluginFolders = { IrxRelease.FolderName, OldFolder };

    public static PackageType Find(string package, string gameId) {
        var pluginDir = FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);
        if (!Directory.Exists(pluginDir))
            return FindPlugins(FileManagement.ResolveCase(package, OldFolder)).Any() ? OldIrx : Legacy;
        if (FindPlugins(pluginDir).Any(plugin => new IrxModule(plugin).Imports.Contains(OldLibrary))) return OldIrx;
        return Directory.GetDirectories(package).Any(folder => !PluginFolders.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any()) ? IrxWithFiles : Irx;
    }

    private static IEnumerable<string> FindPlugins(string folder) => Directory.Exists(folder) ? FileManagement.FindFiles(folder, "*.irx") : [];
}
