using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using AemulusModManager.Utilities;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace AemulusModManager.Avalonia.Controls;

public class LinkTextBlock : TextBlock {
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<LinkTextBlock, string?>(nameof(Source));

    private static readonly IBrush LinkBrush = Brush.Parse("#0bb4c8");
    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    private List<Match> _links = [];

    public string? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change) {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        var text = Source ?? "";
        _links = Regex.Matches(text, @"https?://[^\s<>""]*[^\s<>"".,;:!?')\]]", RegexOptions.IgnoreCase).ToList();
        Inlines?.Clear();
        Text = _links.Count == 0 ? text : null;
        if (_links.Count == 0) return;
        var start = 0;
        foreach (var link in _links) {
            Inlines!.Add(new Run(text[start..link.Index]));
            Inlines.Add(new Run(link.Value) { Foreground = LinkBrush, TextDecorations = global::Avalonia.Media.TextDecorations.Underline });
            start = link.Index + link.Length;
        }
        Inlines!.Add(new Run(text[start..]));
    }

    protected override void OnPointerMoved(PointerEventArgs e) {
        base.OnPointerMoved(e);
        Cursor = FindLink(e) == null ? null : Hand;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e) {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && FindLink(e) is { } link) WebPage.Open(link);
    }

    private string? FindLink(PointerEventArgs e) {
        var hit = TextLayout.HitTestPoint(e.GetPosition(this) - new Point(Padding.Left, Padding.Top));
        return hit.IsInside ? _links.FirstOrDefault(link => hit.TextPosition >= link.Index && hit.TextPosition < link.Index + link.Length)?.Value : null;
    }
}
