using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Converters;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record DependencyCheck(Dependency Dependency, DisplayedMetadata? Package, string Problem, bool IsOutdated = false) {
    public bool IsMet => Problem == "";
    public string Name => FirstOf(Dependency.name, Package?.name, Dependency.id, Dependency.link);

    private static string FirstOf(params string?[] names) => names.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))?.Trim() ?? "another mod";
}

public record Need(DisplayedMetadata Owner, DependencyCheck Check) {
    public const string Install = "install";
    public const string Update = "update";
    public const string TurnOn = "turn on";
    public const string OpenPage = "open page";

    public string Key => Dependencies.KeyOf(Check.Dependency);
    public string FullKey => $"{Owner.path}|{Key}";
    public string Link => (Check.Dependency.link ?? "").Split(',', StringSplitOptions.TrimEntries).FirstOrDefault(IsWebLink) ?? "";
    public string UpdateLink => IsWebLink(Check.Package?.link) ? Check.Package!.link : Link;
    public string Action => Check switch {
        { Package: null } => IsInstallable(Link) ? Install : Link != "" ? OpenPage : "",
        { IsOutdated: true } => IsInstallable(UpdateLink) ? Update : UpdateLink != "" ? OpenPage : "",
        { Package.isUnusable: true } => "",
        _ => TurnOn
    };

    public string Label => Action == "" ? "" : $"{char.ToUpper(Action[0])}{Action[1..]}";
    public string Reason => Check.Dependency.reason?.Trim() ?? "";
    public string Problem => $"{char.ToUpper(Check.Problem[0])}{Check.Problem[1..]}";

    private static bool IsInstallable(string link) => UrlConverter.ConvertUrl(link) is "GameBanana" or "GitHub";

    public static bool IsWebLink(string? link) => Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}

public record Conflict(DisplayedMetadata Package, DisplayedMetadata Other, string Reason, string? File, string Fix = "", Dependency? Entry = null) {
    public const string Disable = "disable";
    public const string None = "none";

    public bool CanLeaveOut => File != null && Fix != Disable;
    public bool Covers(Conflict conflict) => File != null && conflict.File != null && conflict.Other == Other && $"{conflict.File}/".Replace('\\', '/').StartsWith($"{File}/".Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
}

public static class Dependencies {
    public static List<DependencyCheck> Check(IEnumerable<Dependency>? dependencies, DisplayedMetadata owner, IReadOnlyCollection<DisplayedMetadata> packages) =>
        (dependencies ?? []).Where(dependency => NamesIn(dependency.id).Count + NamesIn(dependency.link).Count > 0).Select(dependency => Check(dependency, packages.Where(package => package != owner))).ToList();

