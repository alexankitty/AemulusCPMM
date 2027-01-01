using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using AemulusModManager.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AemulusModManager.Avalonia.ViewModels;

public record SettingHeading(string Text);

public record SettingGroup(string Text);

public record SettingNote(string Text);

public record ChoiceOption(TomlValue Value, string Name);

public abstract partial class SettingItem : ObservableObject {
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isPicked;
    private TomlValue? _sourceValue;

    public string Name { get; init; } = "";
    public string Help { get; init; } = "";
    public string Key { get; init; } = "";
    public bool HasHelp => Help != "";
    public string Source { get; private set; } = "";
    public bool HasSource => Source != "" && !IsPicked && Value?.Equals(_sourceValue) == true;
    public abstract TomlValue? Value { get; }

    public abstract void Show(TomlValue value);

    public void SetBy(string package, TomlValue value) {
        (Source, _sourceValue) = ($"Set by {package}", value);
        OnPropertyChanged(nameof(Source));
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e) {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(HasSource)) OnPropertyChanged(nameof(HasSource));
    }

    public static SettingItem Create(TomlEntry entry, DescribedSetting? description) {
        var name = description?.Name ?? NameOf(entry.Key, entry.Table);
        var help = description?.Help ?? (description?.Choices.Count > 0 ? "" : entry.Comment);
        SettingItem item;
        if (description?.Choices.Count > 0)
            item = new ChoiceItem(description.Choices.Select(choice => new ChoiceOption(entry.Value.Kind == TomlKind.Text ? TomlValue.Of(choice.Value) : TomlValue.TryParse(choice.Value) ?? TomlValue.Of(choice.Value), choice.Name))) { Name = name, Help = help, Key = entry.Key };
        else if (entry.Value.Kind == TomlKind.Switch)
            item = new SwitchItem { Name = name, Help = help, Key = entry.Key };
        else if (NumberItem.CanShow(entry.Value))
            item = new NumberItem(entry.Value.Kind, description) { Name = name, Help = help, Key = entry.Key };
        else
            item = new TextItem(entry.Value.Kind) { Name = name, Help = help, Key = entry.Key };
        item.Show(entry.Value);
        return item;
    }

    public static string NameOf(string key, string table) {
        var words = string.Join(' ', TomlFile.PartsOf(key).Skip(table == "" ? 0 : TomlFile.PartsOf(table).Count)).Replace('_', ' ').Replace('-', ' ').Trim();
        return words == "" ? key : char.ToUpper(words[0]) + words[1..];
    }
}

public partial class SwitchItem : SettingItem {
    [ObservableProperty] private bool _isOn;

    public override TomlValue? Value => TomlValue.Of(IsOn);

    public override void Show(TomlValue value) => IsOn = value.Value is true;
}

public partial class NumberItem : SettingItem {
    private const decimal Limit = int.MaxValue;
    private readonly TomlKind _kind;
    private TomlValue? _shown;

    [ObservableProperty] private decimal? _number;
    [ObservableProperty] private decimal _min;
    [ObservableProperty] private decimal _max;

    public decimal Step { get; }
    public string Format => _kind == TomlKind.Whole ? "0" : "0.############";

    public NumberItem(TomlKind kind, DescribedSetting? description) {
        _kind = kind;
        Min = description?.Min ?? -Limit - 1;
        Max = description?.Max ?? Limit;
        Step = description?.Step ?? (kind == TomlKind.Whole ? 1 : 0.1m);
    }

    public static bool CanShow(TomlValue value) => value.Kind == TomlKind.Whole || value.Value is double number && Math.Abs(number) < 1e15;

    public override TomlValue? Value => Number == null ? null : _shown != null && Number == NumberOf(_shown) ? _shown : TomlValue.Of(Number.Value, _kind);

    public override void Show(TomlValue value) {
        if (!CanShow(value)) return;
        var number = NumberOf(value);
        Min = Math.Min(Min, number);
        Max = Math.Max(Max, number);
        _shown = value;
        Number = number;
    }

    private static decimal NumberOf(TomlValue value) => Convert.ToDecimal(value.Value, CultureInfo.InvariantCulture);
}

public partial class ChoiceItem : SettingItem {
    [ObservableProperty] private List<ChoiceOption> _choices;
    [ObservableProperty] private ChoiceOption? _selected;

    public ChoiceItem(IEnumerable<ChoiceOption> choices) => _choices = choices.ToList();

    public override TomlValue? Value => Selected?.Value;

    public override void Show(TomlValue value) {
        if (Choices.All(choice => !choice.Value.Equals(value)))
            Choices = Choices.Append(new ChoiceOption(value, value.Value is string text ? text : value.Raw)).ToList();
        Selected = Choices.First(choice => choice.Value.Equals(value));
    }
}

public partial class TextItem : SettingItem {
    private readonly TomlKind _kind;

    [ObservableProperty] private string _text = "";

    public TextItem(TomlKind kind) => _kind = kind;

    public override TomlValue? Value => _kind == TomlKind.Text ? TomlValue.Of(Text ?? "") : TomlValue.TryParse(Text ?? "") is { } value && value.Kind == _kind ? value : null;

    public override void Show(TomlValue value) => Text = _kind == TomlKind.Text ? (string)value.Value : value.Raw;
}
