using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace KanbanCards.Converters;

/// <summary>
/// Turns a note colour into a related brush. Parameter: "Paper" (a light tint for board cards),
/// "Line" (its border), or nothing for the colour itself. Brushes are frozen and shared.
/// </summary>
public sealed class NoteTintConverter : IValueConverter
{
    private static readonly Dictionary<(Color, string), Brush> Brushes = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = (ParseColor(value as string), parameter as string ?? string.Empty);
        if (Brushes.TryGetValue(key, out var brush)) return brush;

        brush = new SolidColorBrush(key.Item2 switch
        {
            "Paper" => Blend(key.Item1, Colors.White, 0.66),
            "Line" => Blend(Blend(key.Item1, Colors.White, 0.25), Colors.Black, 0.06),
            _ => key.Item1
        });
        brush.Freeze();
        return Brushes[key] = brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;

    internal static Color ParseColor(string? value)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(value) && ColorConverter.ConvertFromString(value) is Color color) return color;
        }
        catch (FormatException) { }
        return Color.FromRgb(144, 202, 249); // The default note colour.
    }

    /// <summary>Mixes <paramref name="amount"/> (0 to 1) of <paramref name="other"/> into a colour.</summary>
    internal static Color Blend(Color color, Color other, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R * (1 - amount) + other.R * amount),
        (byte)Math.Round(color.G * (1 - amount) + other.G * amount),
        (byte)Math.Round(color.B * (1 - amount) + other.B * amount));
}
