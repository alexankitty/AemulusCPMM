using System;
using System.Collections.Generic;
using System.Linq;

namespace AemulusModManager.Utilities;

public record DependencyCheck(Dependency Dependency, DisplayedMetadata? Package, string Problem) {
    public bool IsMet => Problem == "";
    public string Name => FirstOf(Dependency.name, Package?.name, Dependency.id, Dependency.link);

    private static string FirstOf(params string?[] names) => names.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))?.Trim() ?? "another mod";
}

public static class Dependencies {
    public static List<DependencyCheck> Check(IEnumerable<Dependency>? dependencies, DisplayedMetadata owner, IReadOnlyCollection<DisplayedMetadata> packages) =>
        (dependencies ?? []).Where(dependency => NamesIn(dependency.id).Count + NamesIn(dependency.link).Count > 0).Select(dependency => Check(dependency, packages.Where(package => package != owner))).ToList();

    public static HashSet<string> NamesIn(string? list) => (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(name => name.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static DependencyCheck Check(Dependency dependency, IEnumerable<DisplayedMetadata> packages) {
        var ids = NamesIn(dependency.id);
        var names = ids.Count > 0 ? ids : NamesIn(dependency.link);
        bool IsNamed(DisplayedMetadata package) => names.Contains((ids.Count > 0 ? package.id : package.link).Trim().TrimEnd('/'));
        return packages.Where(package => IsNamed(package) || NamesIn(package.replaces).Overlaps(names))
            .Select(package => new DependencyCheck(dependency, package, FindProblem(package, IsNamed(package) ? dependency.version : null)))
            .OrderBy(check => !check.IsMet).FirstOrDefault() ?? new DependencyCheck(dependency, null, "not installed");
    }

    private static string FindProblem(DisplayedMetadata package, string? version) {
        if (Version.TryParse(version, out var needed) && Version.TryParse(package.version, out var installed) && installed < needed) return $"only version {package.version}, but {version} is needed";
        if (package.hidden) return "hidden";
        if (package.needsLoader) return "not usable without the IRX patch";
        return package.enabled ? "" : "turned off";
    }
}
