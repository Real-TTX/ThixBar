using System.Globalization;
using System.Text.RegularExpressions;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>What a source answered for a value, before the look makes a reading of it.</summary>
public sealed record SourceValue
{
    /// <summary>An own name (a drive "C:\", an entry of a script's list); empty: the label of the value.</summary>
    public string Label { get; init; } = "";

    public double? Value { get; init; }

    public string Unit { get; init; } = "";

    /// <summary>A text value (a state, the output of a script, a time).</summary>
    public string Text { get; init; } = "";

    /// <summary>A status the source decided itself (a script, an unavailable entity); null: by the thresholds.</summary>
    public WidgetStatus? Status { get; init; }

    /// <summary>The icon that fits the source (used when the widget has none).</summary>
    public string Icon { get; init; } = "";

    /// <summary>An icon that wins over the widget's (a script asked for it, a battery that charges).</summary>
    public string StateIcon { get; init; } = "";

    /// <summary>A colour the source asked for (a script); null: the value's.</summary>
    public WidgetColor? Color { get; init; }

    /// <summary>The icon of this answer when the value has none of its own (the arrows of download and upload of one value).</summary>
    public string DefaultIcon { get; init; } = "";

    /// <summary>The colour of this answer when the value has none of its own (download green, upload blue of one value).</summary>
    public WidgetColor? DefaultColor { get; init; }

    public string Tooltip { get; init; } = "";

    public IReadOnlyList<ReadingDetail> Details { get; init; } = [];

    /// <summary>The entities of Home Assistant behind the value (to switch them in the window).</summary>
    public IReadOnlyList<EntityState> Entities { get; init; } = [];

    /// <summary>The energy dashboard of Home Assistant this value comes from (its whole flow), or null.</summary>
    public EnergyFlow? Energy { get; init; }

    /// <summary>The scale the source knows (percent: 0–100); null: none.</summary>
    public double? Min { get; init; }

    public double? Max { get; init; }

    /// <summary>The format when the value has none ({value} {unit}, {text}).</summary>
    public string DefaultFormat { get; init; } = "{value} {unit}";

    /// <summary>The decimals when the value says -1.</summary>
    public int DefaultDecimals { get; init; }
}

/// <summary>What the sources answered for one value of a widget: one answer, several (every drive), or why it failed.</summary>
public sealed record ValueResult(WidgetValue Value, IReadOnlyList<SourceValue> Answers, string Error = "");

/// <summary>
/// Turns what the sources answered into what the bar shows (<see cref="WidgetReading"/>): per value its format with the placeholders ({value},
/// {unit}, {text}, {label}), numbers in German, the scale of bars and rings, the width it keeps, its thresholds (amber / red, also the other
/// way round); for the widget the text in segments, the worst status, the details, the reason when nothing answered.
/// </summary>
public static partial class WidgetFormat
{
    /// <summary>The culture of numbers and dates a person reads: the one of the language in force (MatDesign docs/LANGUAGES.md 2.6; de-DE formats on a German system).</summary>
    public static CultureInfo Culture => CultureInfo.DefaultThreadCurrentCulture ?? CultureInfo.CurrentCulture;

    /// <summary>The placeholders of a format, for the form's hint.</summary>
    public static string Placeholders => T("{value} Wert · {unit} Einheit · {text} Text · {label} Name des Werts · | trennt die Formate mehrerer Antworten", "{value} value · {unit} unit · {text} text · {label} name of the value · | separates the formats of several answers");

    /// <summary>The colours of the values in charts when they have none of their own (the first is the accent).</summary>
    public static IReadOnlyList<WidgetColor> SeriesColors { get; } =
        [WidgetColor.Accent, WidgetColor.Blue, WidgetColor.Green, WidgetColor.Amber, WidgetColor.Violet, WidgetColor.Teal, WidgetColor.Pink, WidgetColor.Red];

