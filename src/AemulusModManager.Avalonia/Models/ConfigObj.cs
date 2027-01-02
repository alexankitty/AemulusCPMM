using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using System.Xml.Serialization;
using AemulusModManager.Avalonia.Utilities;
using AemulusModManager.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AemulusModManager;

// Old config
public class Config {
    // Keep to transfer data to new config
    public ObservableCollection<Package> package { get; set; } = new();
    public string modDir { get; set; } = "";
    public string exePath { get; set; } = "";
    public string reloadedPath { get; set; } = "";
    public bool emptySND { get; set; }
    public bool useCpk { get; set; }
    public string cpkLang { get; set; } = "";
}

public class AemulusConfig {
    public string game { get; set; } = "";
    public bool bottomUpPriority { get; set; }
    public bool updateAemulus { get; set; } = true;
    public bool darkMode { get; set; } = true;
    public bool showHiddenPackages { get; set; } = false;
    public bool skipProtocolPrompt { get; set; }
    public List<ConflictAnswer> conflictAnswers { get; set; } = new();
    public List<DeclinedMod> declinedMods { get; set; } = new();
    public ConfigP3F? p3fConfig { get; set; }
    public ConfigP3P? p3pConfig { get; set; }
    public ConfigP4G? p4gConfig { get; set; }
    public ConfigP4GVita? p4gVitaConfig { get; set; }
    public ConfigP5? p5Config { get; set; }
    public ConfigP5R? p5rConfig { get; set; }
    public ConfigP5RSwitch? p5rSwitchConfig { get; set; }
    public ConfigP5S? p5sConfig { get; set; }
    public ConfigPQ? pqConfig { get; set; }
    public ConfigPQ2? pq2Config { get; set; }
    public ConfigP1PSP? p1pspConfig { get; set; }
    public double? LeftGridWidth { get; set; }
    public double? RightGridWidth { get; set; }
    public double? TopGridHeight { get; set; }
    public double? BottomGridHeight { get; set; }
    public double? RightTopGridHeight { get; set; }
    public double? RightBottomGridHeight { get; set; }
    public double? Height { get; set; }
    public double? Width { get; set; }
    public bool Maximized { get; set; }
}

public class DeclinedMod {
    [XmlAttribute] public string game { get; set; } = "";
    [XmlAttribute] public string package { get; set; } = "";
    [XmlAttribute] public string needs { get; set; } = "";
}

public class ConflictAnswer {
    [XmlAttribute] public string game { get; set; } = "";
    [XmlAttribute] public string package { get; set; } = "";
    [XmlAttribute] public string other { get; set; } = "";
    [XmlAttribute] public string file { get; set; } = "";
    [XmlAttribute] public string? fix { get; set; }
    [XmlAttribute] public bool leaveOut { get; set; }
}

public class ConfigP4G {
    public string modDir { get; set; } = "";
    public string exePath { get; set; } = "";
    public string reloadedPath { get; set; } = "";
    public bool emptySND { get; set; }
    public bool useCpk { get; set; }
    public string cpkLang { get; set; } = "";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";
}

public class ConfigP4GVita {
    public string modDir { get; set; } = "";
    public string cpkName { get; set; } = "m0.cpk";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";
}


