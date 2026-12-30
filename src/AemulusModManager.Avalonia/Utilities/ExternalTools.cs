using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class ExternalTools {
    private static readonly string[] SevenZipNames = { "7z", "7zz", "7za" };

    public static string AtlusScriptCompiler => PathOf("AtlusScriptCompiler", "AtlusScriptCompiler");
    public static string PM1MessageScriptEditor => PathOf("AtlusPM1MessageScriptEditor", "AtlusPM1MessageScriptEditor");
    public static string PAKPack => PathOf("AtlusFileSystemLibrary", "PAKPack");
    public static string Preappfile => PathOf("preappfile", "preappfile");
    public static string AcbEditor => PathOf("AcbEditor", "AcbEditor");
    public static string SpdPatcher => PathOf("P5-SPD-Patcher", "SPDPatcher");
    public static string RdbTool => PathOf("rdb_tool", "rdb_tool");
    public static string AwbUnpacker => PathOf("AWBTools", "AWB_unpacker");
    public static string AwbRepacker => PathOf("AWBTools", "AWB_repacker");
    public static string DecEboot => PathOf("deceboot", "deceboot");

    private static string ExecutableName(string name) => OperatingSystem.IsWindows() ? $"{name}.exe" : name;

    private static string PathOf(string folder, string name) => Path.Combine(AppPaths.ExeDir, "Dependencies", folder, ExecutableName(name));

    public static string? FindInPath(params string[] names) {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return names.SelectMany(name => folders.Select(folder => Path.Combine(folder, ExecutableName(name)))).FirstOrDefault(File.Exists);
    }

    public static string? FindSevenZip() {
        var sevenZip = SevenZipNames.Select(name => PathOf("7z", name)).FirstOrDefault(File.Exists) ?? FindInPath(SevenZipNames);
        if (sevenZip == null)
            ParallelLogger.Log("[ERROR] Couldn't find 7z. Please install p7zip or 7zip.");
        return sevenZip;
    }

    public static bool IsAvailable(string tool) {
        if (File.Exists(tool)) return true;
        var hint = OperatingSystem.IsWindows() ? "Please check if it was blocked by your anti-virus." : "Please reinstall Aemulus.";
        ParallelLogger.Log($"[ERROR] Couldn't find {tool}. {hint}");
        return false;
    }

    public static int Run(string tool, string args, Action<string>? onOutput = null, string? workingDir = null) {
        var info = new ProcessStartInfo(tool, args);
        return Run(info, onOutput, workingDir);
    }

    public static int Run(string tool, IEnumerable<string> args, Action<string>? onOutput = null, string? workingDir = null) {
        var info = new ProcessStartInfo(tool);
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        return Run(info, onOutput, workingDir);
    }

    private static int Run(ProcessStartInfo info, Action<string>? onOutput, string? workingDir) {
        if (!IsAvailable(info.FileName)) return -1;
        var name = Path.GetFileNameWithoutExtension(info.FileName);
        info.CreateNoWindow = true;
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.WorkingDirectory = workingDir ?? "";

        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => {
            if (!string.IsNullOrWhiteSpace(e.Data)) onOutput?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) => {
            if (!string.IsNullOrWhiteSpace(e.Data)) ParallelLogger.Log($"[WARNING] {name}: {e.Data}");
        };
        try {
            process.Start();
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Couldn't run {info.FileName} ({ex.Message})");
            return -1;
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        if (process.ExitCode != 0)
            ParallelLogger.Log($"[WARNING] {name} exited with code {process.ExitCode}");
        return process.ExitCode;
    }

    public static void RunPrebuild(string mod) {
        var isWindows = OperatingSystem.IsWindows();
        var script = FileManagement.ResolveCase(mod, isWindows ? "prebuild.bat" : "prebuild.sh");
        if (!File.Exists(script)) {
            if (!isWindows && File.Exists(FileManagement.ResolveCase(mod, "prebuild.bat")))
                ParallelLogger.Log($"[WARNING] {mod} only has a prebuild.bat, which needs Windows. Skipping it...");
            return;
        }
        if (new FileInfo(script).Length == 0) return;

        ParallelLogger.Log($"[INFO] Running {script}...");
        var folder = Path.GetFullPath(mod);
        if (isWindows)
            Run(Path.GetFullPath(script), "", workingDir: folder);
        else
            Run("/bin/sh", new[] { Path.GetFullPath(script) }, workingDir: folder);
        ParallelLogger.Log($"[INFO] Finished running {script}!");
    }
}