    public static WidgetReading Compose(Widget widget, IReadOnlyList<ValueResult> results, DateTimeOffset time)
    {
        var values = new List<ValueReading>();
        var answers = new List<SourceValue>();
        for (var valueIndex = 0; valueIndex < results.Count; valueIndex++)
        {
            var result = results[valueIndex];
            if (result.Error.Length > 0 || result.Answers.Count == 0)
            {
                values.Add(new ValueReading
                {
                    Key = valueIndex.ToString(CultureInfo.InvariantCulture),
                    ValueIndex = valueIndex,
                    Label = result.Value.Label,
                    Text = "–",
                    Color = WidgetColor.Muted,
                    Status = WidgetStatus.Error,
                    Error = result.Error.Length > 0 ? result.Error : T("Keine Antwort.", "No answer."),
                    Icon = result.Value.Look.Icon,
                    ShowLabel = result.Value.Look.ShowLabel,
                    ShowInBar = result.Value.Look.ShowInBar,
                    MinWidth = result.Value.Look.MinWidth,
                });
                continue;
            }

            for (var answerIndex = 0; answerIndex < result.Answers.Count; answerIndex++)
            {
                var answer = result.Answers[answerIndex];
                var key = result.Answers.Count == 1 ? $"{valueIndex}" : answer.Label.Length > 0 ? $"{valueIndex}:{answer.Label}" : $"{valueIndex}#{answerIndex}";
                values.Add(ComposeValue(result.Value, answer, answerIndex) with { Key = key, ValueIndex = valueIndex });
                answers.Add(answer);
            }
        }

        var errors = values.Where(value => value.Status == WidgetStatus.Error).ToList();
        var status = values.Count == 0 || errors.Count == values.Count
            ? WidgetStatus.Error
            : values.Where(value => value.Status != WidgetStatus.Error).Select(value => value.Status).DefaultIfEmpty(WidgetStatus.Ok).Max();
        if (status != WidgetStatus.Error && errors.Count > 0 && status < WidgetStatus.Warning)
        {
            status = WidgetStatus.Warning;
        }

        var segments = Segments(widget, values);
        var error = status == WidgetStatus.Error ? string.Join(" · ", errors.Select(value => value.Error).Distinct()) : "";
        var tooltip = answers.FirstOrDefault(answer => answer.Tooltip.Length > 0)?.Tooltip
                      ?? $"{widget.Name}: {string.Join(" · ", values.Select(value => value.Label.Length > 0 && values.Count > 1 ? $"{value.Label} {value.Text}" : value.Text))}";
        if (error.Length > 0)
        {
            tooltip = $"{widget.Name}: {error}";
        }
        else if (errors.Count > 0)
        {
            tooltip += Environment.NewLine + string.Join(Environment.NewLine, errors.Select(value => $"{(value.Label.Length > 0 ? value.Label : T("Wert", "Value"))}: {value.Error}"));
        }

        return new WidgetReading
        {
            WidgetId = widget.Id,
            Time = time,
            Status = status == WidgetStatus.Unknown ? WidgetStatus.Ok : status,
            Values = values,
            Segments = segments,
            Icon = answers.Select(answer => answer.StateIcon).FirstOrDefault(icon => icon.Length > 0) ?? "",
            Tooltip = tooltip,
            Error = error,
            Details = DetailsOf(values, answers),
        };
    }

    /// <summary>The reading of a widget whose values all failed for one reason: a dash, the reason in the tooltip and the window.</summary>
    public static WidgetReading Failed(Widget widget, string error, DateTimeOffset time) =>
        Compose(widget, widget.Values.Select(value => new ValueResult(value, [], error)).ToList(), time) is var reading && reading.Values.Count > 0
            ? reading
            : new WidgetReading { WidgetId = widget.Id, Time = time, Status = WidgetStatus.Error, Segments = [new ReadingSegment("–", WidgetColor.Muted)], Error = error, Tooltip = $"{widget.Name}: {error}" };

