using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AemulusModManager.Utilities;

[SupportedOSPlatform("windows")]
public sealed class TemporaryDrive : IDisposable {
    private const uint RemoveDefinition = 2;
    private readonly string _name;

    public string Root => $"{_name}\\";

    public TemporaryDrive(string folder) {
        var used = Environment.GetLogicalDrives().Select(drive => char.ToUpperInvariant(drive[0])).ToHashSet();
        var letter = Enumerable.Range('D', 'Z' - 'D' + 1).Select(value => (char)value).LastOrDefault(value => !used.Contains(value));
        if (letter == default) throw new IOException("no drive letter is free");
        _name = $"{letter}:";
        if (!DefineDosDevice(0, _name, folder)) throw new IOException(new Win32Exception().Message);
    }

    public void Dispose() => DefineDosDevice(RemoveDefinition, _name, null);

    [DllImport("kernel32.dll", EntryPoint = "DefineDosDeviceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DefineDosDevice(uint flags, string name, string? folder);
}
