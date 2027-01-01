using System;
using System.Collections.Generic;
using System.Linq;

namespace AemulusModManager.Utilities;

public record OptionChange(List<string> Added, List<string> Removed) {
    public bool IsIn(List<string> options) => Added.All(options.Contains) && !Removed.Any(options.Contains);
}

public static class PluginOptions {
    public static List<string> PartsOf(string options) => options.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

    public static bool AreSame(string left, string right) => PartsOf(left).ToHashSet().SetEquals(PartsOf(right));

    public static string With(string options, SettingRule rule) {
        var (parts, wanted) = (PartsOf(options), PartsOf(rule.Value));
        return parts.Intersect(rule.Options).ToHashSet().SetEquals(wanted) ? options : string.Join(' ', parts.Where(part => !rule.Options.Contains(part)).Concat(wanted));
    }

    public static OptionChange ChangeOf(string before, string after) => new(PartsOf(after).Except(PartsOf(before)).ToList(), PartsOf(before).Except(PartsOf(after)).ToList());
}