    /// <summary>The reading of a paused widget (the preview shows it so).</summary>
    public static WidgetReading Paused(Widget widget, DateTimeOffset time) => new()
    {
        WidgetId = widget.Id,
        Time = time,
        Status = WidgetStatus.Paused,
        Segments = [new ReadingSegment(widget.Look.Label.Length > 0 ? widget.Look.Label : widget.Name, WidgetColor.Muted)],
        Tooltip = F("{0}: pausiert", "{0}: paused", widget.Name),
    };

    /// <summary>
    /// The colour a value shows in: red / amber when a threshold is crossed, grey when it failed, its own colour – or, automatic, the text
    /// colour of the widget (text) or the series colour of its place (curves, bars, rings).
    /// </summary>
    public static WidgetColor DisplayColor(ValueReading value, WidgetLook look, int index, bool chart) => value.Status switch
    {
        WidgetStatus.Critical => WidgetColor.Red,
        WidgetStatus.Warning => WidgetColor.Amber,
        WidgetStatus.Error or WidgetStatus.Paused => WidgetColor.Muted,
        _ when !value.Color.IsDefault => value.Color,
        _ => chart ? SeriesColors[index % SeriesColors.Count] : look.TextColor,
    };

    /// <summary>The colour of a value's curve (its own or the series colour – the status does not change a curve).</summary>
    public static WidgetColor SeriesColor(ValueReading? value, int index) =>
        value is { Color.IsDefault: false } ? value.Color : SeriesColors[index % SeriesColors.Count];

    /// <summary>Amber / red by the thresholds of a value (null value or no thresholds: unknown).</summary>
    public static WidgetStatus StatusOf(double? value, ValueLook look)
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

    /// <summary>
    /// One answer as a reading. A format with "|" gives each answer of a value its own part ("{value} °C|{value} %": a script's temperature and
    /// humidity); answers past the last part take the last one.
    /// </summary>
    private static ValueReading ComposeValue(WidgetValue value, SourceValue answer, int answerIndex)
    {
        var look = value.Look;
        var decimals = look.Decimals >= 0 ? look.Decimals : answer.DefaultDecimals;
        var unit = look.Unit.Length > 0 ? look.Unit : answer.Unit;
        var label = answer.Label.Length > 0 ? answer.Label : value.Label;
        var parts = look.Format.Split('|');
        var format = look.Format.Length > 0 ? parts[Math.Min(answerIndex, parts.Length - 1)].Trim() : answer.DefaultFormat;
        format = format.Length > 0 ? format : answer.DefaultFormat;
        var status = answer.Status ?? StatusOf(answer.Value, look);
        if (answer.Status is { } own && StatusOf(answer.Value, look) is var byThreshold && byThreshold > own && byThreshold != WidgetStatus.Unknown)
        {
            status = byThreshold;
        }

        var min = look.Min ?? answer.Min ?? 0;
        var max = look.Max ?? answer.Max;
        var widest = "";
        if (max is { } top && answer.Value is not null && format.Contains("{value}", StringComparison.Ordinal))
        {
            var high = Fill(format, top, answer.Text, unit, label, decimals, look.ShowUnit);
            var low = Fill(format, min, answer.Text, unit, label, decimals, look.ShowUnit);
            widest = low.Length > high.Length ? low : high;
        }

        return new ValueReading
        {
            Label = label,
            Number = answer.Value,
            Text = Fill(format, answer.Value, answer.Text, unit, label, decimals, look.ShowUnit),
            Unit = unit,
            Min = min,
            Max = max,
            Color = answer.Color ?? (look.Color.IsDefault && answer.DefaultColor is { } sourceColor ? sourceColor : look.Color),
            Status = status == WidgetStatus.Unknown ? WidgetStatus.Ok : status,
            Icon = look.Icon.Length > 0 ? look.Icon : answer.DefaultIcon,
            WidestText = widest,
            MinWidth = look.MinWidth,
            ShowLabel = look.ShowLabel,
            ShowInBar = look.ShowInBar,
            Entities = answer.Entities,
            Energy = answer.Energy,
        };
    }

