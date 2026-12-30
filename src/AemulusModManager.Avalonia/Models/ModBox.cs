using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AemulusModManager;

public record ModEntry(string Name, string Detail, string Label, Func<Task> Run);

public record ModBox(string Title, bool IsProblem, List<ModEntry> Entries, Func<Task>? RunAll = null) {
    public bool CanRunAll => RunAll != null && Entries.Count(entry => entry.Label != "") > 1;
}
