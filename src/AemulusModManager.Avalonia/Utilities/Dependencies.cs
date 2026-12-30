using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace AemulusModManager.Utilities;

public record DependencyCheck(Dependency Dependency, DisplayedMetadata? Package, string Problem) {
    public bool IsMet => Problem == "";
    public string Name => FirstOf(Dependency.name, Package?.name, Dependency.id, Dependency.link);

    private static string FirstOf(params string?[] names) => names.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))?.Trim() ?? "another mod";
}

public record Conflict(DisplayedMetadata Package, DisplayedMetadata Other, string Reason, string? File, string Fix = "") {
    public const string Disable = "disable";
    public const string None = "none";

    public bool CanLeaveOut => File != null && Fix != Disable;
    public bool Covers(Conflict conflict) => File != null && conflict.File != null && conflict.Other == Other && $"{conflict.File}/".Replace('\\', '/').StartsWith($"{File}/".Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

public static class Dependencies {
    public static List<DependencyCheck> Check(IEnumerable<Dependency>? dependencies, DisplayedMetadata owner, IReadOnlyCollection<DisplayedMetadata> packages) =>
        (dependencies ?? []).Where(dependency => NamesIn(dependency.id).Count + NamesIn(dependency.link).Count > 0).Select(dependency => Check(dependency, packages.Where(package => package != owner))).ToList();

    public static HashSet<string> NamesIn(string? list) => (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Simplify).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string Simplify(string? name) => Regex.Replace((name ?? "").Trim().TrimEnd('/'), @"^https?://(www\.)?", "", RegexOptions.IgnoreCase);

    public static string KeyOf(DisplayedMetadata package) => ((Simplify(package.id), Simplify(package.link)) switch { ("", "") => package.path, ("", var link) => $"{link}|{package.name}", var (id, _) => id }).ToLowerInvariant();

    public static bool NamesOnlyFile(Dependency entry) => !string.IsNullOrWhiteSpace(entry.file) && string.IsNullOrWhiteSpace($"{entry.id}{entry.name}{entry.link}");

    public static List<Conflict> FindConflicts(IReadOnlyCollection<DisplayedMetadata> packages, Func<DisplayedMetadata, string> folderOf) {
        var conflicts = new List<Conflict>();
        foreach (var package in packages) {
            var entries = (package.conflicts ?? []).Prepend(new Dependency { id = package.replaces, reason = $"{package.name} replaces it" }).ToList();
            foreach (var other in packages.Where(other => other != package && !conflicts.Any(conflict => conflict.Package == other && conflict.Other == package && !conflict.CanLeaveOut))) {
                List<Conflict> Match(Func<Dependency, bool> isMeant) => entries.Where(isMeant)
                    .Select(entry => (Entry: entry, Found: string.IsNullOrWhiteSpace(entry.file) ? (Exists: true, File: null) : LeftOutFiles.Find(folderOf(other), entry.file)))
                    .Where(match => match.Found.Exists).Select(match => new Conflict(package, other, match.Entry.reason?.Trim() ?? "", match.Found.File, match.Entry.fix?.Trim().ToLowerInvariant() ?? "")).ToList();
                var named = Match(entry => NamesIn($"{entry.id},{entry.link}") is var names && (names.Contains(Simplify(other.id)) || names.Contains(Simplify(other.link))));
                var unnamed = KeyOf(other) == KeyOf(package) ? [] : Match(entry => NamesOnlyFile(entry) && LeftOutFiles.IsInPackage(entry.file)).Where(conflict => !named.Any(match => match.File == null || match.Covers(conflict)));
                var matches = named.Concat(unnamed).Where(conflict => conflict.Fix != Conflict.None).ToList();
                conflicts.AddRange(matches.FirstOrDefault(conflict => conflict.File == null) is { } whole ? [whole] : matches.DistinctBy(conflict => conflict.File));
            }
        }
        return conflicts;
    }

    private static DependencyCheck Check(Dependency dependency, IEnumerable<DisplayedMetadata> packages) {
        var ids = NamesIn(dependency.id);
        var names = ids.Count > 0 ? ids : NamesIn(dependency.link);
        bool IsNamed(DisplayedMetadata package) => names.Contains(Simplify(ids.Count > 0 ? package.id : package.link));
        return packages.Where(package => IsNamed(package) || NamesIn(package.replaces).Overlaps(names))
            .Select(package => new DependencyCheck(dependency, package, FindProblem(package, IsNamed(package) ? dependency.version : null)))
            .OrderBy(check => !check.IsMet).FirstOrDefault() ?? new DependencyCheck(dependency, null, "not installed");
    }

    private static string FindProblem(DisplayedMetadata package, string? version) {
        if (PackageVersion.IsNewer(version, package.version)) return $"version {package.version}, needs {version}";
        if (package.hidden) return "hidden";
        if (package.needsLoader) return "no IRX patch";
        return package.enabled ? "" : "turned off";
    }
}
