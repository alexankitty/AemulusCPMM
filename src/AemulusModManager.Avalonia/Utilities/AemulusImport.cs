using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using AemulusModManager.Utilities;
using AemulusModManager.Utilities.PackageUpdating;

namespace AemulusModManager.Avalonia.Utilities;

public class AemulusImport {
    private const string OldRoyalName = "Persona 5 Royal";
    private const string RoyalName = "Persona 5 Royal (PS4)";
    private const string OldRoyalVersion = "< 1.02";
    private const string RoyalVersion = ">= 1.02";
    private const int MaxNames = 5;

    private static readonly XmlSerializer ConfigSerializer = new(typeof(AemulusConfig));
    private static readonly XmlSerializer LoadoutSerializer = new(typeof(Packages));

    private static readonly Dictionary<string, PropertyInfo> Settings = new Dictionary<string, string> {
        ["Persona 1 (PSP)"] = nameof(AemulusConfig.p1pspConfig),
        ["Persona 3 FES"] = nameof(AemulusConfig.p3fConfig),
        ["Persona 3 Portable"] = nameof(AemulusConfig.p3pConfig),
        ["Persona 4 Golden"] = nameof(AemulusConfig.p4gConfig),
        ["Persona 4 Golden (Vita)"] = nameof(AemulusConfig.p4gVitaConfig),
        ["Persona 5"] = nameof(AemulusConfig.p5Config),
        [RoyalName] = nameof(AemulusConfig.p5rConfig),
        ["Persona 5 Royal (Switch)"] = nameof(AemulusConfig.p5rSwitchConfig),
        ["Persona 5 Strikers"] = nameof(AemulusConfig.p5sConfig),
        ["Persona Q"] = nameof(AemulusConfig.pqConfig),
        ["Persona Q2"] = nameof(AemulusConfig.pq2Config),
    }.ToDictionary(entry => entry.Key, entry => typeof(AemulusConfig).GetProperty(entry.Value)!);

    private static readonly Dictionary<string, string> GamePaths = new() {
        ["modDir"] = "output folder", ["isoPath"] = "ISO", ["exePath"] = "P4G.exe", ["gamePath"] = "game", ["ROMPath"] = "ROM", ["elfPath"] = "ELF",
    };

    private static readonly Dictionary<string, string> EmulatorPaths = new() {
        ["launcherPath"] = "launcher", ["reloadedPath"] = "launcher", ["cheatsPath"] = "cheats", ["cheatsWSPath"] = "patches", ["texturesPath"] = "textures",
    };

    private static readonly HashSet<string> LoadoutNames = ["loadout", "lastLoadout", "lastUnpacked"];

    private record Copy(string Source, string Target);

    private record Loadout(string Name, string OldName, List<Package> Packages, bool ShowsHidden);

    private class Game(string name) {
        public string Name { get; } = name;
        public List<Copy> Packages { get; } = [];
        public List<Loadout> Loadouts { get; } = [];
        public List<(PropertyInfo Property, object? Value)> Changes { get; } = [];
        public List<string> MissingPaths { get; } = [];
        public List<string> Failed { get; } = [];
        public string? LastLoadout { get; set; }
        public bool KeepsSettings { get; set; }
        public Copy? Base { get; set; }
        public string BaseVariant { get; set; } = "";
        public bool HasNews => Packages.Count + Loadouts.Count + Changes.Count > 0 || Base != null;
        public List<string> HiddenNames => Loadouts.SelectMany(loadout => loadout.Packages).Where(package => package.enabled && package.hidden).Select(package => package.name).Distinct().ToList();
        public string Contents => string.Join(", ", new[] { CountOf(Packages.Count, "package"), CountOf(Loadouts.Count, "loadout"), Changes.Count > 0 ? "settings" : "", Base != null ? "base files" : "" }.Where(part => part != ""));
    }

    private readonly AemulusConfig _config;
    private readonly AemulusConfig _oldConfig;
    private readonly bool _isNew;
    private readonly List<Game> _games = [];
    private long _files;

