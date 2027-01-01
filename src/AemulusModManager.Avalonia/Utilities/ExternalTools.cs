using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class ExternalTools {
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
    public static string IrxCompiler => PathOf(Path.Combine("ps2-irx-me", "compiler", OperatingSystem.IsWindows() ? "windows" : "linux"), "irxme");
    public static string Ps3Tool => PathOf("ps2-irx-me-ps3", "irxme");

    private static string ExecutableName(string name) => OperatingSystem.IsWindows() ? $"{name}.exe" : name;

    private static string PathOf(string folder, string name) => Path.Combine(AppPaths.ExeDir, "Dependencies", folder, ExecutableName(name));

    public static string? FindInPath(params string[] names) {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return names.SelectMany(name => folders.Select(folder => Path.Combine(folder, ExecutableName(name)))).FirstOrDefault(File.Exists);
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

    public static int Run(string tool, IEnumerable<string> args, Action<string>? onOutput = null, string? workingDir = null, Action<string>? onError = null, Dictionary<string, string>? settings = null) {
        var info = new ProcessStartInfo(tool);
        foreach (var (name, value) in settings ?? [])
            info.Environment[name] = value;
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        return Run(info, onOutput, workingDir, onError);
    }

    private static int Run(ProcessStartInfo info, Action<string>? onOutput, string? workingDir, Action<string>? onError = null) {
        if (!IsAvailable(info.FileName)) return -1;
        var name = Path.GetFileNameWithoutExtension(info.FileName);
        info.CreateNoWindow = true;
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.RedirectStandardInput = true;
        info.Environment.TryAdd("WINEDEBUG", "-all");
        info.WorkingDirectory = workingDir ?? "";

        using var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, e) => {
            if (!string.IsNullOrWhiteSpace(e.Data)) onOutput?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) => {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            if (onError != null) onError(e.Data);
            else ParallelLogger.Log($"[WARNING] {name}: {e.Data}");
        };
        try {
            process.Start();
            process.StandardInput.Close();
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

    private static string? Wine => FindInPath("wine", "wine64");

    private static string WineFolder => Environment.GetEnvironmentVariable("WINEPREFIX") is { Length: > 0 } folder ? folder : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wine");

    private static string? FindPrebuild(string mod) {
        var names = OperatingSystem.IsWindows() ? new[] { "prebuild.bat" } : new[] { "prebuild.sh", "prebuild.bat" };
        var script = names.Select(name => FileManagement.ResolveCase(mod, name)).FirstOrDefault(File.Exists);
        return script != null && new FileInfo(script).Length > 0 ? script : null;
    }

    private static bool NeedsWine(string script) => !OperatingSystem.IsWindows() && Path.GetExtension(script).Equals(".bat", StringComparison.OrdinalIgnoreCase);

    public static List<string> FindModsWithoutWine(IEnumerable<string> mods) => Wine != null ? new() : mods.Where(mod => FindPrebuild(mod) is { } script && NeedsWine(script)).ToList();

    public static long PrebuildWorkOf(string mod) => FindPrebuild(mod) == null ? 0 : BuildProgress.ScriptWork;

    public static void RunPrebuild(string mod) {
        if (FindPrebuild(mod) is not { } script) return;

        ParallelLogger.Log($"[INFO] Running {script}...");
        var folder = Path.GetFullPath(mod);
        if (OperatingSystem.IsWindows())
            Run(Path.GetFullPath(script), "", workingDir: folder);
        else if (NeedsWine(script)) {
            if (!Directory.Exists(WineFolder)) ParallelLogger.Log("[INFO] Setting up Wine. It may ask to install Mono");
            Run(Wine ?? "wine", new[] { "cmd", "/c", Path.GetFileName(script) }, line => ParallelLogger.Log($"[INFO] {line}"), folder);
        }
        else
            Run("/bin/sh", new[] { Path.GetFullPath(script) }, workingDir: folder);
        ParallelLogger.Log($"[INFO] Finished running {script}!");
    }
}
