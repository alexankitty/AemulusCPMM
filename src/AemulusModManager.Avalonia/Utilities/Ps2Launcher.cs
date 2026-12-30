using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class Ps2Launcher {
    public const string ProgramName = "irxme.elf";

    public static bool Install(IrxRelease loader, string folder) {
        if (!loader.HasLauncher) {
            ParallelLogger.Log($"[WARNING] The IRX loader you added has no {ProgramName}, so the game has to be started with Neutrino's own options. Click Install/Update IRX Loader in config to add a newer release for Aemulus.");
            return false;
        }
        File.Copy(loader.LauncherPath, FileManagement.ResolveCase(folder, ProgramName), true);
        return true;
    }

    public static bool IsDrive(string folder) => DriveInfo.GetDrives().Any(drive => Path.TrimEndingDirectorySeparator(drive.RootDirectory.FullName) == Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
}
