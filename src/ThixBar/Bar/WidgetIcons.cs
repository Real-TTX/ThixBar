using Avalonia;
using Avalonia.Media;
using MatDesktop;

namespace ThixBar.Bar;

/// <summary>
/// The icons a widget can wear: the icons of MatDesktop's sprite plus a few the sprite has no use for elsewhere (processor, thermometer, memory,
/// battery, bolt, bulb, Wi-Fi, sun …). Those are drawn on the same 24 grid with round strokes (shapes after Lucide, ISC licence) and installed as
/// resources "MatIcon.&lt;name&gt;" next to the sprite's, so <see cref="MatIcon"/> draws them like any other. They are content of the widgets,
/// not chrome of the app.
/// </summary>
internal static class WidgetIcons
{
    /// <summary>The icons ThixBar adds (name → path on the 24 grid).</summary>
    public static readonly IReadOnlyDictionary<string, string> Extra = new Dictionary<string, string>
    {
        ["cpu"] = "M6 4h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M10 9h4a1 1 0 0 1 1 1v4a1 1 0 0 1-1 1h-4a1 1 0 0 1-1-1v-4a1 1 0 0 1 1-1z "
                  + "M9 2v2 M15 2v2 M9 20v2 M15 20v2 M2 9h2 M2 15h2 M20 9h2 M20 15h2",
        ["thermometer"] = "M14 4v10.54a4 4 0 1 1-4 0V4a2 2 0 0 1 4 0z",
        ["memory"] = "M4 6h16a2 2 0 0 1 2 2v1.5a1.5 1.5 0 0 0 0 3V16a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-3.5a1.5 1.5 0 0 0 0-3V8a2 2 0 0 1 2-2z "
                     + "M6 18v2 M10 18v2 M14 18v2 M18 18v2 M7 10v4 M12 10v4 M17 10v4",
        ["battery"] = "M4 7h12a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2z M22 11v2 M6 10v4 M10 10v4",
        ["battery-charging"] = "M15 7h1a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2h-2 M6 17H4a2 2 0 0 1-2-2V9a2 2 0 0 1 2-2h1 M11 7l-3 5h4l-3 5 M22 11v2",
        ["zap"] = "M13 2L3 14h9l-1 8 10-12h-9l1-8z",
        ["lightbulb"] = "M15 14c.2-1 .7-1.7 1.5-2.5 1-.9 1.5-2.2 1.5-3.5A6 6 0 0 0 6 8c0 1 .2 2.2 1.5 3.5.7.7 1.3 1.5 1.5 2.5 M9 18h6 M10 22h4",
        ["wifi"] = "M12 20h.01 M2 8.82a15 15 0 0 1 20 0 M5 12.86a10 10 0 0 1 14 0 M8.5 16.43a5 5 0 0 1 7 0",
        ["arrow-up-down"] = "M7 4v16 M3 16l4 4 4-4 M17 20V4 M21 8l-4-4-4 4",
        ["gauge"] = "M12 14l4-4 M3.34 19a10 10 0 1 1 17.32 0",
        ["droplet"] = "M12 22a7 7 0 0 0 7-7c0-2-1-3.9-3-5.5s-3.5-4-4-6.5c-.5 2.5-2 4.9-4 6.5C6 11.1 5 13 5 15a7 7 0 0 0 7 7z",
        ["flame"] = "M8.5 14.5A2.5 2.5 0 0 0 11 12c0-1.38-.5-2-1-3-1.07-2.14-.22-4.05 2-6 .5 2.5 2 4.9 4 6.5 2 1.6 3 3.5 3 5.5a7 7 0 1 1-14 0c0-1.15.43-2.29 1-3a2.5 2.5 0 0 0 2.5 2.5z",
        ["router"] = "M4 14h16a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2z M6.01 18H6 M10.01 18H10 M15 10v4 M17.84 7.17a4 4 0 0 0-5.66 0 M20.66 4.34a8 8 0 0 0-11.31 0",
        ["music"] = "M9 18V5l12-2v13 M6 15a3 3 0 1 0 0 6 3 3 0 0 0 0-6z M18 13a3 3 0 1 0 0 6 3 3 0 0 0 0-6z",
        ["wind"] = "M17.7 7.7a2.5 2.5 0 1 1 1.8 4.3H2 M9.6 4.6A2 2 0 1 1 11 8H2 M12.6 19.4A2 2 0 1 0 14 16H2",
        ["printer"] = "M6 9V2h12v7 M6 18H4a2 2 0 0 1-2-2v-5a2 2 0 0 1 2-2h16a2 2 0 0 1 2 2v5a2 2 0 0 1-2 2h-2 M6 14h12v8H6z",
    };

    /// <summary>The icons the widget form offers (the sprite's that suit a widget, then ThixBar's own).</summary>
    public static IReadOnlyList<string> Offered { get; } =
    [
        "cpu", "thermometer", "memory", "hard-drive", "arrow-up-down", "arrow-up", "arrow-down", "wifi", "router", "network", "globe", "activity", "gauge", "battery",
        "battery-charging", "zap", "lightbulb", "power", "home", "sun", "moon", "droplet", "flame", "wind", "clock", "calendar", "bell", "mail",
        "users", "user", "server", "database", "cloud", "terminal", "code", "git", "rocket", "check-circle", "alert", "shield", "lock", "key",
        "star", "heart", "music", "tv", "monitor", "smartphone", "printer", "gamepad", "bar-chart", "dashboard", "download", "upload", "dollar",
        "message-square", "box", "play", "toggle", "layers", "list", "circle", "x",
    ];

    /// <summary>Adds the extra icons to the application's resources (once, after MatDesktop's theme).</summary>
    public static void Install(Application app)
    {
        foreach (var (name, path) in Extra)
        {
            var key = "MatIcon." + name;
            if (!app.Resources.ContainsKey(key))
            {
                app.Resources[key] = Geometry.Parse(path);
            }
        }
    }

    /// <summary>The geometry of an icon (sprite or extra), or null.</summary>
    public static Geometry? Find(string name) => MatIcon.Find(name);
}
