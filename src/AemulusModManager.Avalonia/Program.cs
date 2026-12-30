using System;
using System.Threading;
using System.Runtime.InteropServices;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Optris.Icons.Avalonia;
using Optris.Icons.Avalonia.FontAwesome;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;

namespace AemulusModManager.Avalonia;

public static class Info {
    // Todo: Get these from AssemblyInfo
    public const string Name = "Aemulus Mod Manager";
    public const string Author = "Alexankitty";
}
class Program {
    private static Mutex? _mutex;

    [STAThread]
    public static void Main(string[] args) {
        // get application GUID as defined in AssemblyInfo.cs
        var appGuid = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<GuidAttribute>()?.Value;

        string mutexId = string.Format("Global\\{{{0}}}", appGuid);

        _mutex = new Mutex(true, mutexId, out var createdNew);

        if (!createdNew) {
            if (args.Length >= 1) {
                if (args[0].Contains("://")) {
                    try {
                        new IPCService().SendMessage(args[0]);
                    }
                    catch (TimeoutException) {
                        BuildAvaloniaApp().Start(Error, [$"{Info.Name} is already running but not responding."]);
                    }
                    return;
                }
            }
            BuildAvaloniaApp().Start(Error, [$"Another instance of {Info.Name} is already running."]);
        }
        else {
            BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
        }
        if (createdNew) _mutex.ReleaseMutex();
    }


    private static bool UsesWayland => OperatingSystem.IsLinux() && (Environment.GetEnvironmentVariable("AEMULUS_WAYLAND") is { Length: > 0 } choice ? choice != "0" : X11Drop.IsHyprland);

    private static AppBuilder BuildAvaloniaApp() {
        IconProvider.Current.Register<FontAwesomeIconProvider>();
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
        if (!UsesWayland) return builder;
        WaylandWindows.KeepSizesInStep();
        return builder.UseWaylandWithFallback();
    }
    private static void Error(Application app, string[] args) {
        var cts = new CancellationTokenSource();
        var errorDialog = new Views.ErrorDialog(args[0], cts);
        errorDialog.Show();
        app.Run(cts.Token);
    }
}
