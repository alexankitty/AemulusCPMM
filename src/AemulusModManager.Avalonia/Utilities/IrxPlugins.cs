using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public static class IrxPlugins {
    private const string ListName = "plugins.txt";
    private const string ManifestName = "aemulus.json";
    private const string BlockStart = "# Aemulus begin";
    private const string BlockEnd = "# Aemulus end";
    private const int CopySteps = 3;
    private const string UnfinishedExtension = ".aemulus";
    private const int MaxListSize = 2047;
    public static readonly string[] Extensions = { ".irx", ".ram" };

    private class Manifest {
        public Dictionary<string, string> Files { get; set; } = new();
        public Dictionary<string, string> Lines { get; set; } = new();
        public Dictionary<string, string> Stamps { get; set; } = new();
        public Dictionary<string, SettingsFile> Settings { get; set; } = new();
        public Dictionary<string, List<OptionChange>> Changes { get; set; } = new();
    }

    private record SettingsFile(string Source, string Text, bool HasOwnComments);

    public static bool IsPluginFolder(string path, string game) => IrxRelease.GameIdOf(game) != null && Path.GetFileName(path).Equals(IrxRelease.FolderName, StringComparison.OrdinalIgnoreCase);

    public static bool HasPlugins(IEnumerable<string> packages, string gameId) => packages.Any(package => PackageType.Find(package, gameId).HasPlugins);

    public static void Install(List<string> packages, string gameId, string hostDir, IrxRelease? release, bool hasCore = true, IReadOnlyCollection<DisplayedMetadata>? used = null) {
        var targetDir = PrepareFolder(PrepareFolder(hostDir, IrxRelease.FolderName), gameId);
        var manifest = ReadManifest(Path.Combine(targetDir, ManifestName));
        var hasPlugins = HasPlugins(packages, gameId);
        if (!hasPlugins && release == null && manifest.Files.Count == 0) return;

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var lines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (release != null)
            CollectFiles(release.PluginDir, files, lines, new HashSet<string>());
        var loaderFiles = files.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var descriptions = new Dictionary<string, List<DescribedFile>>();
        foreach (var package in packages.Where(package => PackageType.Find(package, gameId).HasPlugins)) {
            var ownLines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var folder = FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId);
            CollectFiles(folder, files, ownLines, loaderFiles);
            descriptions[folder] = SettingsDescription.Read(package);
            foreach (var (plugin, line) in ownLines)
                (lines[plugin], owners[plugin]) = (line, folder);
        }
        List<ActiveRule> RulesOf(string? owner, string name, bool isPlugin) => owner == null ? [] : SettingRules.Find(descriptions[owner], name, isPlugin, used ?? []);

        Directory.CreateDirectory(targetDir);
        var manifestPath = Path.Combine(targetDir, ManifestName);
        var listPath = Path.Combine(targetDir, ListName);
        var (before, block, after) = ReadList(listPath);
        var userPlugins = before.Concat(after).Where(line => !line.TrimStart().StartsWith('#')).Select(PluginOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

        var settings = ModSettings.Load(gameId);
        AdoptChanges(files, targetDir, manifest, settings);
        manifest.Changes.Clear();
        foreach (var (plugin, line) in lines.ToList()) {
            var changes = new List<OptionChange>();
            var options = settings.FindOptions(plugin, OptionsOf(line), RulesOf(owners.GetValueOrDefault(plugin), plugin, true), changes, rule => SettingRules.Log(plugin, rule.Rule.Value == "" ? $"no {rule.Rule.Key}" : rule.Rule.Value, rule.Package));
            if (settings.Options.ContainsKey(plugin) || changes.Count > 0) lines[plugin] = $"{plugin} {options}".TrimEnd();
            if (changes.Count > 0) manifest.Changes[plugin] = changes;
        }
        settings.Save();

        var order = OrderPlugins(files, lines.Keys, userPlugins, targetDir);
        if (!hasCore) files.Remove(IrxRelease.CoreName);
        CopyFiles(files, targetDir, manifest, loaderFiles, settings, name => RulesOf(descriptions.Keys.FirstOrDefault(folder => files[name].StartsWith(folder + Path.DirectorySeparatorChar)), name, false));
        WriteList(listPath, before, order, after, block, lines, manifest);

        if (files.Count == 0 && manifest.Files.Count == 0)
            File.Delete(manifestPath);
        else
            WriteManifest(manifestPath, manifest);
        foreach (var folder in new[] { targetDir, Path.GetDirectoryName(targetDir)! }.Where(folder => !Directory.EnumerateFileSystemEntries(folder).Any()))
            Directory.Delete(folder);
    }

    public static void AdoptChanges(string package, string gameId, string hostDir, ModSettings settings) {
        var targetDir = FileManagement.ResolveCase(hostDir, IrxRelease.FolderName, gameId);
        var manifestPath = Path.Combine(targetDir, ManifestName);
        if (!File.Exists(manifestPath)) return;
        var manifest = ReadManifest(manifestPath);
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectFiles(FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId), files, new Dictionary<string, string>(), new HashSet<string>());
        if (!AdoptChanges(files, targetDir, manifest, settings)) return;
        settings.Save();
        WriteManifest(manifestPath, manifest);
    }

    public static Dictionary<string, string> FindLines(string pluginDir) {
        var lines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CollectFiles(pluginDir, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), lines, new HashSet<string>());
        return lines;
    }

    public static string OptionsOf(string line) => Regex.Replace(line.Trim(), @"^\S+\s*", "");

    private static string PrepareFolder(string parent, string name) {
        var target = Path.Combine(parent, name);
        var existing = FileManagement.ResolveCase(parent, name);
        if (existing != target)
            Directory.Move(existing, target);
        return target;
    }

    private static Manifest ReadManifest(string path) {
        if (!File.Exists(path)) return new Manifest();
        try {
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path)) ?? new Manifest();
        }
        catch (JsonException ex) {
            ParallelLogger.Log($"[WARNING] Couldn't read {path} ({ex.Message})");
            return new Manifest();
        }
    }

    private static void WriteManifest(string path, Manifest manifest) => File.WriteAllText(path, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

    private static void AddFile(Dictionary<string, string> files, string name, string source) {
        if (files.TryGetValue(name, out var current) && IsPlugin(name)) {
            var (oldModule, newModule) = (new IrxModule(current), new IrxModule(source));
            if (oldModule.SharesLibraryWith(newModule) && oldModule.IsNewerThan(newModule)) return;
        }
        files.Remove(name);
        files[name] = source;
    }

    private static void CollectFiles(string pluginDir, Dictionary<string, string> files, Dictionary<string, string> lines, HashSet<string> loaderFiles) {
        if (!Directory.Exists(pluginDir)) return;
        var listPath = FileManagement.ResolveCase(pluginDir, ListName);
        foreach (var file in Directory.GetFiles(pluginDir, "*", SearchOption.AllDirectories).Where(file => file != listPath && !FileManagement.IsVersionControl(Path.GetRelativePath(pluginDir, file))).Order(StringComparer.Ordinal))
            if (!loaderFiles.Contains(Path.GetRelativePath(pluginDir, file)))
                AddFile(files, Path.GetRelativePath(pluginDir, file), IsPlugin(file) ? RebuiltIrx.Find(file) ?? file : file);

        var entries = File.Exists(listPath) ? File.ReadAllLines(listPath).Where(line => !line.TrimStart().StartsWith('#')) : FindIn(pluginDir, false).Order(StringComparer.Ordinal).Select(Path.GetFileName);
        foreach (var line in entries) {
            var plugin = PluginOf(line!);
            if (plugin != null && !plugin.Equals(IrxRelease.CoreName, StringComparison.OrdinalIgnoreCase))
                lines[plugin] = line!.Trim();
        }
    }

    public static IEnumerable<string> FindIn(string folder, bool recursive = true) => Directory.Exists(folder) ? FileManagement.FindFiles(folder, "*", recursive).Where(IsPlugin) : [];

    private static bool IsPlugin(string name) => Extensions.Contains(Path.GetExtension(name).ToLowerInvariant());

    public static List<string> FindUnbuilt(string pluginDir) => FileManagement.ResolveCase(pluginDir, ListName) is var listPath && File.Exists(listPath) ? File.ReadAllLines(listPath).Where(line => !line.TrimStart().StartsWith('#')).Select(PluginOf).OfType<string>().Where(plugin => !File.Exists(FileManagement.ResolveCase(pluginDir, plugin))).ToList() : new();

    private static string? PluginOf(string line) {
        var match = Regex.Match(line, @"^[\s#]*(\S+\.(?:irx|ram))(\s|$)", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static List<string> OrderPlugins(Dictionary<string, string> files, IEnumerable<string> plugins, HashSet<string> userPlugins, string targetDir) {
        var modules = files.Keys.Where(IsPlugin).ToDictionary(name => name, name => new IrxModule(files[name]), StringComparer.OrdinalIgnoreCase);
        var userLibraries = userPlugins.Select(name => FileManagement.ResolveCase(targetDir, name)).Where(File.Exists).SelectMany(path => new IrxModule(path).Exports).Select(library => library.Name).ToHashSet();
        var order = new List<string>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Visit(string plugin) {
            if (!visited.Add(plugin)) return;
            if (!modules.TryGetValue(plugin, out var module)) {
                ParallelLogger.Log($"[WARNING] Skipped {plugin} from {ListName} (missing)");
                return;
            }
            foreach (var used in modules.Values.Where(other => !other.FileName.Equals(IrxRelease.CoreName, StringComparison.OrdinalIgnoreCase) && module.Mentions(other)))
                Visit(used.FileName);
            foreach (var library in module.Imports) {
                var provider = modules.Values.FirstOrDefault(other => other.Exports.Any(export => export.Name == library))?.FileName;
                if (provider == null) {
                    if (!userLibraries.Contains(library))
                        ParallelLogger.Log($"[WARNING] {plugin} won't load, {library} is missing");
                    continue;
                }
                if (!provider.Equals(IrxRelease.CoreName, StringComparison.OrdinalIgnoreCase))
                    Visit(provider);
            }
            order.Add(files.Keys.First(name => name.Equals(plugin, StringComparison.OrdinalIgnoreCase)));
        }

        foreach (var plugin in plugins.OrderBy(name => !name.Equals(PnachPlugin.FileName, StringComparison.OrdinalIgnoreCase)))
            Visit(plugin);
        return order.Where(plugin => !userPlugins.Contains(plugin)).ToList();
    }

    public static long WorkOf(List<string> packages, string gameId, IrxRelease? release) => CopySteps * packages.Select(package => FileManagement.ResolveCase(package, IrxRelease.FolderName, gameId)).Append(release?.PluginDir ?? "").Sum(folder => BuildProgress.WorkOf(folder));

    private static void CopyFiles(Dictionary<string, string> files, string targetDir, Manifest manifest, HashSet<string> loaderFiles, ModSettings settings, Func<string, List<ActiveRule>> rulesOf) {
        var installed = new Dictionary<string, string>(manifest.Files, StringComparer.OrdinalIgnoreCase);
        var stamps = new Dictionary<string, string>(manifest.Stamps, StringComparer.OrdinalIgnoreCase);
        var progress = new ProgressLog("Checking and copying IRX files") { Total = files.Values.Sum(source => new FileInfo(source).Length) };
        manifest.Files = new Dictionary<string, string>(installed, StringComparer.OrdinalIgnoreCase);
        manifest.Stamps = new Dictionary<string, string>(stamps, StringComparer.OrdinalIgnoreCase);
        foreach (var unfinished in Directory.GetFiles(targetDir, $"*{UnfinishedExtension}", SearchOption.AllDirectories))
            File.Delete(unfinished);
        BuildProgress.Begin(BuildSteps.Irx, progress.Total * CopySteps + files.Count * BuildProgress.FileWork);
        long finished = 0;
        foreach (var (name, source) in files) {
            progress.Add(new FileInfo(source).Length);
            BuildProgress.Reach(finished);
            finished += new FileInfo(source).Length * CopySteps + BuildProgress.FileWork;
            var target = FileManagement.ResolveCase(targetDir, name);
            if (IsSettings(name) && InstallSettings(name, source, target, manifest, settings, rulesOf(name))) {
                WriteManifest(Path.Combine(targetDir, ManifestName), manifest);
                installed.Remove(name);
                continue;
            }
            if (stamps.TryGetValue(name, out var stamp) && installed.ContainsKey(name) && stamp == StampOf(source, target)) {
                installed.Remove(name);
                continue;
            }
            var sourceHash = HashOf(source);
            var wasInstalled = installed.Remove(name, out var installedHash);
            if (File.Exists(target)) {
                var targetHash = HashOf(target);
                if (targetHash == sourceHash) {
                    if (wasInstalled) {
                        manifest.Files[name] = sourceHash;
                        manifest.Stamps[name] = StampOf(source, target);
                    }
                    continue;
                }
                var isUntouched = wasInstalled && targetHash == installedHash;
                var isUpdate = loaderFiles.Contains(name) || IsPlugin(name) && new IrxModule(source).IsNewerThan(new IrxModule(target));
                if (!isUntouched && !isUpdate) {
                    ParallelLogger.Log(wasInstalled ? $"[INFO] Kept your {name}" : $"[WARNING] Kept existing {name} in {targetDir}");
                    continue;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            BuildProgress.Copy(source, target + UnfinishedExtension, false);
            File.Move(target + UnfinishedExtension, target, true);
            manifest.Files[name] = sourceHash;
            manifest.Stamps[name] = StampOf(source, target);
            WriteManifest(Path.Combine(targetDir, ManifestName), manifest);
            ParallelLogger.Log($"[INFO] Copied {name} to {targetDir}");
        }

        foreach (var (name, hash) in installed) {
            manifest.Files.Remove(name);
            manifest.Stamps.Remove(name);
            manifest.Settings.Remove(name);
            var target = FileManagement.ResolveCase(targetDir, name);
            if (!File.Exists(target)) continue;
            var isUntouched = stamps.TryGetValue(name, out var stamp) && stamp.EndsWith($"|{StampOf(target)}") || HashOf(target) == hash;
            if (!isUntouched) {
                ParallelLogger.Log($"[INFO] Kept your {name}");
                continue;
            }
            File.Delete(target);
            ParallelLogger.Log($"[INFO] Removed {name} from {targetDir}");
            for (var folder = Path.GetDirectoryName(target)!; folder != targetDir && !Directory.EnumerateFileSystemEntries(folder).Any(); folder = Path.GetDirectoryName(folder)!)
                Directory.Delete(folder);
        }
    }

    private static bool IsSettings(string name) => Path.GetExtension(name).Equals(".toml", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> CommentsOf(string text) => text.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith('#'));

    private static TomlFile? ReadSettings(string path, Func<string, string?>? message = null) {
        try {
            return TomlFile.Read(path);
        }
        catch (FormatException ex) {
            if (message?.Invoke(ex.Message) is { } text) ParallelLogger.Log(text);
            return null;
        }
    }

    private static bool AdoptChanges(Dictionary<string, string> files, string targetDir, Manifest manifest, ModSettings settings) {
        var isChanged = false;
        foreach (var name in manifest.Files.Keys.Where(IsSettings).ToList()) {
            var target = FileManagement.ResolveCase(targetDir, name);
            if (!File.Exists(target) || HashOf(target) == manifest.Files[name]) continue;
            var last = manifest.Settings.GetValueOrDefault(name);
            var source = files.GetValueOrDefault(name);
            var before = last != null ? new TomlFile(last.Text) : source == null ? null : ReadSettings(source);
            var now = before == null ? null : ReadSettings(target);
            var adopted = now == null ? new List<string>() : settings.Adopt(name, before!, now, source == null ? null : ReadSettings(source));
            if (adopted.Count == 0) continue;
            manifest.Settings[name] = new SettingsFile(last?.Source ?? HashOf(source!), now!.Text, last?.HasOwnComments == true || !CommentsOf(now.Text).SequenceEqual(CommentsOf(before!.Text)));
            manifest.Files[name] = HashOf(target);
            isChanged = true;
            ParallelLogger.Log($"[INFO] Saved your changes to {name}: {string.Join(", ", adopted)}");
        }

        foreach (var line in ReadList(Path.Combine(targetDir, ListName)).Block.Select(line => line.Trim()).Where(line => !line.StartsWith('#'))) {
            if (PluginOf(line) is not { } plugin || manifest.Lines.Keys.FirstOrDefault(name => name.Equals(plugin, StringComparison.OrdinalIgnoreCase)) is not { } known || manifest.Lines[known] == line) continue;
            settings.SetOptions(plugin, OptionsOf(line), manifest.Changes.GetValueOrDefault(known) ?? []);
            manifest.Changes.Remove(known);
            manifest.Lines[known] = line;
            isChanged = true;
            ParallelLogger.Log($"[INFO] Saved your changes to {ListName}: {line}");
        }
        return isChanged;
    }

    private static bool InstallSettings(string name, string source, string target, Manifest manifest, ModSettings settings, List<ActiveRule> rules) {
        var package = ReadSettings(source, message => $"[WARNING] Couldn't read the settings in {name} ({message})");
        if (package == null) {
            manifest.Settings.Remove(name);
            return false;
        }
        var sourceHash = HashOf(source);
        var defaults = SettingRules.Apply(name, package, rules);
        var finished = settings.ApplyTo(name, defaults);
        foreach (var (rule, usedPackage) in rules.Where(rule => finished.Find(rule.Rule.Key) is { } entry && defaults.Find(entry.Key) is { } wanted && wanted.Value.Equals(entry.Value) && !wanted.Value.Equals(package.Find(entry.Key)?.Value) && !settings.HasPicked(name, entry.Key)))
            SettingRules.Log(name, $"{rule.Key} = {finished.Find(rule.Key)!.Value.Raw}", usedPackage);
        var wasInstalled = manifest.Files.TryGetValue(name, out var installedHash);
        TomlFile? current = null;
        if (File.Exists(target)) {
            if (!wasInstalled && (HashOf(target) != sourceHash || finished.Text == package.Text)) return false;
            var isUntouched = HashOf(target) == installedHash;
            current = ReadSettings(target, message => isUntouched ? null : $"[WARNING] Couldn't apply Configure to your {name} ({message})");
            if (current == null && !isUntouched) return true;
        }

        var last = manifest.Settings.GetValueOrDefault(name);
        var hasOwnComments = current != null && last != null && (last.HasOwnComments || !CommentsOf(current.Text).SequenceEqual(CommentsOf(last.Text)));
        var isUpToDate = current != null && last?.Source == sourceHash && current.Entries.All(entry => finished.Find(entry.Key) != null);
        if (isUpToDate)
            finished = current!.With(finished.Entries.ToDictionary(entry => entry.Key, entry => entry.Value));
        if (finished.Text == current?.Text) {
            manifest.Settings[name] = new SettingsFile(sourceHash, last?.Text ?? finished.Text, hasOwnComments);
            manifest.Files.TryAdd(name, sourceHash);
            return true;
        }
        if (hasOwnComments && !isUpToDate)
            ParallelLogger.Log($"[INFO] Updated {name}. Your comments were removed");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        TomlFile.Write(target + UnfinishedExtension, finished.Text);
        File.Move(target + UnfinishedExtension, target, true);
        manifest.Files[name] = HashOf(target);
        manifest.Settings[name] = new SettingsFile(sourceHash, finished.Text, hasOwnComments && isUpToDate);
        ParallelLogger.Log($"[INFO] Copied {name}{(finished.Text == defaults.Text ? "" : " with your settings")} to {Path.GetDirectoryName(target)}");
        return true;
    }

    private static (List<string> Before, List<string> Block, List<string> After) ReadList(string path) {
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        var start = lines.FindIndex(line => line.Trim() == BlockStart);
        var end = start < 0 ? -1 : lines.FindIndex(start, line => line.Trim() == BlockEnd);
        if (end < 0) return (lines, new List<string>(), new List<string>());
        return (lines.Take(start).ToList(), lines.GetRange(start + 1, end - start - 1), lines.Skip(end + 1).ToList());
    }

    private static void WriteList(string path, List<string> before, List<string> order, List<string> after, List<string> block, Dictionary<string, string> defaults, Manifest manifest) {
        var oldDefaults = new Dictionary<string, string>(manifest.Lines, StringComparer.OrdinalIgnoreCase);
        manifest.Lines.Clear();
        var entries = new List<string>();
        foreach (var plugin in order) {
            var defaultLine = defaults.TryGetValue(plugin, out var line) ? Regex.Replace(line, @"^\S+", plugin.Replace("$", "$$")) : plugin;
            var currentLine = block.FirstOrDefault(entry => plugin.Equals(PluginOf(entry), StringComparison.OrdinalIgnoreCase));
            var isEdited = currentLine != null && oldDefaults.TryGetValue(plugin, out var oldDefault) && currentLine.Trim() != oldDefault;
            entries.Add(isEdited ? currentLine! : defaultLine);
            manifest.Lines[plugin] = defaultLine;
        }

        var result = new List<string>(before);
        if (entries.Count > 0)
            result.AddRange(entries.Prepend(BlockStart).Append(BlockEnd));
        result.AddRange(after);
        if (result.Count == 0) {
            File.Delete(path);
            return;
        }

        var text = string.Join("\n", result) + "\n";
        if (Encoding.UTF8.GetByteCount(text) > MaxListSize)
            ParallelLogger.Log($"[ERROR] {path} is over {MaxListSize} bytes, the last plugins won't load");
        File.WriteAllText(path, text);
        foreach (var entry in entries)
            ParallelLogger.Log($"[INFO] IRX plugin: {entry}");
    }

    private static string StampOf(string source, string target) => $"{source}|{StampOf(source)}|{StampOf(target)}";

    private static string StampOf(string path) {
        if (!File.Exists(path)) return "missing";
        var file = new FileInfo(File.ResolveLinkTarget(path, true)?.FullName ?? path);
        return $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
    }

    private static string HashOf(string path) => BuildProgress.HashOf(path, HashAlgorithmName.SHA256);
}
