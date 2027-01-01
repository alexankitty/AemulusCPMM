using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using AemulusModManager.Avalonia.Utilities;

namespace AemulusModManager.Utilities;

public record SettingChoice(string Value, string Name);

public record DescribedSetting(string Key, string? Name, string? Help, string? Group, decimal? Min, decimal? Max, decimal? Step, List<SettingChoice> Choices);

public record SettingRule(string Key, List<string> Options, string Packages, string Value);

public record DescribedFile(string Path, string? Name, bool IsPlugin, List<DescribedSetting> Settings, List<SettingRule> Rules);

public static class SettingsDescription {
    public const string FileName = "Settings.xml";

    public static List<DescribedFile> Read(string package) {
        var path = FileManagement.ResolveCase(package, FileName);
        if (!File.Exists(path)) return new List<DescribedFile>();
        try {
            return XElement.Load(path).Elements().Where(file => file.Name.LocalName is "File" or "Plugin").Select(ReadFile).ToList();
        }
        catch (Exception ex) when (ex is XmlException or FormatException) {
            ParallelLogger.Log($"[WARNING] Couldn't read {path} ({ex.Message})");
            return new List<DescribedFile>();
        }
    }

    private static DescribedFile ReadFile(XElement file) => new(Required(file, "path"), TextOf(file, "name"), file.Name.LocalName == "Plugin", file.Descendants("Setting").Select(ReadSetting).ToList(), file.Descendants("When").Select(rule => ReadRule(rule, file.Name.LocalName == "Plugin")).ToList());

    private static DescribedSetting ReadSetting(XElement setting) {
        var choices = setting.Elements("Choice").Select(choice => new SettingChoice(Required(choice, "value"), TextOf(choice, "name") ?? Required(choice, "value"))).ToList();
        var key = TextOf(setting, "key") ?? TextOf(setting, "option") ?? (choices.Count > 0 ? "" : Required(setting, "key"));
        return new DescribedSetting(key, TextOf(setting, "name"), TextOf(setting, "help"), setting.Parent!.Name.LocalName == "Group" ? TextOf(setting.Parent, "name") : null, NumberOf(setting, "min"), NumberOf(setting, "max"), NumberOf(setting, "step"), choices);
    }

    private static SettingRule ReadRule(XElement rule, bool isPlugin) {
        var setting = rule.Parent!.Name.LocalName == "Setting" ? rule.Parent : rule;
        var choices = setting.Elements("Choice").SelectMany(choice => PluginOptions.PartsOf(Required(choice, "value"))).Distinct().ToList();
        var key = TextOf(setting, "key") ?? TextOf(setting, "option") ?? (isPlugin && choices.Count > 0 ? "" : Required(setting, "key"));
        var value = Required(rule, "value");
        if (!isPlugin) return new SettingRule(key, new List<string>(), Required(rule, "package"), value);
        var options = choices.Count > 0 ? choices : PluginOptions.PartsOf(key);
        return new SettingRule(string.Join(' ', options), options, Required(rule, "package"), choices.Count > 0 ? value : value is "off" or "false" ? "" : key);
    }

    private static string? TextOf(XElement element, string name) => element.Attribute(name)?.Value;

    private static string Required(XElement element, string name) => TextOf(element, name) ?? throw new FormatException($"{element.Name.LocalName} has no {name}");

    private static decimal? NumberOf(XElement element, string name) => TextOf(element, name) is { } text ? decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) : null;
}
