using System.Globalization;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The widgets: list, create, change, delete, duplicate, order, pause, hide on this computer. Synced through the cloud; what belongs to this device
/// stays here: the secret header of a web widget (SecretService), which widgets this computer hides and which scripts it trusts (AppSettings).
/// Everything a widget needs is checked here; reading its value is <see cref="WidgetEngine"/>'s job.
/// </summary>
public static class WidgetService
{
    public const int MaxNameLength = 60;
    public const int MinIntervalSeconds = 1;
    public const int MaxIntervalSeconds = 24 * 60 * 60;
    public const int MaxScriptLength = 64 * 1024;
    public const int MaxQuickActions = 6;

    /// <summary>Every widget of the account, in the order of the bar.</summary>
    public static IReadOnlyList<Widget> List() => BarStore.Load<Widget>().OrderBy(widget => widget.Position).ThenBy(widget => widget.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The widgets this computer shows: on, made for this system, not hidden here.</summary>
    public static IReadOnlyList<Widget> Shown()
    {
        var hidden = SettingsService.Get().HiddenWidgets;
        return List().Where(widget => widget.IsEnabled && IsForThisSystem(widget) && !hidden.Contains(widget.Id)).ToList();
    }

    public static Widget? Get(Guid id) => BarStore.Find<Widget>(id);

    public static bool IsForThisSystem(Widget widget) => widget.Platforms switch
    {
        WidgetPlatforms.Windows => OperatingSystem.IsWindows(),
        WidgetPlatforms.MacOS => OperatingSystem.IsMacOS(),
        _ => true,
    };

    public static bool IsHiddenHere(Guid id) => SettingsService.Get().HiddenWidgets.Contains(id);

    public static Widget Create(WidgetInput input)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var checkedInput = Validate(input, null);
        var now = AppClock.Stamp();
        var position = List().Select(widget => widget.Position + 1).DefaultIfEmpty(0).Max();
        var widget = Apply(new Widget { CreateDate = now, Position = position }, checkedInput) with { UpdateDate = now };
        BarStore.Save(widget);
        SaveDeviceData(widget, checkedInput);
        DataEvents.Raise(EntityKind.Widget, widget.Id);
        return Get(widget.Id)!;
    }

