using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// The colours of the widgets: the text colours and the accent from MatDesktop's tokens, the others from the data palette (the colours charts use)
/// – each in its light and its dark form, so a value stays readable on a light and on a dark task bar. No colour of its own.
/// </summary>
internal static class WidgetPalette
{
    public static IReadOnlyList<WidgetColor> All { get; } = Enum.GetValues<WidgetColor>();

    public static Color ColorOf(WidgetColor color, bool dark) => color switch
    {
        WidgetColor.Default => Token("--mat-text", dark),
        WidgetColor.Muted => Token("--mat-text-muted", dark),
        WidgetColor.Accent => Token("--mat-accent-text", dark),
        WidgetColor.Teal => Token("--mat-info-text", dark),
        WidgetColor.Green => DataColors.Of(2, dark),
        WidgetColor.Blue => DataColors.Of(0, dark),
        WidgetColor.Amber => DataColors.Of(3, dark),
        WidgetColor.Red => DataColors.Of(7, dark),
        WidgetColor.Violet => DataColors.Of(6, dark),
        _ => DataColors.Of(4, dark),
    };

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