public class ConfigP1PSP {
    public string modDir { get; set; } = "";
    public string texturesPath { get; set; } = "";
    public string cheatsPath { get; set; } = "";
    public string isoPath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public bool createIso { get; set; } = false;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP3F {
    public string modDir { get; set; } = "";
    public string isoPath { get; set; } = "";
    public string isoBuildPath { get; set; } = "";
    public bool consoleBuild { get; set; }
    public string consolePath { get; set; } = "";
    public bool ps3Build { get; set; }
    public string ps3Path { get; set; } = "";
    public bool ps3Disk { get; set; }
    public string elfPath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public string pcsx2Path { get; set; } = "";
    public string cheatsPath { get; set; } = "";
    public string cheatsWSPath { get; set; } = "";
    public string patchesPath { get; set; } = "";
    public string texturesPath { get; set; } = "";
    public bool irxLoaderDeclined { get; set; }
    public bool pnachPluginDeclined { get; set; }
    public string irxLoaderUrl { get; set; } = "";
    public string irxLoaderSkipped { get; set; } = "";
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool deleteOldVersions { get; set; }
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP3P {
    public string modDir { get; set; } = "";
    public string texturesPath { get; set; } = "";
    public string cheatsPath { get; set; } = "";
    public string isoPath { get; set; } = "";
    public string cpkName { get; set; } = "mod.cpk";
    public string launcherPath { get; set; } = "";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP5 {
    public string modDir { get; set; } = "";
    public string gamePath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool deleteOldVersions { get; set; }
    public bool updatesEnabled { get; set; } = true;
    public string CpkName { get; set; } = "mod";
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP5R {
    public string modDir { get; set; } = "";
    public string cpkName { get; set; } = "mod.cpk";
    public string language { get; set; } = "English";
    public string version { get; set; } = "1.02";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP5RSwitch {
    public string modDir { get; set; } = "";
    public string gamePath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public string language { get; set; } = "English";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigPQ2 {
    public string modDir { get; set; } = "";
    public string ROMPath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigPQ {
    public string modDir { get; set; } = "";
    public string ROMPath { get; set; } = "";
    public string launcherPath { get; set; } = "";
    public bool deleteOldVersions { get; set; }
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastUnpacked { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class ConfigP5S {
    public string modDir { get; set; } = "";
    public bool buildWarning { get; set; } = true;
    public bool buildFinished { get; set; } = true;
    public bool updateConfirm { get; set; } = true;
    public bool updateChangelog { get; set; } = true;
    public bool updateAll { get; set; } = true;
    public bool deleteOldVersions { get; set; }
    public bool updatesEnabled { get; set; } = true;
    public string loadout { get; set; } = "";
    public string lastLoadout { get; set; } = "";

}

public class Packages {
    public ObservableCollection<Package> packages { get; set; } = new();
    public bool showHiddenPackages { get; set; } = true;
}

public class Package {
    public string name { get; set; } = "";
    public string path { get; set; } = "";
    public bool enabled { get; set; }
    public string id { get; set; } = "";
    public bool hidden { get; set; } = false;
    public string link { get; set; } = "";
}

public class Metadata {
    public string name { get; set; } = "";
    public string id { get; set; } = "";
    public string author { get; set; } = "";
    public string version { get; set; } = "";
    public string link { get; set; } = "";
    public string description { get; set; } = "";
    public string? skippedVersion { get; set; } = "";
    public string? replaces { get; set; }
    public string? irxSource { get; set; }
    public string? platform { get; set; }
    [XmlArrayItem("package")] public List<Dependency>? depends { get; set; }
    [XmlArrayItem("package")] public List<Dependency>? optdepends { get; set; }
    [XmlArrayItem("package")] public List<Dependency>? conflicts { get; set; }
    [XmlArrayItem("cheat")] public List<string>? incompatibleCheats { get; set; }

    public bool ShouldSerializedepends() => depends?.Count > 0;
    public bool ShouldSerializeoptdepends() => optdepends?.Count > 0;
    public bool ShouldSerializeconflicts() => conflicts?.Count > 0;
    public bool ShouldSerializeincompatibleCheats() => incompatibleCheats?.Count > 0;
}

public class Dependency {
    [XmlAttribute] public string? id { get; set; }
    [XmlAttribute] public string? name { get; set; }
    [XmlAttribute] public string? link { get; set; }
    [XmlAttribute] public string? version { get; set; }
    [XmlAttribute] public string? file { get; set; }
    [XmlAttribute] public string? fix { get; set; }
    [XmlAttribute] public string? platform { get; set; }
    [XmlText] public string? reason { get; set; }
}

[Serializable, XmlRoot("Mod")]
public class ModXmlMetadata {
    public string Id { get; set; } = "";
    public string Game { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Version { get; set; } = "";
    public string Date { get; set; } = "";
    public string Author { get; set; } = "";
    public string Url { get; set; } = "";
    public string UpdateUrl { get; set; } = "";
}

public class DisplayedMetadata : ObservableObject {
    private bool _enabled;
    private bool _hidden;
    private bool _needsLoader;
    private string _problems = "";
    private string _platformProblem = "";
    private List<DisplayedMetadata> _neededBy = new();
    public string name { get; set; } = "";
    public string id { get; set; } = "";
    public string author { get; set; } = "";
    public bool enabled { get => _enabled; set => SetProperty(ref _enabled, value); }
    public string version { get; set; } = "";
    public string description { get; set; } = "";
    public string link { get; set; } = "";
    public string path { get; set; } = "";
    public string? skippedVersion { get; set; } = "";
    public string? replaces { get; set; }
    public string? irxSource { get; set; }
    public string? platform { get; set; }
    public List<Dependency>? depends { get; set; }
    public List<Dependency>? optdepends { get; set; }
    public List<Dependency>? conflicts { get; set; }
    public List<string>? incompatibleCheats { get; set; }
    public string problems { get => _problems; set => SetProperty(ref _problems, value); }
    public string irxWarning { get; set; } = "";
    public IrxProblem irxProblem { get; set; }
    public PackageType? type { get; set; }
    public bool needsLoader { get => _needsLoader; set { if (SetProperty(ref _needsLoader, value)) NotifyUsable(); } }
    public string platformProblem { get => _platformProblem; set { if (SetProperty(ref _platformProblem, value)) NotifyUsable(); } }
    public string shownVersion => PackageInstaller.IsOldCopy(path) ? $"{version} (old)".Trim() : version;
    public bool isUnusable => needsLoader || platformProblem != "";
    public bool hidden { get => _hidden; set { if (SetProperty(ref _hidden, value)) OnPropertyChanged(nameof(tip)); } }
    public List<DisplayedMetadata> neededBy { get => _neededBy; set { if (!_neededBy.SequenceEqual(value)) { _neededBy = value; NotifyUsable(); } } }
    public bool isNeeded => neededBy.Count > 0;
    public bool canToggle => !isUnusable && !isNeeded;
    public string? tip => hidden ? "Hidden packages aren't built" : isNeeded ? $"Needed by {string.Join(", ", neededBy.Select(package => package.name))}" : null;

    private void NotifyUsable() {
        OnPropertyChanged(nameof(isUnusable));
        OnPropertyChanged(nameof(canToggle));
        OnPropertyChanged(nameof(tip));
    }
}
