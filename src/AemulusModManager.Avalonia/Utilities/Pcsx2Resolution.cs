using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace AemulusModManager.Utilities;

public class Pcsx2Resolution {
    private const string Section = "EmuCore/GS";
    private const string Key = "upscale_multiplier";
    private const int NativeHeight = 360;
    private const int MaxMultiplier = 12;

    private readonly string _iniPath;
    private readonly List<double?> _choices = new() { null };

    public List<string> Names { get; }
    public int Selected { get; private set; }

    public Pcsx2Resolution(Pcsx2Folder pcsx2, Pcsx2Game game) {
        _iniPath = pcsx2.GameSettingsPath(game);
        var current = ReadFrom(new IniFile(_iniPath));
        _choices.AddRange(Enumerable.Range(1, MaxMultiplier).Select(multiplier => (double?)multiplier));
        if (!_choices.Contains(current)) _choices.Add(current);
        Selected = _choices.IndexOf(current);
        Names = _choices.Select(choice => choice == null ? $"Same as other games ({NameOf(ReadFrom(pcsx2.Settings) ?? 1)})" : NameOf(choice.Value)).ToList();
    }

    public void Select(int index) {
        if (index < 0 || index == Selected) return;
        try {
            var ini = new IniFile(_iniPath);
            ini.Remove(Section, Key);
            if (_choices[index] is { } multiplier)
                ini.Add(Section, Key, multiplier.ToString(CultureInfo.InvariantCulture));
            ini.Save();
            Selected = index;
            ParallelLogger.Log($"[INFO] PCSX2, for this game only: Set the render resolution to {Names[index]}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't set the render resolution in PCSX2 ({ex.Message})");
        }
    }

    private static double? ReadFrom(IniFile ini) => double.TryParse(ini.GetAll(Section, Key).LastOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier) ? multiplier : null;

    private static string NameOf(double multiplier) => multiplier == 1 ? "Native" : string.Create(CultureInfo.InvariantCulture, $"{multiplier}x Native, about {multiplier * NativeHeight:0}p");
}
