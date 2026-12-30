using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DiscUtils.Iso9660;

namespace AemulusModManager.Utilities;

public record Pcsx2Game(string Serial, string Crc, bool IsElf = false) {
    public static readonly Pcsx2Game Persona3Fes = new("SLUS-21621", "94A82AAA");

    public static Pcsx2Game? Read(string? elfPath, string? isoPath) {
        try {
            if (File.Exists(elfPath)) return new Pcsx2Game(Persona3Fes.Serial, CrcOf(File.ReadAllBytes(elfPath)), true);
            return File.Exists(isoPath) && Path.GetExtension(isoPath).Equals(".iso", StringComparison.OrdinalIgnoreCase) ? ReadDisc(isoPath) : null;
        }
        catch (Exception ex) {
            ParallelLogger.Log($"[INFO] Couldn't check the game's version ({ex.Message})");
            return null;
        }
    }

    public bool Loads(string pnachPath) => Regex.IsMatch(Path.GetFileName(pnachPath), $"^({Regex.Escape(Serial)}_)?{Crc}", IsElf ? RegexOptions.None : RegexOptions.IgnoreCase);

    private static Pcsx2Game? ReadDisc(string isoPath) {
        using var stream = File.OpenRead(isoPath);
        using var disc = new CDReader(stream, true);
        var boot = Regex.Match(System.Text.Encoding.ASCII.GetString(ReadFile(disc, "SYSTEM.CNF")), @"BOOT2\s*=\s*cdrom0:\\?(([A-Z]{4})_(\d{3})\.(\d{2}))", RegexOptions.IgnoreCase);
        return boot.Success ? new Pcsx2Game($"{boot.Groups[2].Value.ToUpperInvariant()}-{boot.Groups[3].Value}{boot.Groups[4].Value}", CrcOf(ReadFile(disc, boot.Groups[1].Value))) : null;
    }

    private static byte[] ReadFile(CDReader disc, string name) {
        using var file = disc.OpenFile(disc.GetFiles(@"\").First(path => path.Contains(name, StringComparison.OrdinalIgnoreCase)), FileMode.Open, FileAccess.Read);
        using var data = new MemoryStream();
        file.CopyTo(data);
        return data.ToArray();
    }

    private static string CrcOf(byte[] elf) {
        uint crc = 0;
        for (var offset = 0; offset + 4 <= elf.Length; offset += 4)
            crc ^= BitConverter.ToUInt32(elf, offset);
        return crc.ToString("X8");
    }
}
