using System.Text.Json.Nodes;

namespace ThixBar.Core.Infrastructure;

/// <summary>
/// Turns a widget of ThixBar 0.1 (one source per widget: "source", "system" … and a look with "format", "valueColor", "secondColor",
/// thresholds, "showSparkline") into the widget of today: a list of values, each with its source and look. Download and upload (network, UniFi
/// WAN) and a second JSON path become a second value; the groups of the format ("↓ {value} {unit}|↑ {value2} {unit}") the formats of the
/// values; the small curve the visual Graph. Every widget read from the store or the cloud passes here; one of today stays as it is.
/// </summary>
internal static class WidgetUpgrade
{
    private static readonly string[] SourceKeys = ["system", "homeAssistant", "uniFi", "web", "script", "ping", "clock"];

    public static string Upgrade(string json)
    {
        JsonObject? widget;
        try
        {
            widget = JsonNode.Parse(json) as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return json;
        }

        if (widget is null || widget.ContainsKey("values") || !widget.ContainsKey("source"))
        {
            return json;
        }

        var source = widget["source"]?.ToString() ?? "System";
        var sourceKey = source switch
        {
            "HomeAssistant" or "1" => "homeAssistant",
            "UniFi" or "2" => "uniFi",
            "Web" or "3" => "web",
            "Script" or "4" => "script",
            "Ping" or "5" => "ping",
            "Clock" or "6" => "clock",
            _ => "system",
        };
        var oldLook = widget["look"] as JsonObject ?? [];
        var (firstFormat, secondFormat) = SplitFormat(oldLook["format"]?.ToString() ?? "");
        var options = widget[sourceKey]?.DeepClone() as JsonObject ?? [];

        // a script of 0.1 that printed value2 gives two answers of one value: each keeps its part of the format ("{value} °C|{value} %")
        var first = Value(source, sourceKey, options, oldLook, sourceKey == "script" && secondFormat.Length > 0 ? $"{firstFormat}|{secondFormat}" : firstFormat, oldLook["valueColor"]);
        var values = new JsonArray();
        values.Add((JsonNode)first);
        var metric = options["metric"]?.ToString();
        if (sourceKey == "system" && metric == "Network")
        {
            first["label"] = "Download";
            values.Add((JsonNode)Second(source, sourceKey, options, oldLook, secondFormat, "Upload", second => second["metric"] = "NetworkUp"));
            DefaultArrows(first, values[1]!.AsObject());
        }
        else if (sourceKey == "uniFi" && (metric is null or "WanThroughput"))
        {
            first["label"] = "Download";
            values.Add((JsonNode)Second(source, sourceKey, options, oldLook, secondFormat, "Upload", second => second["metric"] = "WanUpload"));
            DefaultArrows(first, values[1]!.AsObject());
        }
        else if (sourceKey == "web" && options["secondJsonPath"]?.ToString() is { Length: > 0 } secondPath)
        {
            values.Add((JsonNode)Second(source, sourceKey, options, oldLook, secondFormat, "", second => second["jsonPath"] = secondPath));
        }

        foreach (var value in values.OfType<JsonObject>())
        {
            (value[sourceKey] as JsonObject)?.Remove("secondJsonPath");
        }

        var sparkline = oldLook["showSparkline"]?.GetValue<bool>() == true;
        var look = new JsonObject
        {
            ["visual"] = sparkline ? "Graph" : "Text",
            ["icon"] = oldLook["icon"]?.DeepClone() ?? JsonValue.Create(""),
            ["showIcon"] = oldLook["showIcon"]?.DeepClone() ?? JsonValue.Create(true),
            ["label"] = oldLook["label"]?.DeepClone() ?? JsonValue.Create(""),
            ["iconColor"] = oldLook["iconColor"]?.DeepClone() ?? JsonValue.Create("Accent"),
            ["compact"] = oldLook["compact"]?.DeepClone() ?? JsonValue.Create(false),
            ["chartWidth"] = sparkline ? 34 : 46,
        };

        foreach (var key in SourceKeys)
        {
            widget.Remove(key);
        }

        widget.Remove("source");
        widget["values"] = values;
        widget["look"] = look;
        widget["legacy"] = true;
        return widget.ToJsonString();
    }