    public static HashSet<string> NamesIn(string? list) => (list ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Append(list).Select(Simplify).Where(name => name != "").ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string Simplify(string? name) => Regex.Replace((name ?? "").Trim().TrimEnd('/'), @"^https?://(www\.)?", "", RegexOptions.IgnoreCase);

    public static DisplayedMetadata? FindNamed(string list, IEnumerable<DisplayedMetadata> packages) => NamesIn(list) is var names ? packages.FirstOrDefault(package => names.Contains(Simplify(package.id)) || names.Contains(Simplify(package.link)) || NamesIn(package.replaces).Overlaps(names)) : null;

    public static string KeyOf(DisplayedMetadata package) => ((Simplify(package.id), Simplify(package.link)) switch { ("", "") => package.path, ("", var link) => $"{link}|{package.name}", var (id, _) => id }).ToLowerInvariant();

    public static string KeyOf(Dependency dependency) => string.Join(',', (NamesIn(dependency.id) is { Count: > 0 } ids ? ids : NamesIn(dependency.link)).Order(StringComparer.OrdinalIgnoreCase)).ToLowerInvariant();

    public static List<Need> FindNeeds(IEnumerable<DisplayedMetadata> roots, IReadOnlyCollection<DisplayedMetadata> packages) {
        var needs = new List<Need>();
        var isUsed = roots.ToDictionary(package => package, package => package.enabled && !package.hidden);
        var waiting = new Queue<DisplayedMetadata>(isUsed.Keys);
        while (waiting.TryDequeue(out var package)) {
            foreach (var check in Check(package.depends, package, packages)) {
                if (!check.IsMet && (isUsed[package] || check.Package == null || check.IsOutdated)) needs.Add(new Need(package, check));
                if (check.Package != null && isUsed.TryAdd(check.Package, isUsed[package])) waiting.Enqueue(check.Package);
            }
        }
        return needs;
    }

    public static bool NamesOnlyFile(Dependency entry) => !string.IsNullOrWhiteSpace(entry.file) && string.IsNullOrWhiteSpace($"{entry.id}{entry.name}{entry.link}");

    public static List<Conflict> FindConflicts(IReadOnlyCollection<DisplayedMetadata> packages, Func<DisplayedMetadata, string> folderOf) {
        var conflicts = new List<Conflict>();
        foreach (var package in packages) {
            var entries = (package.conflicts ?? []).Prepend(new Dependency { id = package.replaces, reason = $"{package.name} replaces it" }).ToList();
            foreach (var other in packages.Where(other => other != package && !conflicts.Any(conflict => conflict.Package == other && conflict.Other == package && !conflict.CanLeaveOut))) {
                List<Conflict> Match(Func<Dependency, bool> isMeant) => entries.Where(isMeant)
                    .Select(entry => (Entry: entry, Found: string.IsNullOrWhiteSpace(entry.file) ? (Exists: true, File: null) : LeftOutFiles.Find(folderOf(other), entry.file)))
                    .Where(match => match.Found.Exists).Select(match => new Conflict(package, other, match.Entry.reason?.Trim() ?? "", match.Found.File, match.Entry.fix?.Trim().ToLowerInvariant() ?? "", match.Entry)).ToList();
                var named = Match(entry => NamesIn($"{entry.id},{entry.link}") is var names && (names.Contains(Simplify(other.id)) || names.Contains(Simplify(other.link))));
                var unnamed = KeyOf(other) == KeyOf(package) ? [] : Match(entry => NamesOnlyFile(entry) && LeftOutFiles.IsInPackage(entry.file)).Where(conflict => !named.Any(match => match.File == null || match.Covers(conflict)));
                var matches = named.Concat(unnamed).Where(conflict => conflict.Fix != Conflict.None).ToList();
                conflicts.AddRange(matches.FirstOrDefault(conflict => conflict.File == null) is { } whole ? [whole] : matches.DistinctBy(conflict => conflict.File));
            }
        }
        return conflicts;
    }

    public static DependencyCheck Check(Dependency dependency, IEnumerable<DisplayedMetadata> packages) {
        return packages.Where(package => IsNamed(dependency, package) || Replaces(package, dependency))
            .Select(package => new DependencyCheck(dependency, package, FindProblem(package, IsNamed(dependency, package) ? dependency.version : null), IsNamed(dependency, package) && PackageVersion.IsNewer(dependency.version, package.version)))
            .OrderBy(check => !check.IsMet).FirstOrDefault() ?? new DependencyCheck(dependency, null, "not installed");
    }

    public static List<string> FindConsoleMods(DisplayedMetadata package, IReadOnlyCollection<DisplayedMetadata> packages) =>
        Check(package.optdepends?.Where(dependency => PackagePlatform.IsConsoleOnly(dependency.platform)), package, packages).Where(check => !check.IsMet).Select(check => check.Name).ToList();

    public static HashSet<DisplayedMetadata> FindAllNeeded(DisplayedMetadata package, IReadOnlyCollection<DisplayedMetadata> used, bool withOptional) {
        var found = new HashSet<DisplayedMetadata>();
        var waiting = new Queue<DisplayedMetadata>([package]);
        while (waiting.TryDequeue(out var next))
            foreach (var needed in (next.depends ?? []).Concat(withOptional ? next.optdepends ?? [] : []).SelectMany(dependency => used.Where(other => other != next && (IsNamed(dependency, other) || Replaces(other, dependency)))))
                if (found.Add(needed)) waiting.Enqueue(needed);
        return found;
    }

    public static Dictionary<DisplayedMetadata, HashSet<DisplayedMetadata>> FindNeeded(IReadOnlyCollection<DisplayedMetadata> packages, HashSet<DisplayedMetadata> chosen) {
        var needed = new Dictionary<DisplayedMetadata, HashSet<DisplayedMetadata>>();
        var waiting = new Queue<DisplayedMetadata>(chosen.Where(package => !package.hidden && !package.isUnusable));
        while (waiting.TryDequeue(out var package))
            if (needed.TryAdd(package, (package.depends ?? []).Select(dependency => FindUsable(dependency, packages.Where(other => other != package), chosen)).OfType<DisplayedMetadata>().ToHashSet()))
                foreach (var other in needed[package])
                    waiting.Enqueue(other);
        foreach (var all in needed.Values)
            while (all.SelectMany(package => needed[package]).Except(all).ToList() is { Count: > 0 } more)
                all.UnionWith(more);
        return needed;
    }

    private static DisplayedMetadata? FindUsable(Dependency dependency, IEnumerable<DisplayedMetadata> packages, HashSet<DisplayedMetadata> chosen) {
        var usable = packages.Where(package => (IsNamed(dependency, package) || Replaces(package, dependency)) && !PackageInstaller.IsOldCopy(package.path) && FindProblem(package, IsNamed(dependency, package) ? dependency.version : null, true) == "").ToList();
        return usable.Where(package => chosen.Contains(package) || !usable.Any(chosen.Contains)).OrderByDescending(package => IsNamed(dependency, package)).Aggregate((DisplayedMetadata?)null, (newest, package) => newest == null || IsNamed(dependency, package) == IsNamed(dependency, newest) && PackageVersion.IsNewer(package.version, newest.version) ? package : newest);
    }

    private static HashSet<string> NamesOf(Dependency dependency) => NamesIn(dependency.id) is { Count: > 0 } ids ? ids : NamesIn(dependency.link);

    private static bool IsNamed(Dependency dependency, DisplayedMetadata package) => NamesOf(dependency).Contains(Simplify(NamesIn(dependency.id).Count > 0 ? package.id : package.link));

    private static bool Replaces(DisplayedMetadata package, Dependency dependency) => NamesIn(package.replaces).Overlaps(NamesOf(dependency));

    private static string FindProblem(DisplayedMetadata package, string? version) => FindProblem(package, version, package.enabled);

    private static string FindProblem(DisplayedMetadata package, string? version, bool isOn) {
        if (PackageVersion.IsNewer(version, package.version)) return $"version {package.version}, needs {version}";
        if (package.hidden) return "hidden";
        if (package.platformProblem != "") return package.platformProblem;
        if (package.needsLoader) return "no IRX patch";
        return isOn ? "" : "turned off";
    }
}
