using System.Collections.Generic;
using System.Linq;

namespace AemulusModManager;

public record PackageMenu(IReadOnlyList<DisplayedMetadata> Packages, string Game) {
    public bool IsEmpty => Packages.Count == 0;
    public bool IsSingle => Packages.Count == 1;
    public bool IsSeveral => Packages.Count > 1;
    public bool HasVisible => Packages.Any(package => !package.hidden);
    public bool HasHidden => Packages.Any(package => package.hidden);
    public string Name => IsSeveral ? $"{Packages.Count} Packages" : "Package";
    public bool CanConvertCpk => IsSingle && Game == "Persona 4 Golden";
    public bool CanConfigure { get; init; }
    public bool CanRebuildIrx { get; init; }
    public bool CanUseOriginalIrx { get; init; }
    public bool CanUseLeftOutFiles { get; init; }
}
