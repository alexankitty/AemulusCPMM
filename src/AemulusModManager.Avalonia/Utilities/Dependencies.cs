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

public record Conflict(DisplayedMetadata Package, DisplayedMetadata Other, string Reason, string? File) {
    public bool Covers(Conflict conflict) => File != null && conflict.File != null && conflict.Other == Other && $"{conflict.File}/".Replace('\\', '/').StartsWith($"{File}/".Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

public static class Dependencies {
    public static List<DependencyCheck> Check(IEnumerable<Dependency>? dependencies, DisplayedMetadata owner, IReadOnlyCollection<DisplayedMetadata> packages) =>
        (dependencies ?? []).Where(dependency => NamesIn(dependency.id).Count + NamesIn(dependency.link).Count > 0).Select(dependency => Check(dependency, packages.Where(package => package != owner))).ToList();

    public static HashSet<string> NamesIn(string? list) => (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Simplify).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string Simplify(string? name) => Regex.Replace((name ?? "").Trim().TrimEnd('/'), @"^https?://(www\.)?", "", RegexOptions.IgnoreCase);

    public static string KeyOf(DisplayedMetadata package) => new[] { Simplify(package.id), Simplify(package.link), package.path }.First(name => name != "" || name == package.path).ToLowerInvariant();

    public static List<Conflict> FindConflicts(IReadOnlyCollection<DisplayedMetadata> packages, Func<DisplayedMetadata, string> folderOf) {
        var conflicts = new List<Conflict>();
        foreach (var package in packages) {
            var named = (package.conflicts ?? []).Select(entry => (Names: NamesIn($"{entry.id},{entry.link}"), Reason: entry.reason?.Trim() ?? "", File: entry.file)).Prepend((Names: NamesIn(package.replaces), Reason: $"{package.name} replaces it", File: null)).ToList();
            foreach (var other in packages.Where(other => other != package && !conflicts.Any(conflict => conflict.Package == other && conflict.Other == package))) {
                var matches = named.Where(entry => entry.Names.Contains(Simplify(other.id)) || entry.Names.Contains(Simplify(other.link)))
                    .Select(entry => (entry.Reason, Found: string.IsNullOrWhiteSpace(entry.File) ? (Exists: true, File: null) : LeftOutFiles.Find(folderOf(other), entry.File)))
                    .Where(entry => entry.Found.Exists).Select(entry => new Conflict(package, other, entry.Reason, entry.Found.File)).ToList();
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
        if (PackageVersion.IsNewer(version, package.version)) return $"only version {package.version}, but {version} is needed";
        if (package.hidden) return "hidden";
        if (package.needsLoader) return "not usable without the IRX patch";
        return package.enabled ? "" : "turned off";
    }
}
