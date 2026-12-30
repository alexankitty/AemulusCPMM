using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;

namespace AemulusModManager.Utilities;

[SupportedOSPlatform("linux")]
public static class X11Drop {
    private const string Library = "libX11.so.6";
    private const int SelectionNotify = 31;
    private const int EventSize = 192;
    private const int MaxLength = 1 << 20;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    [DllImport(Library)] private static extern nint XOpenDisplay(nint name);
    [DllImport(Library)] private static extern int XCloseDisplay(nint display);
    [DllImport(Library)] private static extern nint XDefaultRootWindow(nint display);
    [DllImport(Library)] private static extern nint XCreateSimpleWindow(nint display, nint parent, int x, int y, uint width, uint height, uint border, nuint borderColor, nuint color);
    [DllImport(Library)] private static extern nint XInternAtom(nint display, string name, int onlyIfExists);
    [DllImport(Library)] private static extern int XConvertSelection(nint display, nint selection, nint target, nint property, nint window, nint time);
    [DllImport(Library)] private static extern int XFlush(nint display);
    [DllImport(Library)] private static extern int XCheckTypedWindowEvent(nint display, nint window, int type, nint result);
    [DllImport(Library)] private static extern int XGetWindowProperty(nint display, nint window, nint property, nint offset, nint length, int delete, nint type, out nint actualType, out int format, out nint count, out nint rest, out nint data);
    [DllImport(Library)] private static extern int XFree(nint data);

    public static bool IsHyprland => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE"));

    public static bool MayBeClipboard() => IsHyprland && ReadUriList() is { Length: > 0 } dropped && dropped == ReadUriList("CLIPBOARD");

    public static string ReadUriList(string selection = "XdndSelection") {
        nint display;
        try {
            display = XOpenDisplay(0);
        }
        catch (DllNotFoundException) {
            return "";
        }
        if (display == 0) return "";
        var result = Marshal.AllocHGlobal(EventSize);
        try {
            var window = XCreateSimpleWindow(display, XDefaultRootWindow(display), 0, 0, 1, 1, 0, 0, 0);
            var target = XInternAtom(display, "text/uri-list", 0);
            XConvertSelection(display, XInternAtom(display, selection, 0), target, target, window, 0);
            XFlush(display);
            var watch = Stopwatch.StartNew();
            while (XCheckTypedWindowEvent(display, window, SelectionNotify, result) == 0) {
                if (watch.Elapsed > Timeout) return "";
                Thread.Sleep(5);
            }
            if (XGetWindowProperty(display, window, target, 0, MaxLength / 4, 0, 0, out _, out var format, out var count, out _, out var data) != 0 || data == 0) return "";
            var bytes = new byte[format == 8 ? (int)count : 0];
            Marshal.Copy(data, bytes, 0, bytes.Length);
            XFree(data);
            return Encoding.UTF8.GetString(bytes);
        }
        finally {
            Marshal.FreeHGlobal(result);
            XCloseDisplay(display);
        }
    }
}
