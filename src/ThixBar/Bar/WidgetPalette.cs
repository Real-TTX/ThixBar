using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The colours of the widgets: the colours of the theme – the text colours and the accent from MatDesktop's tokens, the others from the data
/// palette (the colours charts use), each in its light and its dark form, so a value stays readable on a light and on a dark task bar – and
/// the colours the person picked (the same in light and dark). No colour of ThixBar's own.
/// </summary>
internal static class WidgetPalette
{
    /// <summary>The colours of the theme the choices offer.</summary>
    public static IReadOnlyList<WidgetColor> All => WidgetColor.Theme;

    public static Color ColorOf(WidgetColor color, bool dark)
    {
        if (color.TryGetRgb(out var red, out var green, out var blue, out var alpha))
        {
            return new Color(alpha, red, green, blue);
        }

        return color.Key switch
        {
            "Muted" => Token("--mat-text-muted", dark),
            "Accent" => Token("--mat-accent-text", dark),
            "Teal" => Token("--mat-info-text", dark),
            "Green" => DataColors.Of(2, dark),
            "Blue" => DataColors.Of(0, dark),
            "Amber" => DataColors.Of(3, dark),
            "Red" => DataColors.Of(7, dark),
            "Violet" => DataColors.Of(6, dark),
            "Pink" => DataColors.Of(4, dark),
            "None" => default,
            _ => Token("--mat-text", dark),
        };
    }

    /// <summary>A colour, or – when it is automatic – another one (a value without colour in a chart takes its series colour).</summary>
    public static Color ColorOf(WidgetColor color, WidgetColor fallback, bool dark) => ColorOf(color.IsDefault ? fallback : color, dark);

    public static IBrush Brush(WidgetColor color, bool dark) => new ImmutableSolidColorBrush(ColorOf(color, dark));

    /// <summary>The colour of a status dot: green, amber, red, grey.</summary>
    public static IBrush StatusBrush(WidgetStatus status, bool dark) => Brush(status switch
    {
        WidgetStatus.Ok => WidgetColor.Green,
        WidgetStatus.Warning => WidgetColor.Amber,
        WidgetStatus.Critical or WidgetStatus.Error => WidgetColor.Red,
        _ => WidgetColor.Muted,
    }, dark);

    /// <summary>The soft background of a chip: the text colour of the bar, nearly transparent (stronger while the pointer is on it).</summary>
    public static IBrush ChipBackground(bool dark, bool hover) => Faint(Token("--mat-text", dark), hover ? (byte)40 : (byte)22);

    /// <summary>The thin line around a chip.</summary>
    public static IBrush ChipBorder(bool dark) => Faint(Token("--mat-text", dark), 30);

    /// <summary>A colour with a new opacity (0–255).</summary>
    public static IBrush Faint(Color color, byte alpha) => new ImmutableSolidColorBrush(new Color(alpha, color.R, color.G, color.B));

    /// <summary>Whether a control shows dark: its own theme, else the application's.</summary>
    public static bool IsDark(StyledElement element) => element.ActualThemeVariant == ThemeVariant.Dark;

    private static Color Token(string token, bool dark) => MatTheme.ToColor(MatTheme.ColorOf(token, dark));
}
