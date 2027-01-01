using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AemulusModManager.Utilities;

public class PluginOrder {
    private class Links : Dictionary<string, HashSet<string>> {
        public Links() : base(StringComparer.OrdinalIgnoreCase) { }

        public Links(params Links[] others) : this() {
            foreach (var (plugin, needed) in others.SelectMany(links => links))
                foreach (var other in needed)
                    Add(plugin, other);
        }

        public void Add(string plugin, string needed) {
            if (plugin.Equals(needed, StringComparison.OrdinalIgnoreCase)) return;
            if (!TryGetValue(plugin, out var all)) this[plugin] = all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            all.Add(needed);
        }

        public void Remove(string plugin, string needed) => this[plugin].Remove(needed);

        public HashSet<string> AllNeededBy(string plugin) {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var waiting = new Queue<string>([plugin]);
            while (waiting.TryDequeue(out var next))
                foreach (var needed in this.GetValueOrDefault(next) ?? [])
                    if (found.Add(needed)) waiting.Enqueue(needed);
            return found;
        }

        public List<(string Plugin, string Needed)> FindCircular(Links all) => this.SelectMany(link => link.Value.Select(needed => (link.Key, needed))).Where(link => all.AllNeededBy(link.needed).Contains(link.Key)).ToList();
    }

    private readonly Dictionary<string, IrxModule> _modules;
    private readonly List<string> _plugins;
    private readonly HashSet<string> _userLibraries;
    private readonly Links _needed;

    public PluginOrder(Dictionary<string, IrxModule> modules, IEnumerable<string> plugins, HashSet<string> userLibraries, Dictionary<string, DisplayedMetadata> owners, IReadOnlyCollection<(DisplayedMetadata Package, string Plugin)> listed, IReadOnlyCollection<DisplayedMetadata> used) {
        (_modules, _userLibraries) = (modules, userLibraries);
        var libraries = FindLibraryLinks();
        var (required, optional) = FindPackageLinks(owners, listed, used);

        foreach (var (plugin, needed) in required.FindCircular(libraries))
            required.Remove(plugin, needed);
        var circular = required.FindCircular(new Links(libraries, required));
        foreach (var (plugin, needed) in circular)
            required.Remove(plugin, needed);
        LogCircular(circular.Select(link => (owners[link.Plugin].name, owners[link.Needed].name)));
        foreach (var (plugin, needed) in optional.FindCircular(new Links(libraries, required, optional)))
            optional.Remove(plugin, needed);
        _needed = new Links(libraries, required, optional);
        var first = required.Values.SelectMany(needed => needed).Where(plugin => !IsRam(plugin)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _plugins = plugins.OrderBy(name => !name.Equals(PnachPlugin.FileName, StringComparison.OrdinalIgnoreCase)).ThenBy(name => owners.ContainsKey(name)).ThenBy(name => !first.Contains(name)).ToList();
    }

    public List<string> Arrange() {
        var order = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var waiting = new List<string>();

        void Visit(string plugin) {
            if (!visited.Add(plugin)) return;
            if (!_modules.TryGetValue(plugin, out var module)) {
                ParallelLogger.Log($"[WARNING] Skipped {plugin} from plugins.txt (missing)");
                return;
            }
            foreach (var library in module.Imports.Where(library => !_userLibraries.Contains(library) && !_modules.Values.Any(other => other.Exports.Any(export => export.Name == library))))
                ParallelLogger.Log($"[WARNING] {plugin} won't load, {library} is missing");
            foreach (var needed in (_needed.GetValueOrDefault(plugin) ?? []).OrderBy(PlaceOf))
                Visit(needed);
            order.Add(_modules.Keys.First(name => name.Equals(plugin, StringComparison.OrdinalIgnoreCase)));
        }

        foreach (var plugin in _plugins) {
            waiting.Add(plugin);
            foreach (var next in waiting.Where(next => !_needed.AllNeededBy(next).Any(needed => IsRam(needed) && !visited.Contains(needed))).ToList()) {
                waiting.Remove(next);
                Visit(next);
            }
        }
        foreach (var plugin in waiting)
            Visit(plugin);
        return order;
    }

    private int PlaceOf(string plugin) => _plugins.FindIndex(name => name.Equals(plugin, StringComparison.OrdinalIgnoreCase));

    private static bool IsRam(string plugin) => Path.GetExtension(plugin).Equals(".ram", StringComparison.OrdinalIgnoreCase);

    private Links FindLibraryLinks() {
        var links = new Links();
        var providers = _modules.Where(entry => !IsCore(entry.Key)).SelectMany(entry => entry.Value.Exports.Select(library => (library.Name, library.Version, library.Functions, Plugin: entry.Key))).GroupBy(library => library.Name)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(library => (library.Version, library.Functions)).ThenBy(library => Path.GetFileNameWithoutExtension(library.Plugin).Equals(library.Name, StringComparison.OrdinalIgnoreCase)).Select(library => library.Plugin).ToList());
        foreach (var (plugin, module) in _modules.Where(entry => !IsCore(entry.Key)))
            foreach (var (_, plugins) in providers.Where(entry => module.Imports.Contains(entry.Key) || entry.Value.Any(other => module.Mentions(_modules[other]))))
                links.Add(plugin, plugins[0]);
        foreach (var plugins in providers.Values)
            foreach (var other in plugins.Skip(1).Where(other => !links.AllNeededBy(plugins[0]).Contains(other)))
                links.Add(other, plugins[0]);
        return links;
    }

    private static (Links Required, Links Optional) FindPackageLinks(Dictionary<string, DisplayedMetadata> owners, IReadOnlyCollection<(DisplayedMetadata Package, string Plugin)> listed, IReadOnlyCollection<DisplayedMetadata> used) {
        var (required, optional) = (new Links(), new Links());
        foreach (var (plugin, owner) in owners) {
            var needed = Dependencies.FindAllNeeded(owner, used, false);
            var wanted = Dependencies.FindAllNeeded(owner, used, true);
            foreach (var (package, other) in listed.Where(entry => entry.Package != owner && wanted.Contains(entry.Package) && owners.GetValueOrDefault(entry.Plugin) != owner))
                (needed.Contains(package) ? required : optional).Add(plugin, other);
        }
        return (required, optional);
    }

    private static void LogCircular(IEnumerable<(string First, string Second)> pairs) {
        var groups = new List<HashSet<string>>();
        foreach (var (first, second) in pairs) {
            var joined = groups.Where(group => group.Contains(first) || group.Contains(second)).ToList();
            groups.RemoveAll(joined.Contains);
            groups.Add(joined.SelectMany(group => group).Append(first).Append(second).ToHashSet());
        }
        foreach (var group in groups)
            ParallelLogger.Log($"[WARNING] {string.Join(", ", group)} need each other. Kept your order");
    }

    private static bool IsCore(string plugin) => plugin.Equals(IrxRelease.CoreName, StringComparison.OrdinalIgnoreCase);
}