    private static JsonObject Value(string source, string sourceKey, JsonObject options, JsonObject oldLook, string format, JsonNode? color) => new()
    {
        ["label"] = "",
        ["source"] = source,
        [sourceKey] = options.DeepClone(),
        ["look"] = new JsonObject
        {
            ["format"] = format.Replace("{value2}", "{value}", StringComparison.Ordinal).Trim(),
            ["showUnit"] = oldLook["showUnit"]?.DeepClone() ?? JsonValue.Create(true),
            ["decimals"] = oldLook["decimals"]?.DeepClone() ?? JsonValue.Create(-1),
            ["color"] = color?.DeepClone() ?? JsonValue.Create("Default"),
            ["warningAbove"] = oldLook["warningAbove"]?.DeepClone(),
            ["criticalAbove"] = oldLook["criticalAbove"]?.DeepClone(),
            ["lowIsBad"] = oldLook["lowIsBad"]?.DeepClone() ?? JsonValue.Create(false),
        },
    };

    private static JsonObject Second(string source, string sourceKey, JsonObject options, JsonObject oldLook, string format, string label, Action<JsonObject> change)
    {
        var second = Value(source, sourceKey, options, oldLook, format, oldLook["secondColor"] ?? JsonValue.Create("Blue"));
        second["label"] = label;
        second["look"]!["warningAbove"] = null;
        second["look"]!["criticalAbove"] = null;
        change((JsonObject)second[sourceKey]!);
        return second;
    }

    /// <summary>Download and upload without a format of their own keep their arrows.</summary>
    private static void DefaultArrows(JsonObject first, JsonObject second)
    {
        if ((first["look"]!["format"]?.ToString() ?? "").Length == 0)
        {
            first["look"]!["format"] = "↓ {value} {unit}";
        }

        if ((second["look"]!["format"]?.ToString() ?? "").Length == 0)
        {
            second["look"]!["format"] = "↑ {value} {unit}";
        }
    }

    /// <summary>
    /// The format of 0.1 split by its placeholders: what speaks of {value2} is the second value's ("↑ {value2} {unit}" → "↑ {value} {unit}"), the
    /// rest the first's – also when both are in one group ("{value} / {value2} {unit}" → "{value} /" and "{value} {unit}").
    /// </summary>
    internal static (string First, string Second) SplitFormat(string format)
    {
        var first = new List<string>();
        var second = new List<string>();
        foreach (var group in format.Split('|'))
        {
            var at = group.IndexOf("{value2}", StringComparison.Ordinal);
            if (at < 0)
            {
                first.Add(group);
                continue;
            }

            var before = group[..at];
            if (before.Contains("{value}", StringComparison.Ordinal) || before.Contains("{text}", StringComparison.Ordinal))
            {
                first.Add(before);
                second.Add(group[at..].Replace("{value2}", "{value}", StringComparison.Ordinal));
                continue;
            }

            // {value2} first: what follows it up to the first value's text is the second's ("↑ {value2} {unit} ↓ {value} {unit}")
            var rest = group[(at + "{value2}".Length)..];
            var next = new[] { rest.IndexOf("{value}", StringComparison.Ordinal), rest.IndexOf("{text}", StringComparison.Ordinal) }
                .Where(index => index >= 0).DefaultIfEmpty(-1).Min();
            if (next < 0)
            {
                second.Add(group.Replace("{value2}", "{value}", StringComparison.Ordinal));
                continue;
            }

            var close = next > 0 ? rest.LastIndexOf('}', next - 1) : -1;
            var cut = close >= 0 ? close + 1 : next;
            second.Add(group[..(at + "{value2}".Length + cut)].Replace("{value2}", "{value}", StringComparison.Ordinal));
            first.Add(rest[cut..]);
        }

        static string Clean(IEnumerable<string> parts) => string.Join(" ", parts.Select(part => part.Trim()).Where(part => part.Length > 0));
        return (Clean(first), Clean(second));
    }
}
