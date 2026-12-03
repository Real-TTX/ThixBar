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
        var groups = (oldLook["format"]?.ToString() ?? "").Split('|');
        var options = widget[sourceKey]?.DeepClone() as JsonObject ?? [];

        var first = Value(source, sourceKey, options, oldLook, groups.Length > 0 ? groups[0] : "", oldLook["valueColor"]);
        var values = new JsonArray { first };
        var metric = options["metric"]?.ToString();
        if (sourceKey == "system" && metric == "Network")
        {
            first["label"] = "Download";
            values.Add(Second(source, sourceKey, options, oldLook, groups, "Upload", second => second["metric"] = "NetworkUp"));
            DefaultArrows(first, values[1]!.AsObject(), groups);
        }
        else if (sourceKey == "uniFi" && (metric is null or "WanThroughput"))
        {
            first["label"] = "Download";
            values.Add(Second(source, sourceKey, options, oldLook, groups, "Upload", second => second["metric"] = "WanUpload"));
            DefaultArrows(first, values[1]!.AsObject(), groups);
        }
        else if (sourceKey == "web" && options["secondJsonPath"]?.ToString() is { Length: > 0 } secondPath)
        {
            values.Add(Second(source, sourceKey, options, oldLook, groups, "", second => second["jsonPath"] = secondPath));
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

    private static JsonObject Second(string source, string sourceKey, JsonObject options, JsonObject oldLook, string[] groups, string label, Action<JsonObject> change)
    {
        var second = Value(source, sourceKey, options, oldLook, groups.Length > 1 ? groups[1] : "", oldLook["secondColor"] ?? JsonValue.Create("Blue"));
        second["label"] = label;
        second["look"]!["warningAbove"] = null;
        second["look"]!["criticalAbove"] = null;
        change((JsonObject)second[sourceKey]!);
        return second;
    }

    /// <summary>Download and upload without a format of their own keep their arrows.</summary>
    private static void DefaultArrows(JsonObject first, JsonObject second, string[] groups)
    {
        if (groups[0].Trim().Length == 0)
        {
            first["look"]!["format"] = "↓ {value} {unit}";
        }

        if (groups.Length < 2 || groups[1].Trim().Length == 0)
        {
            second["look"]!["format"] = "↑ {value} {unit}";
        }
    }
}