    public string Folder { get; }
    public long Size { get; private set; }
    public bool HasNews => _games.Any(game => game.HasNews);

    private static string StagingDir => Path.Combine(AppPaths.DataDir, "Import");

    private AemulusImport(string folder, AemulusConfig config) {
        Folder = folder;
        _config = config;
        _oldConfig = Read<AemulusConfig>(FileManagement.ResolveCase(folder, "Config", "Config.xml"), ConfigSerializer) ?? new AemulusConfig();
        _isNew = Settings.All(entry => !IsSetUp(entry.Value.GetValue(config)) && !HasEntries(Path.Combine(AppPaths.PackagesDir, entry.Key)));
        foreach (var name in Settings.Keys) {
            var game = new Game(name);
            var paths = FindPackages(game);
            FindLoadouts(game, paths);
            FindSettings(game);
            FindBaseFiles(game);
            _games.Add(game);
        }
        foreach (var copy in _games.SelectMany(game => game.Packages.Append(game.Base)).OfType<Copy>()) {
            foreach (var file in FilesOf(copy.Source)) {
                Size += file.Length;
                _files++;
            }
        }
    }

    public static AemulusImport? Open(string folder, AemulusConfig config) {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        return new[] { root, Path.GetDirectoryName(root) }.FirstOrDefault(IsAemulus) is { } found ? new AemulusImport(found, config) : null;
    }

    private static bool IsAemulus(string? folder) => folder != null && !folder.Equals(AppPaths.DataDir, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
        && Directory.Exists(FileManagement.ResolveCase(folder, "Packages")) && Directory.Exists(FileManagement.ResolveCase(folder, "Config"));

    private static string CountOf(int count, string name) => count == 0 ? "" : $"{count} {name}{(count == 1 ? "" : "s")}";

    private static bool HasEntries(string folder) => Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

    private static IEnumerable<FileInfo> FilesOf(string folder) => new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories);

    private static bool IsPath(PropertyInfo property) => GamePaths.ContainsKey(property.Name) || EmulatorPaths.ContainsKey(property.Name);

    private static bool IsSetUp(object? settings) => settings != null && settings.GetType().GetProperties().Any(property => IsPath(property) && !string.IsNullOrEmpty((string?)property.GetValue(settings)));

    private static T? Read<T>(string file, XmlSerializer serializer) where T : class {
        if (!File.Exists(file)) return null;
        try {
            using var stream = File.OpenRead(file);
            return (T?)serializer.Deserialize(stream);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't read {file} ({ex.Message})");
            return null;
        }
    }

    private string FolderOf(string kind, string game) => new[] { game, game == RoyalName ? OldRoyalName : game }.Select(name => FileManagement.ResolveCase(Folder, kind, name)).FirstOrDefault(HasEntries) ?? "";

    private static string FindFreeName(string name, Func<string, bool> isTaken) {
        var free = name;
        for (var index = 2; isTaken(free); index++) free = $"{name} ({index})";
        return free;
    }

