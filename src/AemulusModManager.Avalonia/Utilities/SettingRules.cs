using System;
using System.Collections.Generic;
using System.Linq;

namespace AemulusModManager.Utilities;

public record ActiveRule(SettingRule Rule, string Package);

public static class SettingRules {
    public static List<ActiveRule> Find(IEnumerable<DescribedFile> descriptions, string path, bool isPlugin, IReadOnlyCollection<DisplayedMetadata> packages) => RulesOf(descriptions, path, isPlugin)
        .Select(rule => (Rule: rule, Package: Dependencies.FindNamed(rule.Packages, packages))).Where(match => match.Package != null).DistinctBy(match => match.Rule.Key).Select(match => new ActiveRule(match.Rule, match.Package!.name)).ToList();

    public static IEnumerable<SettingRule> RulesOf(IEnumerable<DescribedFile> descriptions, string path, bool isPlugin) => descriptions.Where(file => file.IsPlugin == isPlugin && file.Path.Replace('\\', '/').Equals(path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)).SelectMany(file => file.Rules);

    public static TomlFile Apply(string name, TomlFile file, List<ActiveRule> rules) {
        foreach (var (rule, _) in rules) {
            var entry = file.Find(rule.Key);
            var value = entry?.Value.Kind == TomlKind.Text ? TomlValue.Of(rule.Value) : TomlValue.TryParse(rule.Value) ?? (entry == null ? TomlValue.Of(rule.Value) : null);
            try {
                if (value == null || entry != null && entry.Value.Kind != value.Kind) throw new FormatException("wrong kind of value");
                file = file.With(new Dictionary<string, TomlValue> { [rule.Key] = value });
            }
            catch (FormatException ex) {
                ParallelLogger.Log($"[WARNING] {name}: couldn't set {rule.Key} to {rule.Value} ({ex.Message})");
            }
        }
        return file;
    }

    public static void Log(string name, string setting, string package) => ParallelLogger.Log($"[INFO] {name}: {setting} ({package} is on)");
}
