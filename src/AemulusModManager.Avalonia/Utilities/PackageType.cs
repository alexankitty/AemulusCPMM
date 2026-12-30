using System;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record PackageType(string Name, string Description, bool HasPlugins = false) {
    public static readonly PackageType Legacy = new("Legacy", "Works without the IRX loader");
    public static readonly PackageType Irx = new("IRX", "IRX plugins", HasPlugins: true);
    public static readonly PackageType IrxWithFiles = new("IRX + HostFS", "IRX plugins and game files", HasPlugins: true);

    public static PackageType Find(string package, string gameId) {
        var pluginDir = FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);
        if (!Directory.Exists(pluginDir)) return Legacy;
        return Directory.GetDirectories(package).Any(folder => !Path.GetFileName(folder).Equals(IrxRelease.FolderName, StringComparison.OrdinalIgnoreCase) && !FileManagement.IsVersionControl(Path.GetFileName(folder)) && Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any()) ? IrxWithFiles : Irx;
    }
}