    public static Widget Update(Guid id, WidgetInput input)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var existing = BarStore.Find<Widget>(id) ?? throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        var checkedInput = Validate(input, id);
        var widget = Apply(existing, checkedInput) with { UpdateDate = AppClock.Stamp() };
        BarStore.Save(widget);
        SaveDeviceData(widget, checkedInput);
        DataEvents.Raise(EntityKind.Widget, id);
        return Get(id)!;
    }

    public static void Delete(Guid id)
    {
        AccessPolicy.EnsureConfigurationEditable();
        if (BarStore.Find<Widget>(id) is null)
        {
            throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        }

        BarStore.Delete(EntityKind.Widget, id, AppClock.Stamp(), keepTombstone: true);
        ForgetDeviceData(id);
        DataEvents.Raise(EntityKind.Widget, id);
    }

    /// <summary>A copy under a new name ("… (Kopie)"), right after the original.</summary>
    public static Widget Duplicate(Guid id)
    {
        var widget = Get(id) ?? throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        var name = $"{widget.Name} (Kopie)";
        for (var number = 2; List().Any(other => string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            name = $"{widget.Name} (Kopie {number})";
        }

        var copy = Create(ToInput(widget) with { Name = name });
        return MoveTo(copy.Id, List().ToList().FindIndex(other => other.Id == id) + 1);
    }

    /// <summary>On (read and shown on every computer) or paused.</summary>
    public static Widget SetEnabled(Guid id, bool enabled)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var widget = BarStore.Find<Widget>(id) ?? throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        if (widget.IsEnabled == enabled)
        {
            return widget;
        }

        var changed = widget with { IsEnabled = enabled, UpdateDate = AppClock.Stamp() };
        BarStore.Save(changed);
        DataEvents.Raise(EntityKind.Widget, id);
        return changed;
    }

    /// <summary>Hides a widget on this computer only (the others keep showing it) – or shows it again.</summary>
    public static void SetHiddenHere(Guid id, bool hidden)
    {
        if (BarStore.Find<Widget>(id) is null)
        {
            throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        }

        SettingsService.UpdateHiddenWidgets(current => hidden ? current.Append(id).Distinct().ToList() : current.Where(other => other != id).ToList());
        DataEvents.Raise(EntityKind.Widget, id);
    }

    /// <summary>Moves a widget one place to the left (-1) or right (+1) in the bar.</summary>
    public static Widget Move(Guid id, int delta)
    {
        var order = List().ToList();
        var index = order.FindIndex(widget => widget.Id == id);
        if (index < 0)
        {
            throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        }

        return MoveTo(id, Math.Clamp(index + delta, 0, order.Count - 1));
    }

    /// <summary>Puts a widget at a place of the bar (0 = first) and numbers the others again.</summary>
    public static Widget MoveTo(Guid id, int index)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var order = List().ToList();
        var widget = order.FirstOrDefault(other => other.Id == id) ?? throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        order.Remove(widget);
        order.Insert(Math.Clamp(index, 0, order.Count), widget);
        var now = AppClock.Stamp();
        for (var position = 0; position < order.Count; position++)
        {
            if (order[position].Position != position)
            {
                BarStore.Save(order[position] with { Position = position, UpdateDate = now });
            }
        }

        DataEvents.Raise(EntityKind.Widget);
        return Get(id)!;
    }

    /// <summary>Allows the scripts and programs of a widget that came from another device on this computer (after the person read them).</summary>
    public static void TrustScripts(Guid id)
    {
        AccessPolicy.EnsureScriptsAllowed();
        var widget = Get(id) ?? throw new BusinessException("Dieses Widget gibt es nicht mehr.");
        ScriptTrust.Trust(widget);
        DataEvents.Raise(EntityKind.Widget, id);
    }

    /// <summary>The input of the form for a widget (with the secret header of this device).</summary>
    public static WidgetInput ToInput(Widget widget) => new()
    {
        Name = widget.Name,
        Description = widget.Description,
        IsEnabled = widget.IsEnabled,
        Platforms = widget.Platforms,
        Source = widget.Source,
        TemplateId = widget.TemplateId,
        System = widget.System,
        HomeAssistant = widget.HomeAssistant,
        UniFi = widget.UniFi,
        Web = widget.Web,
        Script = widget.Script,
        Ping = widget.Ping,
        Clock = widget.Clock,
        Look = widget.Look,
        IntervalSeconds = widget.IntervalSeconds,
        Click = widget.Click,
        QuickActions = widget.QuickActions,
        WebSecret = SecretService.Read(WebSecretKey(widget.Id)) ?? "",
    };

    /// <summary>The data source a widget reads from (Guid.Empty: none).</summary>
    public static Guid ConnectionOf(Widget widget) => widget.Source switch
    {
        WidgetSource.HomeAssistant => widget.HomeAssistant.ConnectionId,
        WidgetSource.UniFi => widget.UniFi.ConnectionId,
        WidgetSource.Web => widget.Web.ConnectionId,
        _ => Guid.Empty,
    };

    /// <summary>
    /// A widget as the form has it, checked but not saved (the live preview and "Jetzt testen" read it). The id is the widget's, or a new one.
    /// </summary>
    public static Widget Preview(WidgetInput input, Guid? id)
    {
        var checkedInput = Validate(input, id, checkName: false);
        return Apply(new Widget { Id = id ?? Guid.Empty, CreateDate = AppClock.UtcNow, UpdateDate = AppClock.UtcNow }, checkedInput);
    }

    /// <summary>The device data of a widget go (it was deleted here or in the cloud).</summary>
    internal static void ForgetDeviceData(Guid id)
    {
        SecretService.Forget(WebSecretKey(id));
        ScriptTrust.Forget(id);
        if (SettingsService.Get().HiddenWidgets.Contains(id))
        {
            SettingsService.UpdateHiddenWidgets(current => current.Where(other => other != id).ToList());
        }
    }

    internal static string WebSecretKey(Guid id) => $"widget:{id:D}:header";

    /// <summary>The secret header value of a web widget on this device ("" when none).</summary>
    internal static string WebSecretOf(Guid id) => SecretService.Read(WebSecretKey(id)) ?? "";

    private static WidgetInput Validate(WidgetInput input, Guid? id, bool checkName = true)
    {
        var name = input.Name.Trim();
        if (checkName)
        {
            if (name.Length == 0)
            {
                throw new BusinessException("Bitte einen Namen für das Widget angeben.", nameof(WidgetInput.Name));
            }

            if (name.Length > MaxNameLength)
            {
                throw new BusinessException($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", nameof(WidgetInput.Name));
            }

            if (List().Any(other => other.Id != id && string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                throw new BusinessException($"Ein Widget „{name}“ gibt es schon.", nameof(WidgetInput.Name));
            }
        }

        if (!Enum.IsDefined(input.Source) || !Enum.IsDefined(input.Platforms))
        {
            throw new BusinessException("Diese Quelle gibt es nicht.", nameof(WidgetInput.Source));
        }

        if (input.IntervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            throw new BusinessException($"Das Intervall liegt zwischen {MinIntervalSeconds} Sekunde und 24 Stunden.", nameof(WidgetInput.IntervalSeconds));
        }

        var checkedInput = input with { Name = name, Description = input.Description.Trim() };
        checkedInput = input.Source switch
        {
            WidgetSource.System => CheckSystem(checkedInput),
            WidgetSource.HomeAssistant => CheckHomeAssistant(checkedInput),
            WidgetSource.UniFi => CheckUniFi(checkedInput),
            WidgetSource.Web => CheckWeb(checkedInput),
            WidgetSource.Script => CheckScript(checkedInput),
            WidgetSource.Ping => CheckPing(checkedInput),
            _ => CheckClock(checkedInput),
        };
        checkedInput = checkedInput with { Look = CheckLook(checkedInput.Look) };
        var click = CheckAction(checkedInput.Click, "Click", isClick: true);
        if (checkedInput.QuickActions.Count > MaxQuickActions)
        {
            throw new BusinessException($"Höchstens {MaxQuickActions} Schnellaktionen.", "QuickActions");
        }

        var quick = checkedInput.QuickActions.Select(action => CheckAction(action, "QuickActions", isClick: false)).ToList();
        if (quick.Any(action => action.Label.Length == 0))
        {
            throw new BusinessException("Jede Schnellaktion braucht eine Beschriftung.", "QuickActions");
        }

        return checkedInput with { Click = click, QuickActions = quick };
    }

    private static WidgetInput CheckSystem(WidgetInput input)
    {
        if (!Enum.IsDefined(input.System.Metric))
        {
            throw new BusinessException("Diesen Messwert gibt es nicht.", "Metric");
        }

        return input with { System = input.System with { Target = input.System.Target.Trim() } };
    }

    private static WidgetInput CheckHomeAssistant(WidgetInput input)
    {
        var options = input.HomeAssistant;
        CheckConnection(options.ConnectionId, ConnectionKind.HomeAssistant);
        if (!Enum.IsDefined(options.Mode))
        {
            throw new BusinessException("Diese Art gibt es nicht.", "HaMode");
        }

        var entities = options.Entities.Select(entity => entity.Trim()).Where(entity => entity.Length > 0).Distinct().ToList();
        if (options.Mode != HomeAssistantMode.Count && entities.Count == 0)
        {
            throw new BusinessException("Bitte mindestens eine Entität angeben (z. B. sensor.wohnzimmer_temperatur).", "Entities");
        }

        foreach (var entity in entities)
        {
            if (!IsEntityId(entity))
            {
                throw new BusinessException($"„{entity}“ ist keine Entität (Bereich.name, z. B. light.kueche).", "Entities");
            }
        }

        var domain = options.Domain.Trim().ToLowerInvariant();
        if (options.Mode == HomeAssistantMode.Count && (domain.Length == 0 || !domain.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_')))
        {
            throw new BusinessException("Bitte einen Bereich angeben (z. B. light, switch, binary_sensor).", "Domain");
        }

        var state = options.CountedState.Trim();
        if (options.Mode == HomeAssistantMode.Count && state.Length == 0)
        {
            throw new BusinessException("Bitte den gezählten Zustand angeben (z. B. on).", "CountedState");
        }

        return input with { HomeAssistant = options with { Entities = entities, Domain = domain, CountedState = state, Attribute = options.Attribute.Trim() } };
    }

    private static WidgetInput CheckUniFi(WidgetInput input)
    {
        CheckConnection(input.UniFi.ConnectionId, ConnectionKind.UniFi);
        if (!Enum.IsDefined(input.UniFi.Metric))
        {
            throw new BusinessException("Diesen Messwert gibt es nicht.", "UniFiMetric");
        }

        return input;
    }

    private static WidgetInput CheckWeb(WidgetInput input)
    {
        var options = input.Web;
        var url = options.Url.Trim();
        if (options.ConnectionId != Guid.Empty)
        {
            CheckConnection(options.ConnectionId, ConnectionKind.Web);
            if (url.Length > 0 && !url.StartsWith('/') && !IsWebAddress(url))
            {
                throw new BusinessException("Bitte einen Pfad (/api/status) oder eine volle Adresse angeben.", "WebUrl");
            }
        }
        else if (!IsWebAddress(url))
        {
            throw new BusinessException("Das ist keine Web-Adresse (https://…).", "WebUrl");
        }

        foreach (var (path, field) in new[] { (options.JsonPath, "JsonPath"), (options.SecondJsonPath, "SecondJsonPath") })
        {
            if (path.Trim().Length > 0 && !JsonPath.IsValid(path.Trim()))
            {
                throw new BusinessException($"„{path.Trim()}“ ist kein gültiger Pfad (z. B. data.temperature oder items[0].count).", field);
            }
        }

        var header = options.ConnectionId == Guid.Empty ? options.HeaderName.Trim() : "";
        if (header.Any(character => character <= ' ' || character is ':' or '(' or ')' or ',' or '"'))
        {
            throw new BusinessException("Das ist kein gültiger Header-Name.", "HeaderName");
        }

        if (header.Length > 0 && input.WebSecret.Trim().Length == 0)
        {
            throw new BusinessException("Bitte den Wert für den Header angeben (er bleibt auf diesem Computer).", "WebSecret");
        }

        return input with
        {
            Web = options with { Url = url, JsonPath = options.JsonPath.Trim(), SecondJsonPath = options.SecondJsonPath.Trim(), HeaderName = header },
            WebSecret = header.Length > 0 ? input.WebSecret.Trim() : "",
        };
    }

    private static WidgetInput CheckScript(WidgetInput input)
    {
        var options = input.Script;
        if (!Enum.IsDefined(options.Shell))
        {
            throw new BusinessException("Diese Shell gibt es nicht.", "Shell");
        }

        if (options.Code.Trim().Length == 0)
        {
            throw new BusinessException("Bitte das Skript angeben.", "Script");
        }

        if (options.Code.Length > MaxScriptLength)
        {
            throw new BusinessException($"Das Skript ist zu lang (höchstens {MaxScriptLength / 1024} KB).", "Script");
        }

        if (options.TimeoutSeconds is < 1 or > 600)
        {
            throw new BusinessException("Die Laufzeit liegt zwischen 1 und 600 Sekunden.", "ScriptTimeout");
        }

        return input with { Script = options with { Code = options.Code.Replace("\r\n", "\n") } };
    }

    private static WidgetInput CheckPing(WidgetInput input)
    {
        var host = input.Ping.Host.Trim();
        if (host.Length == 0 || host.Length > 253 || host.Any(character => char.IsWhiteSpace(character) || character is '/' or '\\'))
        {
            throw new BusinessException("Bitte einen Rechnernamen oder eine IP-Adresse angeben (z. B. 1.1.1.1).", "PingHost");
        }

        return input with { Ping = input.Ping with { Host = host } };
    }

    private static WidgetInput CheckClock(WidgetInput input)
    {
        var format = input.Clock.Format.Trim();
        if (format.Length == 0)
        {
            format = "HH:mm";
        }

        try
        {
            _ = AppClock.Now.ToString(format, CultureInfo.GetCultureInfo("de-DE"));
        }
        catch (FormatException)
        {
            throw new BusinessException("Das ist kein gültiges Format (z. B. HH:mm oder ddd dd.MM. HH:mm).", "ClockFormat");
        }

        var zone = input.Clock.TimeZone.Trim();
        if (zone.Length > 0 && WidgetSources.FindTimeZone(zone) is null)
        {
            throw new BusinessException($"Die Zeitzone „{zone}“ kennt dieses System nicht (z. B. Europe/Berlin, America/New_York).", "TimeZone");
        }

        return input with { Clock = input.Clock with { Format = format, TimeZone = zone } };
    }

    private static WidgetLook CheckLook(WidgetLook look)
    {
        if (!Enum.IsDefined(look.IconColor) || !Enum.IsDefined(look.ValueColor) || !Enum.IsDefined(look.SecondColor))
        {
            throw new BusinessException("Diese Farbe gibt es nicht.", "Colors");
        }

        if (look.Decimals is < -1 or > 4)
        {
            throw new BusinessException("Die Nachkommastellen liegen zwischen 0 und 4.", "Decimals");
        }

        if (look.Label.Length > 40 || look.Format.Length > 120)
        {
            throw new BusinessException("Beschriftung oder Format sind zu lang.", "Format");
        }

        if (look.WarningAbove is { } warning && look.CriticalAbove is { } critical && (look.LowIsBad ? warning < critical : warning > critical))
        {
            throw new BusinessException(look.LowIsBad ? "Die Warnschwelle liegt über der kritischen Schwelle." : "Die Warnschwelle liegt unter der kritischen Schwelle.", "Thresholds");
        }

        return look with { Icon = look.Icon.Trim(), Label = look.Label.Trim(), Format = look.Format.Trim() };
    }

    private static WidgetAction CheckAction(WidgetAction action, string field, bool isClick)
    {
        if (!Enum.IsDefined(action.Kind) || !Enum.IsDefined(action.Shell))
        {
            throw new BusinessException("Diese Aktion gibt es nicht.", field);
        }

        var target = action.Target.Trim();
        switch (action.Kind)
        {
            case ActionKind.OpenUrl when !IsWebAddress(target):
                throw new BusinessException("Bitte eine Web-Adresse für die Aktion angeben (https://…).", field);
            case ActionKind.HomeAssistantService when !IsServiceName(target):
                throw new BusinessException("Bitte einen Dienst angeben (z. B. light.toggle oder scene.turn_on).", field);
            case ActionKind.HomeAssistantService when action.Argument.Trim().Length > 0 && action.Argument.Trim() != "all" && !IsEntityId(action.Argument.Trim()):
                throw new BusinessException($"„{action.Argument.Trim()}“ ist keine Entität.", field);
            case ActionKind.RunScript when action.Code.Trim().Length == 0:
                throw new BusinessException("Bitte das Skript der Aktion angeben.", field);
            case ActionKind.RunScript when action.Code.Length > MaxScriptLength:
                throw new BusinessException("Das Skript der Aktion ist zu lang.", field);
            case ActionKind.OpenProgram when target.Length == 0:
                throw new BusinessException("Bitte das Programm oder die Datei angeben.", field);
            case ActionKind.None when !isClick:
                throw new BusinessException("Eine Schnellaktion braucht eine Art.", field);
        }

        return action with
        {
            Label = action.Label.Trim(),
            Icon = action.Icon.Trim(),
            Target = target,
            Argument = action.Argument.Trim(),
            Code = action.Kind == ActionKind.RunScript ? action.Code.Replace("\r\n", "\n") : "",
        };
    }

    private static void CheckConnection(Guid id, ConnectionKind kind)
    {
        if (id == Guid.Empty)
        {
            throw new BusinessException(kind switch
            {
                ConnectionKind.HomeAssistant => "Bitte eine Home-Assistant-Datenquelle wählen (oder unter „Datenquellen“ anlegen).",
                ConnectionKind.UniFi => "Bitte eine UniFi-Datenquelle wählen (oder unter „Datenquellen“ anlegen).",
                _ => "Bitte eine Datenquelle wählen.",
            }, "Connection");
        }

        if (ConnectionService.Get(id) is not { } connection || connection.Kind != kind)
        {
            throw new BusinessException("Diese Datenquelle gibt es nicht mehr.", "Connection");
        }
    }

    private static bool IsWebAddress(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";

    internal static bool IsEntityId(string entity)
    {
        var dot = entity.IndexOf('.');
        return dot > 0 && dot < entity.Length - 1 && entity.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '_' or '.')
               && entity.Count(character => character == '.') == 1;
    }

    private static bool IsServiceName(string service) => IsEntityId(service);

    private static Widget Apply(Widget widget, WidgetInput input) => widget with
    {
        Name = input.Name,
        Description = input.Description,
        IsEnabled = input.IsEnabled,
        Platforms = input.Platforms,
        Source = input.Source,
        TemplateId = input.TemplateId,
        System = input.Source == WidgetSource.System ? input.System : new(),
        HomeAssistant = input.Source == WidgetSource.HomeAssistant ? input.HomeAssistant : new(),
        UniFi = input.Source == WidgetSource.UniFi ? input.UniFi : new(),
        Web = input.Source == WidgetSource.Web ? input.Web : new(),
        Script = input.Source == WidgetSource.Script ? input.Script : new(),
        Ping = input.Source == WidgetSource.Ping ? input.Ping : new(),
        Clock = input.Source == WidgetSource.Clock ? input.Clock : new(),
        Look = input.Look,
        IntervalSeconds = input.IntervalSeconds,
        Click = input.Click,
        QuickActions = input.QuickActions,
    };

    /// <summary>What belongs to this computer: the secret header, and the trust of the code written here.</summary>
    private static void SaveDeviceData(Widget widget, WidgetInput input)
    {
        if (input.Source == WidgetSource.Web && input.WebSecret.Length > 0)
        {
            SecretService.Save(WebSecretKey(widget.Id), input.WebSecret);
        }
        else
        {
            SecretService.Forget(WebSecretKey(widget.Id));
        }

        if (ScriptTrust.CodeOf(widget).Count > 0)
        {
            ScriptTrust.Trust(widget);
        }
    }
}
