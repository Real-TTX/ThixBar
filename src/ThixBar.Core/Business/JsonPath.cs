using System.Text.Json;

namespace ThixBar.Core.Business;

/// <summary>
/// The small path language of web widgets: names separated by dots, an index in brackets – <c>data.temperature</c>, <c>items[0].count</c>,
/// <c>$.sensors[2].value</c>, <c>results[-1]</c> (the last), <c>["name with spaces"].value</c>. No filters, no wildcards: one value.
/// </summary>
public static class JsonPath
{
    private abstract record Step;

    private sealed record NameStep(string Name) : Step;

    private sealed record IndexStep(int Index) : Step;

    public static bool IsValid(string path) => Parse(path) is not null;

    /// <summary>The element the path names in the document, or null when it is not there.</summary>
    public static JsonElement? Select(JsonElement root, string path)
    {
        var steps = Parse(path) ?? throw new FormatException(F("„{0}“ ist kein gültiger Pfad.", "“{0}” isn’t a valid path.", path));
        var current = root;
        foreach (var step in steps)
        {
            switch (step)
            {
                case NameStep name when current.ValueKind == JsonValueKind.Object:
                    if (!TryGetProperty(current, name.Name, out current))
                    {
                        return null;
                    }

                    break;
                case IndexStep index when current.ValueKind == JsonValueKind.Array:
                    var length = current.GetArrayLength();
                    var at = index.Index < 0 ? length + index.Index : index.Index;
                    if (at < 0 || at >= length)
                    {
                        return null;
                    }

                    current = current[at];
                    break;
                default:
                    return null;
            }
        }

        return current;
    }

    /// <summary>The text of an element: a string as it is, a number as written, true/false, an object or array as compact JSON.</summary>
    public static string TextOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        _ => element.GetRawText(),
    };

    /// <summary>The number of an element: a number, or a string that holds one ("21.5", "21,5 °C"); null otherwise.</summary>
    /// <summary>A plain number as JSON and Home Assistant write it ("21.5", "-3", "1.5e-3"); "21,5 °C" is none.</summary>
    public static bool IsNumber(string text) => PlainNumber(text) is not null;

    /// <summary>The value of a plain number ("1.5e-3" is 0.0015 – the German reading of a text would take its first digits); null: none.</summary>
    public static double? PlainNumber(string text) =>
        double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    public static double? NumberOf(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Number => element.GetDouble(),
        JsonValueKind.String => PlainNumber(element.GetString() ?? "") ?? WidgetFormat.ParseNumber(element.GetString() ?? ""),
        JsonValueKind.True => 1,
        JsonValueKind.False => 0,
        _ => null,
    };

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        return false;
    }

    private static List<Step>? Parse(string path)
    {
        var text = path.Trim();
        if (text.StartsWith('$'))
        {
            text = text[1..];
        }

        var steps = new List<Step>();
        var position = 0;
        while (position < text.Length)
        {
            var character = text[position];
            if (character == '.')
            {
                if (position == text.Length - 1 || text[position + 1] == '.')
                {
                    return null;
                }

                position++;
                continue;
            }

            if (character == '[')
            {
                var end = text.IndexOf(']', position);
                if (end < 0)
                {
                    return null;
                }

                var inner = text[(position + 1)..end].Trim();
                if (inner.Length >= 2 && (inner[0] == '"' && inner[^1] == '"' || inner[0] == '\'' && inner[^1] == '\''))
                {
                    steps.Add(new NameStep(inner[1..^1]));
                }
                else if (int.TryParse(inner, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var index))
                {
                    steps.Add(new IndexStep(index));
                }
                else
                {
                    return null;
                }

                position = end + 1;
                continue;
            }

            var start = position;
            while (position < text.Length && text[position] is not '.' and not '[')
            {
                if (text[position] is ']' or ' ' or '"' or '\'')
                {
                    return null;
                }

                position++;
            }

            steps.Add(new NameStep(text[start..position]));
        }

        return steps.Count > 0 ? steps : null;
    }
}