    private Dictionary<string, string> FindPackages(Game game) {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var folder = FolderOf("Packages", game.Name);
        if (folder == "") return paths;
        var target = Path.Combine(AppPaths.PackagesDir, game.Name);
        var installed = Directory.Exists(target) ? Directory.GetDirectories(target).Select(path => (Name: Path.GetFileName(path), Id: PackageInstaller.IdOf(path))).ToList() : [];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase)) {
            var name = Path.GetFileName(package);
            var id = PackageInstaller.IdOf(package);
            var same = installed.Where(other => other.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (other.Id == id || other.Id == "" || id == ""))
                .Concat(installed.Where(other => id != "" && other.Id == id && !PackageInstaller.IsOldCopy(other.Name))).Select(other => other.Name).FirstOrDefault();
            if (same != null)
                ParallelLogger.Log($"[INFO] {name} is already installed for {game.Name}");
            else {
                same = FindFreeName(name, free => taken.Contains(free) || Directory.Exists(Path.Combine(target, free)));
                taken.Add(same);
                game.Packages.Add(new Copy(package, Path.Combine(target, same)));
            }
            paths.TryAdd(name, same);
        }
        return paths;
    }

    private void FindLoadouts(Game game, Dictionary<string, string> paths) {
        var folder = FolderOf("Config", game.Name);
        var files = folder == "" ? [] : FileManagement.FindFiles(folder, "*.xml", false).Order(StringComparer.OrdinalIgnoreCase).DistinctBy(Path.GetFileNameWithoutExtension).ToDictionary(file => Path.GetFileNameWithoutExtension(file), file => file);
        if (!files.ContainsKey("Default")) files["Default"] = FileManagement.ResolveCase(Folder, "Config", $"{game.Name.Replace(" ", "")}Packages.xml");
        var target = Path.Combine(AppPaths.ConfigDir, game.Name);
        var hasLoadouts = Directory.Exists(target) && Directory.GetFiles(target, "*.xml").Any(file => Read<Packages>(file, LoadoutSerializer) is not { packages.Count: 0 });
        var settings = Settings[game.Name].GetValue(_oldConfig);
        var last = new[] { "loadout", "lastLoadout" }.Select(name => settings?.GetType().GetProperty(name)?.GetValue(settings) as string).FirstOrDefault(name => !string.IsNullOrEmpty(name));
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (oldName, file) in files) {
            if (Read<Packages>(file, LoadoutSerializer) is not { } loadout) {
                if (File.Exists(file)) game.Failed.Add(oldName);
                continue;
            }
            var packages = loadout.packages.Where(package => package.path != null && paths.ContainsKey(package.path)).DistinctBy(package => paths[package.path]).ToList();
            foreach (var package in packages) package.path = paths[package.path];
            if (packages.Count == 0) continue;
            if (!_isNew && _oldConfig.bottomUpPriority != _config.bottomUpPriority) packages.Reverse();
            var (name, isSame) = FindLoadoutName(target, oldName, packages, taken);
            if (!isSame) {
                taken.Add(name);
                game.Loadouts.Add(new Loadout(name, oldName, packages, loadout.showHiddenPackages));
            }
            if (!hasLoadouts && oldName == last) game.LastLoadout = name;
        }
    }

    private static (string Name, bool IsSame) FindLoadoutName(string folder, string name, List<Package> packages, HashSet<string> taken) {
        for (var index = 1; ; index++) {
            var free = index == 1 ? name : $"{name} ({index})";
            if (taken.Contains(free)) continue;
            var file = Path.Combine(folder, $"{free}.xml");
            var existing = Read<Packages>(file, LoadoutSerializer);
            if (!File.Exists(file) || existing is { packages.Count: 0 }) return (free, false);
            if (existing != null && IsSame(existing, packages)) return (free, true);
        }
    }

    private static bool IsSame(Packages existing, List<Package> packages) {
        var paths = packages.Select(package => package.path).ToHashSet();
        return existing.packages.Where(package => paths.Contains(package.path)).Select(package => (package.path, package.enabled, package.hidden)).SequenceEqual(packages.Select(package => (package.path, package.enabled, package.hidden)));
    }

    private void FindSettings(Game game) {
        if (Settings[game.Name].GetValue(_oldConfig) is not { } old) return;
        if (game.Name == RoyalName && _oldConfig.p5rConfig!.version != OldRoyalVersion) _oldConfig.p5rConfig.version = RoyalVersion;
        if (!IsSetUp(old)) return;
        var current = Settings[game.Name].GetValue(_config);
        game.KeepsSettings = IsSetUp(current);
        if (game.KeepsSettings) return;
        var defaults = Activator.CreateInstance(old.GetType())!;
        foreach (var property in old.GetType().GetProperties().Where(property => !LoadoutNames.Contains(property.Name))) {
            var value = property.GetValue(old);
            if (IsPath(property) && value is string { Length: > 0 } path) {
                value = FindPath(path, EmulatorPaths.ContainsKey(property.Name));
                if (value == null) {
                    ParallelLogger.Log($"[WARNING] {path} not found for {game.Name}");
                    if (game.Name != "Persona 3 FES" || property.Name == "launcherPath" || GamePaths.ContainsKey(property.Name)) game.MissingPaths.Add(GamePaths.GetValueOrDefault(property.Name) ?? EmulatorPaths[property.Name]);
                    continue;
                }
            }
            if (value != null && !value.Equals(property.GetValue(defaults)) && !value.Equals(property.GetValue(current ?? defaults))) game.Changes.Add((property, value));
        }
    }

    private void FindBaseFiles(Game game) {
        var folder = FolderOf("Original", game.Name);
        if (folder == "" || !BaseFiles.HasFilesIn(folder, game.Name) || !BaseFiles.IsEmpty(game.Name)) return;
        game.Base = new Copy(folder, Path.Combine(AppPaths.OriginalDir, game.Name));
        game.BaseVariant = BaseFiles.VariantOf(game.Name, game.Name == RoyalName ? _oldConfig.p5rConfig?.language : _oldConfig.p4gConfig?.cpkLang, _oldConfig.p5rConfig?.version);
    }

    private string? FindPath(string path, bool isForEmulator) {
        if (Path.Exists(path)) return path;
        if (OperatingSystem.IsWindows() || isForEmulator || !Regex.IsMatch(path, @"^[A-Za-z]:[\\/].")) return null;
        var found = FindDrives(char.ToLowerInvariant(path[0])).Select(drive => FindOn(drive, path[3..])).OfType<string>().Distinct().ToList();
        return found.Count == 1 ? found[0] : null;
    }

    private static string? FindOn(string drive, string path) {
        try {
            return FileManagement.ResolveCase(drive, path) is var found && Path.Exists(found) ? found : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private List<string> FindDrives(char letter) {
        for (var folder = Folder; folder != null; folder = Path.GetDirectoryName(folder)) {
            var drives = Path.Combine(folder, "dosdevices");
            if (Directory.Exists(drives)) return Directory.ResolveLinkTarget(Path.Combine(drives, $"{letter}:"), true) is { } drive ? [drive.FullName] : [];
        }
        if (letter == 'z') return ["/"];
        const string mounts = "/proc/self/mounts";
        return !File.Exists(mounts) ? [] : File.ReadLines(mounts).Select(line => line.Split(' ')).Where(mount => mount[2] is "ntfs" or "ntfs3" or "fuseblk" or "exfat" or "vfat" or "fuse.ntfs-3g")
            .Select(mount => Regex.Unescape(mount[1])).Where(drive => FindOn(drive, "Windows/System32") != null == (letter == 'c')).ToList();
    }

    public string Question => $"Import from {Folder}?\n{Contents}{(Size > 0 ? $"\n\n{StringConverters.FormatSize(Size)} will be copied." : "")}";

    private string Contents => string.Join('\n', _games.Where(game => game.HasNews).Select(game => $"- {game.Name}: {game.Contents}"));

    public string Report {
        get {
            var report = Contents == "" ? "Nothing was imported." : $"Imported:\n{Contents}";
            void Add(string title, Func<Game, IEnumerable<string>> namesOf) {
                var lines = _games.Select(game => (game.Name, Names: namesOf(game).Distinct().ToList())).Where(entry => entry.Names.Count > 0)
                    .Select(entry => $"- {entry.Name}: {string.Join(", ", entry.Names.Take(MaxNames))}{(entry.Names.Count > MaxNames ? $" and {entry.Names.Count - MaxNames} more" : "")}").ToList();
                if (lines.Count > 0) report += $"\n\n{title}\n{string.Join('\n', lines)}";
            }
            Add("Couldn't be copied. Check log for details:", game => game.Failed);
            Add("Renamed loadouts:", game => game.Loadouts.Where(loadout => loadout.Name != loadout.OldName).Select(loadout => loadout.Name));
            Add("Not found, set in config:", game => game.MissingPaths);
            Add("Hidden, so not built:", game => game.HiddenNames);
            var kept = _games.Where(game => game.KeepsSettings).Select(game => game.Name).ToList();
            return kept.Count == 0 ? report : $"{report}\n\nSettings kept: {string.Join(", ", kept)}";
        }
    }

    public string FindSpaceProblem() => new DriveInfo(AppPaths.DataDir).AvailableFreeSpace is var free && free < Size ? $"The import needs {StringConverters.FormatSize(Size)}, {StringConverters.FormatSize(free)} is free." : "";

    public void Run() {
        BuildProgress.Plan((BuildSteps.Importing, Size + _files * BuildProgress.FileWork));
        BuildProgress.Begin(BuildSteps.Importing, Size + _files * BuildProgress.FileWork);
        try {
            DeleteStaging();
            foreach (var game in _games.Where(game => game.HasNews || game.LastLoadout != null)) {
                ParallelLogger.Log($"[INFO] Importing {game.Name}");
                AddPackages(game);
                AddLoadouts(game);
                AddBaseFiles(game);
                AddSettings(game);
            }
            if (!_isNew) return;
            _config.bottomUpPriority = _oldConfig.bottomUpPriority;
            _config.darkMode = _oldConfig.darkMode;
            _config.updateAemulus = _oldConfig.updateAemulus;
            var last = _oldConfig.game == OldRoyalName ? RoyalName : _oldConfig.game;
            if (Settings.ContainsKey(last)) _config.game = last;
        }
        finally {
            DeleteStaging();
        }
    }

    private static void AddPackages(Game game) {
        foreach (var copy in game.Packages.Where(copy => !CopyFolder(copy)).ToList()) {
            game.Packages.Remove(copy);
            game.Failed.Add(Path.GetFileName(copy.Source));
            foreach (var loadout in game.Loadouts) loadout.Packages.RemoveAll(package => package.path == Path.GetFileName(copy.Target));
        }
    }

    private static void AddLoadouts(Game game) {
        var folder = Path.Combine(AppPaths.ConfigDir, game.Name);
        Directory.CreateDirectory(folder);
        foreach (var loadout in game.Loadouts.ToList()) {
            try {
                using var stream = File.Create(Path.Combine(folder, $"{loadout.Name}.xml"));
                LoadoutSerializer.Serialize(stream, new Packages { packages = [.. loadout.Packages], showHiddenPackages = loadout.ShowsHidden });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                ParallelLogger.Log($"[ERROR] Couldn't add the loadout {loadout.Name} ({ex.Message})");
                game.Loadouts.Remove(loadout);
                game.Failed.Add(loadout.OldName);
            }
        }
    }

    private static void AddBaseFiles(Game game) {
        if (game.Base == null) return;
        if (Directory.Exists(game.Base.Target)) Directory.Delete(game.Base.Target, true);
        if (CopyFolder(game.Base)) {
            BaseFiles.Finish(game.Name, game.BaseVariant);
            return;
        }
        game.Base = null;
        game.Failed.Add("base files");
    }

    private void AddSettings(Game game) {
        var property = Settings[game.Name];
        var settings = property.GetValue(_config) ?? Activator.CreateInstance(property.PropertyType)!;
        foreach (var (changed, value) in game.Changes) changed.SetValue(settings, value);
        if (game.LastLoadout != null) property.PropertyType.GetProperty("lastLoadout")!.SetValue(settings, game.LastLoadout);
        property.SetValue(_config, settings);
    }

    private static bool CopyFolder(Copy copy) {
        try {
            var staging = Path.Combine(StagingDir, Path.GetFileName(copy.Target));
            Directory.CreateDirectory(staging);
            foreach (var file in FilesOf(copy.Source)) {
                var target = Path.Combine(staging, Path.GetRelativePath(copy.Source, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                BuildProgress.Copy(file.FullName, target, false);
                if (file.IsReadOnly) new FileInfo(target).IsReadOnly = false;
                BuildProgress.Add(BuildProgress.FileWork);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(copy.Target)!);
            return FileManagement.MoveFolder(staging, copy.Target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            ParallelLogger.Log($"[ERROR] Couldn't copy {copy.Source} ({ex.Message})");
            return false;
        }
    }

    private static void DeleteStaging() {
        if (Directory.Exists(StagingDir)) Directory.Delete(StagingDir, true);
    }
}
