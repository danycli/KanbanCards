using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace KanbanCards.Converters;

/// <summary>
/// Turns a note colour into a related brush. Parameter: "Paper" (a light tint for board cards),
/// "Line" (its border), "Chip" (a control on that card), "Popup", "Field" and "Hover" (light to dark surfaces of the note window),
/// "Deep" (a dark shade that carries white text), "Glass" (the colour, slightly see-through), "Edge" (the lit rim of that glass), or nothing for the colour itself. Brushes are frozen and shared.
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
            "Chip" => Blend(key.Item1, Colors.White, 0.32),
            "Popup" => Blend(key.Item1, Colors.White, 0.4),
            "Field" => Blend(key.Item1, Deepen(key.Item1), 0.13),
            "Hover" => Blend(key.Item1, Colors.White, 0.12),
            "Deep" => Deepen(key.Item1),
            "Glass" => Color.FromArgb(0xF7, key.Item1.R, key.Item1.G, key.Item1.B),
            "Edge" => Blend(key.Item1, Colors.White, 0.55),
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

    /// <summary>The same hue, dark enough for white text on top (more than 7:1 for any input).</summary>
    internal static Color Deepen(Color color)
    {
        double max = Math.Max(color.R, Math.Max(color.G, color.B)), min = Math.Min(color.R, Math.Min(color.G, color.B));
        // Stretch the channels over a fixed dark range: the hue stays, brightness no longer depends on the input.
        byte Channel(byte value) => (byte)Math.Round(max - min < 1 ? 50 : 26 + (value - min) / (max - min) * 54);
        return Color.FromRgb(Channel(color.R), Channel(color.G), Channel(color.B));
    }

    /// <summary>Mixes <paramref name="amount"/> (0 to 1) of <paramref name="other"/> into a colour.</summary>
    internal static Color Blend(Color color, Color other, double amount) => Color.FromRgb(
        (byte)Math.Round(color.R * (1 - amount) + other.R * amount),
        (byte)Math.Round(color.G * (1 - amount) + other.G * amount),
        (byte)Math.Round(color.B * (1 - amount) + other.B * amount));
}
