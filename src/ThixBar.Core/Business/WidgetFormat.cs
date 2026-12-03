using System.Globalization;
using System.Text.RegularExpressions;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>What a source answered, before the widget's look makes a reading of it.</summary>
public sealed record SourceValue
{
    public double? Value { get; init; }

    public double? Value2 { get; init; }

    public string Unit { get; init; } = "";

    /// <summary>A text value (a state, the output of a script, a time).</summary>
    public string Text { get; init; } = "";

    /// <summary>A status the source decided itself (a script, an unavailable entity); null: by the thresholds.</summary>
    public WidgetStatus? Status { get; init; }

    public string Icon { get; init; } = "";

    /// <summary>A colour the source asked for (a script); null: the widget's.</summary>
    public WidgetColor? Color { get; init; }

    public string Tooltip { get; init; } = "";

    public IReadOnlyList<ReadingDetail> Details { get; init; } = [];

    /// <summary>The format when the widget has none: groups separated by "|" (the second group in the second colour).</summary>
    public string DefaultFormat { get; init; } = "{value} {unit}";

    /// <summary>The decimals when the widget says -1.</summary>
    public int DefaultDecimals { get; init; }
}

/// <summary>
/// Turns what a source answered into what the bar shows (<see cref="WidgetReading"/>): the format with its placeholders ({value}, {value2}, {unit},
/// {text}, {label}), the groups ("↓ {value} {unit}|↑ {value2} {unit}": the second group in the second colour), numbers in German, the
/// thresholds (amber / red, also the other way round) and errors (a dash, the reason in the tooltip).
/// </summary>
public static partial class WidgetFormat
{
    public static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>The placeholders of a format, for the form's hint.</summary>
    public const string Placeholders = "{value} Wert · {value2} zweiter Wert · {unit} Einheit · {text} Text · {label} Beschriftung · | trennt die Farben";

    public static WidgetReading Compose(Widget widget, SourceValue source, DateTimeOffset time)
    {
        var look = widget.Look;
        var decimals = look.Decimals >= 0 ? look.Decimals : source.DefaultDecimals;
        var status = source.Status ?? StatusOf(source.Value, look);
        if (source.Status is { } own && StatusOf(source.Value, look) is var byThreshold && byThreshold > own && byThreshold != WidgetStatus.Unknown)
        {
            status = byThreshold;
        }

        var format = look.Format.Length > 0 ? look.Format : source.DefaultFormat;
        var groups = format.Split('|');
        var segments = new List<ReadingSegment>();
        if (look.Label.Length > 0 && !format.Contains("{label}", StringComparison.Ordinal))
        {
            segments.Add(new ReadingSegment(look.Label, WidgetColor.Default));
        }

        for (var index = 0; index < groups.Length; index++)
        {
            var text = Fill(groups[index], source, look, decimals);
            if (text.Length == 0)
            {
                continue;
            }

            var color = index == 0 ? FirstColor(look, source, status) : look.SecondColor;
            segments.Add(new ReadingSegment(text, color));
        }

        if (segments.Count == 0)
        {
            segments.Add(new ReadingSegment("–", WidgetColor.Muted));
        }

        return new WidgetReading
        {
            WidgetId = widget.Id,
            Time = time,
            Status = status == WidgetStatus.Unknown ? WidgetStatus.Ok : status,
            Segments = segments,
            Value = source.Value,
            Value2 = source.Value2,
            Unit = source.Unit,
            Icon = source.Icon,
            Tooltip = source.Tooltip.Length > 0 ? source.Tooltip : $"{widget.Name}: {string.Join(" ", segments.Select(segment => segment.Text))}",
            Details = source.Details,
        };
    }

    /// <summary>The reading of a widget whose source failed: a dash, the reason in the tooltip and the window.</summary>
    public static WidgetReading Failed(Widget widget, string error, DateTimeOffset time)
    {
        var segments = new List<ReadingSegment>();
        if (widget.Look.Label.Length > 0)
        {
            segments.Add(new ReadingSegment(widget.Look.Label, WidgetColor.Default));
        }

        segments.Add(new ReadingSegment("–", WidgetColor.Muted));
        return new WidgetReading
        {
            WidgetId = widget.Id,
            Time = time,
            Status = WidgetStatus.Error,
            Segments = segments,
            Error = error,
            Tooltip = $"{widget.Name}: {error}",
        };
    }

