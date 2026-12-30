using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace AemulusModManager.Avalonia.Converters;

public class CategoryColourConverter : IValueConverter {
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) {
        return ((string?)value)?.ToLowerInvariant() switch {
            "bugfix" or "overhaul" => new SolidColorBrush(Color.FromRgb(255, 78, 78)),
            "addition" or "feature" or "suggestion" => new SolidColorBrush(Color.FromRgb(108, 177, 225)),
            "tweak" or "improvement" or "optimization" => new SolidColorBrush(Color.FromRgb(255, 94, 157)),
            "adjustment" or "amendment" => new SolidColorBrush(Color.FromRgb(110, 225, 108)),
            "removal" or "refactor" => new SolidColorBrush(Color.FromRgb(153, 153, 153)),
            _ => new SolidColorBrush(Color.FromRgb(226, 226, 226)),
        };
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) {
        return null;
    }
}
