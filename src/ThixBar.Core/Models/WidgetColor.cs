using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThixBar.Core.Models;

/// <summary>
/// A colour of a widget part: a colour of the theme (readable on a light and a dark task bar, it follows the theme) – or one the person picked
/// ("#FF8800", also with opacity "#80FF8800"). <see cref="Default"/> is automatic: the text colour of the bar, a series colour in charts, the
/// background the bar gives. In JSON a name ("Accent") or the hex value; the numbers of ThixBar 0.1 are read too.
/// </summary>
[JsonConverter(typeof(WidgetColorJsonConverter))]
public readonly record struct WidgetColor
{
    private readonly string? _key;

    private WidgetColor(string key)
    {
        _key = key == "Default" ? null : key;
    }

    public static WidgetColor Default => default;

    public static WidgetColor Accent { get; } = new("Accent");

    public static WidgetColor Green { get; } = new("Green");

    public static WidgetColor Blue { get; } = new("Blue");

    public static WidgetColor Amber { get; } = new("Amber");

    public static WidgetColor Red { get; } = new("Red");

    public static WidgetColor Violet { get; } = new("Violet");

    public static WidgetColor Teal { get; } = new("Teal");

    public static WidgetColor Pink { get; } = new("Pink");

    public static WidgetColor Muted { get; } = new("Muted");

    /// <summary>No colour at all (a background or ground that is not there).</summary>
    public static WidgetColor None { get; } = new("None");

    /// <summary>The colours of the theme, in the order the choices show them (the numbers of ThixBar 0.1 are their index).</summary>
    public static IReadOnlyList<WidgetColor> Theme { get; } = [Default, Accent, Green, Blue, Amber, Red, Violet, Teal, Pink, Muted];

    /// <summary>"Default", "Accent" … or "#RRGGBB" / "#AARRGGBB".</summary>
    public string Key => _key ?? "Default";

    public bool IsDefault => _key is null;

    public bool IsNone => _key == "None";

    public bool IsCustom => _key is not null && _key.StartsWith('#');

    /// <summary>A colour the person picked: red, green, blue and opacity (0–255).</summary>
    public static WidgetColor FromRgb(byte red, byte green, byte blue, byte alpha = 255) =>
        new(alpha == 255 ? $"#{red:X2}{green:X2}{blue:X2}" : $"#{alpha:X2}{red:X2}{green:X2}{blue:X2}");

    /// <summary>The parts of a picked colour (false for a colour of the theme).</summary>
    public bool TryGetRgb(out byte red, out byte green, out byte blue, out byte alpha)
    {
        red = green = blue = 0;
        alpha = 255;
        if (!IsCustom)
        {
            return false;
        }

        var hex = Key[1..];
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        if (hex.Length == 8)
        {
            alpha = (byte)(value >> 24);
        }

        red = (byte)(value >> 16);
        green = (byte)(value >> 8);
        blue = (byte)value;
        return true;
    }

    /// <summary>
    /// A colour from words: a name of the theme (English or German: "green", "grün", "rot", "akzent", "grau" …) or a hex value ("#F80",
    /// "#FF8800", "#80FF8800"). Scripts give their colour this way.
    /// </summary>
    public static bool TryParse(string? text, out WidgetColor color)
    {
        color = Default;
        var value = (text ?? "").Trim();
        if (value.Length == 0)
        {
            return false;
        }

        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (hex.Length == 3 && hex.All(Uri.IsHexDigit))
            {
                hex = string.Concat(hex.Select(digit => $"{digit}{digit}"));
            }

            if (hex.Length is not (6 or 8) || !hex.All(Uri.IsHexDigit))
            {
                return false;
            }

            color = new WidgetColor("#" + hex.ToUpperInvariant());
            if (hex.Length == 8 && hex.StartsWith("FF", StringComparison.OrdinalIgnoreCase))
            {
                color = new WidgetColor("#" + hex[2..].ToUpperInvariant());
            }

            return true;
        }

        WidgetColor? named = value.ToLowerInvariant() switch
        {
            "default" or "auto" or "automatisch" or "text" => Default,
            "accent" or "akzent" => Accent,
            "green" or "grün" or "gruen" => Green,
            "blue" or "blau" => Blue,
            "amber" or "yellow" or "orange" or "gelb" => Amber,
            "red" or "rot" => Red,
            "violet" or "purple" or "lila" or "violett" => Violet,
            "teal" or "türkis" or "tuerkis" or "cyan" => Teal,
            "pink" or "rosa" => Pink,
            "muted" or "grey" or "gray" or "grau" => Muted,
            "none" or "keine" or "transparent" => None,
            _ => null,
        };
        if (named is not { } found)
        {
            return false;
        }

        color = found;
        return true;
    }

    public override string ToString() => Key;
}

/// <summary>Writes a <see cref="WidgetColor"/> as its key; reads keys, hex values and the numbers of ThixBar 0.1.</summary>
public sealed class WidgetColorJsonConverter : JsonConverter<WidgetColor>
{
    public override WidgetColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var index))
        {
            return index >= 0 && index < WidgetColor.Theme.Count ? WidgetColor.Theme[index] : WidgetColor.Default;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return WidgetColor.TryParse(reader.GetString(), out var color) ? color : WidgetColor.Default;
        }

        reader.Skip();
        return WidgetColor.Default;
    }

    public override void Write(Utf8JsonWriter writer, WidgetColor value, JsonSerializerOptions options) => writer.WriteStringValue(value.Key);
}
