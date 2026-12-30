using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AemulusModManager.Avalonia.Utilities;

public static class WaylandWindows {
    private const int RedrawFrames = 30;

    public static void KeepSizesInStep() {
        TopLevel.ClientSizeProperty.Changed.AddClassHandler<Window>((window, _) => FixSize(window));
        Window.WindowStateProperty.Changed.AddClassHandler<Window>((window, _) => Redraw(window, RedrawFrames));
    }

    private static void FixSize(Window window) {
        if (window.CanResize || window.PlatformImpl is not { NeedsManagedDecorations: false } platform) return;
        var size = new Size(Math.Round(window.ClientSize.Width), Math.Round(window.ClientSize.Height));
        platform.SetMinMaxSize(size, size);
        Redraw(window, RedrawFrames);
    }

    private static void Redraw(Window window, int frames) {
        foreach (var visual in window.GetVisualDescendants()) visual.InvalidateVisual();
        if (frames > 1) window.RequestAnimationFrame(_ => Redraw(window, frames - 1));
    }
}