    /// <summary>The text in the bar: the widget's label, then each value shown in the bar (with its label when wanted) in its colour.</summary>
    private static List<ReadingSegment> Segments(Widget widget, IReadOnlyList<ValueReading> values)
    {
        var segments = new List<ReadingSegment>();
        if (widget.Look.Label.Length > 0)
        {
            segments.Add(new ReadingSegment(widget.Look.Label, widget.Look.LabelColor));
        }

        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            if (!value.ShowInBar)
            {
                continue;
            }

            // the arrow of download / upload also where only text shows (tray, tooltip, the menu bar of macOS)
            var arrow = value.Icon switch { "arrow-up" => "↑ ", "arrow-down" => "↓ ", _ => "" };
            var text = arrow + (value.ShowLabel && value.Label.Length > 0 ? $"{value.Label} {value.Text}" : value.Text);
            segments.Add(new ReadingSegment(text, DisplayColor(value, widget.Look, index, chart: false), value.Icon));
        }

        if (segments.Count == 0 || segments.Count == 1 && widget.Look.Label.Length > 0 && values.All(value => !value.ShowInBar))
        {
            segments.Add(new ReadingSegment("–", WidgetColor.Muted));
        }

        return segments;
    }

    /// <summary>
    /// The details of the window: those of every value, each once (download and upload of one source share theirs); a detail that differs
    /// between the values (the free space of each drive) is named by its value ("D: · Frei"). At most 24.
    /// </summary>
    private static List<ReadingDetail> DetailsOf(IReadOnlyList<ValueReading> values, IReadOnlyList<SourceValue> answers)
    {
        var shown = values.Where(value => value.Status != WidgetStatus.Error).ToList();
        var differs = answers.SelectMany(answer => answer.Details).GroupBy(detail => detail.Label).Where(group => group.Select(detail => detail.Value).Distinct().Count() > 1)
            .Select(group => group.Key).ToHashSet();
        var details = new List<ReadingDetail>();
        for (var index = 0; index < answers.Count; index++)
        {
            var label = answers[index].Label.Length > 0 ? answers[index].Label : shown.ElementAtOrDefault(index)?.Label ?? "";
            foreach (var detail in answers[index].Details)
            {
                var name = differs.Contains(detail.Label) && label.Length > 0 ? $"{label} · {detail.Label}" : detail.Label;
                if (!details.Any(other => other.Label == name && other.Value == detail.Value))
                {
                    details.Add(new ReadingDetail(name, detail.Value));
                }
            }
        }

        return details.Take(24).ToList();
    }

    /// <summary>A number in German ("124,6"; whole numbers with a thousands dot).</summary>
    public static string Number(double value, int decimals) => value.ToString("N" + Math.Clamp(decimals, 0, 4), Culture);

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
        ? F("{0} T {1} h", "{0} d {1} h", (int)duration.TotalDays, duration.Hours)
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

        return $"{bytes.ToString(unit == 0 ? "N0" : "N1", Culture)} {units[unit]}";
    }

    private static string Fill(string format, double? number, string text, string unit, string label, int decimals, bool showUnit)
    {
        var value = number is { } known ? Number(known, decimals) : text.Length > 0 ? text : "–";
        var filled = format
            .Replace("{value}", value, StringComparison.Ordinal)
            .Replace("{unit}", showUnit ? unit : "", StringComparison.Ordinal)
            .Replace("{text}", text, StringComparison.Ordinal)
            .Replace("{label}", label, StringComparison.Ordinal);
        filled = Spaces().Replace(filled, " ").Trim();
        return filled.Length > 0 ? filled : "–";
    }

    [GeneratedRegex(@"-?\d[\d.,]*")]
    private static partial Regex NumberInText();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex Spaces();
}
