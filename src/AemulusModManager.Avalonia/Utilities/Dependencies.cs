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

public record Conflict(DisplayedMetadata Package, DisplayedMetadata Other, string Reason);

public static class Dependencies {
    public static List<DependencyCheck> Check(IEnumerable<Dependency>? dependencies, DisplayedMetadata owner, IReadOnlyCollection<DisplayedMetadata> packages) =>
        (dependencies ?? []).Where(dependency => NamesIn(dependency.id).Count + NamesIn(dependency.link).Count > 0).Select(dependency => Check(dependency, packages.Where(package => package != owner))).ToList();

    public static HashSet<string> NamesIn(string? list) => (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Simplify).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string Simplify(string? name) => Regex.Replace((name ?? "").Trim().TrimEnd('/'), @"^https?://(www\.)?", "", RegexOptions.IgnoreCase);

    public static List<Conflict> FindConflicts(IReadOnlyCollection<DisplayedMetadata> packages) {
        var conflicts = new List<Conflict>();
        foreach (var package in packages) {
            var named = (package.conflicts ?? []).Select(entry => (Names: NamesIn($"{entry.id},{entry.link}"), Reason: entry.reason?.Trim() ?? "")).Prepend((Names: NamesIn(package.replaces), Reason: $"{package.name} replaces it")).ToList();
            foreach (var other in packages.Where(other => other != package && !conflicts.Any(conflict => conflict.Package == other && conflict.Other == package))) {
                var match = named.FirstOrDefault(entry => entry.Names.Contains(Simplify(other.id)) || entry.Names.Contains(Simplify(other.link)));
                if (match.Names != null) conflicts.Add(new Conflict(package, other, match.Reason));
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
