using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using AemulusModManager.Utilities;
using Microsoft.Win32;

namespace AemulusModManager.Avalonia.Utilities;

public static class ProtocolRegistration {
    private static readonly string ProtocolName = "aemulus";
    private static readonly string RegistryPath = $@"SOFTWARE\Classes\{ProtocolName}";
    private static readonly string DesktopFileName = $"{ProtocolName}-handler.desktop";

    private static string ExecutablePath => Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath ?? "";
    private static string WindowsCommand => $"\"{ExecutablePath}\" \"%1\"";
    private static string ApplicationsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "applications");
    private static string DesktopFilePath => Path.Combine(ApplicationsDir, DesktopFileName);

    private static string DesktopFileContent {
        get {
            var quotedPath = Regex.Replace(ExecutablePath, @"[""`$\\]", @"\\$0").Replace("%", "%%");
            return "[Desktop Entry]\n"
                + "Name=Aemulus Protocol Handler\n"
                + $"Exec=\"{quotedPath}\" %u\n"
                + "Type=Application\n"
                + "NoDisplay=true\n"
                + $"MimeType=x-scheme-handler/{ProtocolName};\n";
        }
    }

    public static bool RegisterProtocol() {
        try {
            if (OperatingSystem.IsWindows())
                RegisterWindows();
            else
                RegisterDesktopFile();
            return true;
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Failed to register protocol: {ex.Message}");
            return false;
        }
    }

    public static bool CheckRegistration() {
        try {
            if (OperatingSystem.IsWindows()) {
                using var key = Registry.CurrentUser.OpenSubKey($@"{RegistryPath}\shell\open\command");
                if (key == null) return false;
                return key.GetValue("")?.ToString() == WindowsCommand || RegisterProtocol();
            }
            if (!File.Exists(DesktopFilePath)) return false;
            return File.ReadAllText(DesktopFilePath) == DesktopFileContent || RegisterProtocol();
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[ERROR] Failed to check protocol registration: {ex.Message}");
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindows() {
        using var key = Registry.CurrentUser.CreateSubKey(RegistryPath);
        key.SetValue("", "URL:Aemulus Protocol");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue("", WindowsCommand);
    }

    private static void RegisterDesktopFile() {
        Directory.CreateDirectory(ApplicationsDir);
        File.WriteAllText(DesktopFilePath, DesktopFileContent);

        var updateDatabase = ExternalTools.FindInPath("update-desktop-database");
        if (updateDatabase != null)
            ExternalTools.Run(updateDatabase, new[] { ApplicationsDir });

        var xdgMime = ExternalTools.FindInPath("xdg-mime") ?? throw new FileNotFoundException("xdg-mime isn't installed. Please install xdg-utils.");
        if (ExternalTools.Run(xdgMime, new[] { "default", DesktopFileName, $"x-scheme-handler/{ProtocolName}" }) != 0)
            throw new InvalidOperationException("xdg-mime couldn't set the default handler.");
    }
}
