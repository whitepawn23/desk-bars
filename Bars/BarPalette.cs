using System.Globalization;
using System.Windows.Media;

namespace DesktopBars;

/// <summary>Normalizes persisted bar colors and creates immutable WPF brushes.</summary>
internal static class BarPalette
{
    internal const string DefaultAccent = "#A7BCFA";
    /// <summary>Returns a canonical RGB color or null when the input is invalid.</summary>
    internal static string? Normalize(string? value)
    {
        var digits = value?.Trim().TrimStart('#');
        return digits is { Length: 6 } && uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _)
            ? "#" + digits.ToUpperInvariant()
            : null;
    }

    /// <summary>Creates a frozen brush from an RGB color and an opacity percentage.</summary>
    internal static Brush CreateBrush(string? hex, int opacity)
    {
        if (opacity <= 0) return Brushes.Transparent;
        var rgb = uint.Parse((Normalize(hex) ?? DefaultAccent).AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(opacity * 255d / 100),
            (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
}