    /// <summary>The reading of a paused widget (the preview shows it so).</summary>
    public static WidgetReading Paused(Widget widget, DateTimeOffset time) => new()
    {
        WidgetId = widget.Id,
        Time = time,
        Status = WidgetStatus.Paused,
        Segments = [new ReadingSegment(widget.Look.Label.Length > 0 ? widget.Look.Label : widget.Name, WidgetColor.Muted)],
        Tooltip = $"{widget.Name}: pausiert",
    };

    /// <summary>Amber / red by the thresholds of the look (null value or no thresholds: unknown).</summary>
    public static WidgetStatus StatusOf(double? value, WidgetLook look)
    {
        if (value is not { } number)
        {
            return WidgetStatus.Unknown;
        }

        bool Crossed(double? threshold) => threshold is { } limit && (look.LowIsBad ? number <= limit : number >= limit);
        if (Crossed(look.CriticalAbove))
        {
            return WidgetStatus.Critical;
        }

        if (Crossed(look.WarningAbove))
        {
            return WidgetStatus.Warning;
        }

        return look.CriticalAbove is null && look.WarningAbove is null ? WidgetStatus.Unknown : WidgetStatus.Ok;
    }

    /// <summary>A number in German ("124,6"; whole numbers with a thousands dot).</summary>
    public static string Number(double value, int decimals) => value.ToString("N" + Math.Clamp(decimals, 0, 4), German);

    /// <summary>The first number in a text: "21.5", "21,5 °C", "-3", "1.234,5" (German) or "1,234.5" (English); null: none.</summary>
    public static double? ParseNumber(string text)
    {
        var match = NumberInText().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var raw = match.Value;
        var lastDot = raw.LastIndexOf('.');
        var lastComma = raw.LastIndexOf(',');
        string normalized;
        if (lastDot >= 0 && lastComma >= 0)
        {
            normalized = lastComma > lastDot ? raw.Replace(".", "").Replace(',', '.') : raw.Replace(",", "");
        }
        else if (lastComma >= 0)
        {
            // one comma with three digits after it and more before reads as thousands only when there is more than one group
            normalized = raw.Count(character => character == ',') > 1 ? raw.Replace(",", "") : raw.Replace(',', '.');
        }
        else
        {
            normalized = raw.Count(character => character == '.') > 1 ? raw.Replace(".", "") : raw;
        }

        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    /// <summary>A duration in short German ("12 T 4 h", "3 h 12 min", "45 min").</summary>
    public static string Duration(TimeSpan duration) => duration.TotalDays >= 1
        ? $"{(int)duration.TotalDays} T {duration.Hours} h"
        : duration.TotalHours >= 1 ? $"{(int)duration.TotalHours} h {duration.Minutes} min" : $"{Math.Max(0, (int)duration.TotalMinutes)} min";

    /// <summary>Bytes in German units ("12,4 GB").</summary>
    public static string Bytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var unit = 0;
        while (bytes >= 1000 && unit < units.Length - 1)
        {
            bytes /= 1024;
            unit++;
        }

        return $"{bytes.ToString(unit == 0 ? "N0" : "N1", German)} {units[unit]}";
    }

    private static string Fill(string group, SourceValue source, WidgetLook look, int decimals)
    {
        var value = source.Value is { } number ? Number(number, decimals) : source.Text.Length > 0 ? source.Text : "–";
        var value2 = source.Value2 is { } second ? Number(second, decimals) : "";
        var unit = look.ShowUnit ? source.Unit : "";
        var text = group
            .Replace("{value2}", value2, StringComparison.Ordinal)
            .Replace("{value}", value, StringComparison.Ordinal)
            .Replace("{unit}", unit, StringComparison.Ordinal)
            .Replace("{text}", source.Text, StringComparison.Ordinal)
            .Replace("{label}", look.Label, StringComparison.Ordinal);
        return Spaces().Replace(text, " ").Trim();
    }

    private static WidgetColor FirstColor(WidgetLook look, SourceValue source, WidgetStatus status) => status switch
    {
        WidgetStatus.Critical or WidgetStatus.Error => WidgetColor.Red,
        WidgetStatus.Warning => WidgetColor.Amber,
        _ => source.Color ?? look.ValueColor,
    };

    [GeneratedRegex(@"-?\d[\d.,]*")]
    private static partial Regex NumberInText();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
