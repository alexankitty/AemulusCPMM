using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public class PnachFiles {
    private const string Suffix = "_aem.pnach";

    public List<string> Files { get; } = new();
    public List<IniEntry> Labels { get; } = new();
    public bool HasCheats { get; private set; }
    public bool HasPatches { get; private set; }
    public bool IsIncomplete { get; private set; }

    public static void Clean(IEnumerable<string?> folders) {
        foreach (var file in folders.Where(Directory.Exists).Distinct().SelectMany(folder => FileManagement.FindFiles(folder!, $"*{Suffix}", false))) {
            File.Delete(file);
            ParallelLogger.Log($"[INFO] Deleted {Path.GetFileName(file)}");
        }
    }

    public void Install(List<string> packages, Pcsx2Game game, string cheatsDir, string patchesDir, IrxRelease? irxLoader) {
        foreach (var package in packages) {
            HasCheats |= Copy(package, "cheats", cheatsDir, "Cheats", game, irxLoader);
            HasPatches |= Copy(package, "patches", patchesDir, "Patches", game, irxLoader);
            HasPatches |= Copy(package, "cheats_ws", patchesDir, "Patches", game, irxLoader);
        }
    }

    private bool Copy(string package, string folderName, string targetDir, string section, Pcsx2Game game, IrxRelease? irxLoader) {
        var folder = FileManagement.ResolveCase(package, folderName);
        if (!Directory.Exists(folder)) return false;
        var isUsed = false;
        foreach (var pnach in FileManagement.FindFiles(folder, "*.pnach").Order(StringComparer.Ordinal)) {
            if (targetDir == "") {
                IsIncomplete = true;
                return false;
            }
            var name = Path.GetFileNameWithoutExtension(pnach);
            if (irxLoader != null && IrxLoader.ConflictsWith(irxLoader, pnach)) {
                ParallelLogger.Log($"[INFO] Skipped {name}.pnach (conflicts with the IRX loader)");
                continue;
            }
            var lines = File.ReadAllLines(pnach).ToList();
            if (folderName == "cheats_ws") {
                name += "_ws";
                if (!lines.Select(LabelOf).TakeWhile((label, index) => !IsPatch(lines[index])).Any(label => label != null))
                    lines.InsertRange(0, new[] { $"[{FindLabel(package, name)}]", "gsaspectratio=16:9" }.Take(lines.Any(line => line.TrimStart().StartsWith("gsaspectratio", StringComparison.OrdinalIgnoreCase)) ? 1 : 2));
            }
            Directory.CreateDirectory(targetDir);
            var target = Path.Combine(targetDir, Regex.Replace(name, game.Crc, game.Crc, RegexOptions.IgnoreCase) + Suffix);
            File.WriteAllLines(target, lines);
            Files.Add(target);
            ParallelLogger.Log($"[INFO] Copied {Path.GetFileName(target)} to {targetDir}");
            if (!game.Loads(target)) {
                ParallelLogger.Log($"[WARNING] {name}.pnach is for another game version, not {game.Crc}");
                continue;
            }
            isUsed = true;
            Labels.AddRange(lines.Select(LabelOf).OfType<string>().Select(label => new IniEntry(section, "Enable", label)).Where(entry => !Labels.Contains(entry)).Distinct().ToList());
        }
        return isUsed;
    }

    private string FindLabel(string package, string name) {
        var label = Regex.Replace(Path.GetFileName(package), @"[\[\]\\/]", " ").Trim();
        return Labels.Any(entry => entry.Value == label) ? $"{label} {name}" : label;
    }

    public static bool IsInstalled(string file) => file.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<string> LabelsIn(string file) => File.ReadLines(file).Select(LabelOf).OfType<string>();

    public static bool HasUnlabelled(string file) => File.ReadLines(file).TakeWhile(line => LabelOf(line) == null).Any(IsPatch);

    private static string? LabelOf(string line) {
        var match = Regex.Match(line, @"^\s*\[(.+)\]\s*(//.*)?$");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool IsPatch(string line) => Regex.IsMatch(line, @"^\s*d?patch\s*=");
}
