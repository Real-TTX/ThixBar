using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The widgets: list, create, change, delete, duplicate, order, pause, hide on this computer. Synced through the cloud; what belongs to this device
/// stays here: the secret header of a web value (SecretService), which widgets this computer hides and which scripts it trusts (AppSettings).
/// Everything a widget needs is checked here; reading its value is <see cref="WidgetEngine"/>'s job.
/// </summary>
public static class WidgetService
{
    public const int MaxNameLength = 60;
    public const int MinIntervalSeconds = 1;
    public const int MaxIntervalSeconds = 24 * 60 * 60;
    public const int MaxScriptLength = 64 * 1024;
    public const int MaxQuickActions = 6;
    public const int MaxValues = 8;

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

    public static Widget Create(WidgetInput input) => Create(input, copyOf: null);

    /// <summary>Creates a widget; a copy (<paramref name="copyOf"/>) trusts only the code its original was trusted with on this computer.</summary>
    private static Widget Create(WidgetInput input, Widget? copyOf)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var checkedInput = Validate(input, null);
        var now = AppClock.Stamp();
        var position = List().Select(widget => widget.Position + 1).DefaultIfEmpty(0).Max();
        var widget = Apply(new Widget { CreateDate = now, Position = position }, checkedInput) with { UpdateDate = now };
        BarStore.Save(widget);
        SaveDeviceData(widget, checkedInput, copyOf);
        DataEvents.Raise(EntityKind.Widget, widget.Id);
        return Get(widget.Id)!;
    }

    public static Widget Update(Guid id, WidgetInput input)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var existing = BarStore.Find<Widget>(id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
        var checkedInput = Validate(input, id);
        var widget = Apply(existing, checkedInput) with { UpdateDate = AppClock.Stamp() };
        BarStore.Save(widget);
        SaveDeviceData(widget, checkedInput, existing);
        DataEvents.Raise(EntityKind.Widget, id);
        return Get(id)!;
    }

    public static void Delete(Guid id)
    {
        AccessPolicy.EnsureConfigurationEditable();
        if (BarStore.Find<Widget>(id) is null)
        {
            throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
        }

        BarStore.Delete(EntityKind.Widget, id, AppClock.Stamp(), keepTombstone: true);
        ForgetDeviceData(id);
        DataEvents.Raise(EntityKind.Widget, id);
    }

    /// <summary>A copy under a new name ("… (Kopie)"), right after the original.</summary>
    public static Widget Duplicate(Guid id)
    {
        var widget = Get(id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
        var name = F("{0} (Kopie)", "{0} (copy)", widget.Name);
        for (var number = 2; List().Any(other => string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)); number++)
        {
            name = F("{0} (Kopie {1})", "{0} (copy {1})", widget.Name, number);
        }

        var copy = Create(ToInput(widget) with { Name = name }, copyOf: widget);
        return MoveTo(copy.Id, List().ToList().FindIndex(other => other.Id == id) + 1);
    }

    /// <summary>On (read and shown on every computer) or paused.</summary>
    /// <summary>How often the widget is read (its menu in the bar). A widget of 0.1 stays one: its copy of 0.1 carries an interval too.</summary>
    public static Widget SetInterval(Guid id, int seconds)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var widget = BarStore.Find<Widget>(id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
        if (seconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            throw new BusinessException(F("Das Intervall liegt zwischen {0} Sekunde und 24 Stunden.", "The interval is between {0} second and 24 hours.", MinIntervalSeconds), nameof(WidgetInput.IntervalSeconds));
        }

        if (widget.IntervalSeconds == seconds)
        {
            return widget;
        }

        var changed = widget with { IntervalSeconds = seconds, UpdateDate = AppClock.Stamp() };
        BarStore.Save(changed);
        DataEvents.Raise(EntityKind.Widget, id);
        return changed;
    }

    public static Widget SetEnabled(Guid id, bool enabled)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var widget = BarStore.Find<Widget>(id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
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
            throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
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
            throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
        }

        return MoveTo(id, Math.Clamp(index + delta, 0, order.Count - 1));
    }

    /// <summary>Puts a widget at a place of the bar (0 = first) and numbers the others again.</summary>
    public static Widget MoveTo(Guid id, int index)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var order = List().ToList();
        var widget = order.FirstOrDefault(other => other.Id == id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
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
        var widget = Get(id) ?? throw new BusinessException(T("Dieses Widget gibt es nicht mehr.", "This widget no longer exists."));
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
        TemplateId = widget.TemplateId,
        Values = widget.Values,
        Look = widget.Look,
        IntervalSeconds = widget.IntervalSeconds,
        Click = widget.Click,
        QuickActions = widget.QuickActions,
        WebSecret = SecretService.Read(WebSecretKey(widget.Id)) ?? "",
    };

    /// <summary>Whether a widget reads from (or acts on) a data source.</summary>
    public static bool UsesConnection(Widget widget, Guid connectionId) =>
        connectionId != Guid.Empty
        && (widget.Values.Any(value => value.ConnectionId == connectionId)
            || widget.Click.ConnectionId == connectionId
            || widget.QuickActions.Any(action => action.ConnectionId == connectionId));

    /// <summary>The FRITZ!Box an action of a widget switches: its own, else the one of the widget's first FRITZ!Box value, else the only one there is.</summary>
    public static Guid FritzBoxOf(Widget widget, WidgetAction action) =>
        action.ConnectionId != Guid.Empty
            ? action.ConnectionId
            : widget.Values.FirstOrDefault(value => value.Source == WidgetSource.FritzBox)?.FritzBox.ConnectionId
              ?? (ConnectionService.OfKind(ConnectionKind.FritzBox) is [var only] ? only.Id : Guid.Empty);

    /// <summary>The data source of Home Assistant an action of a widget uses: its own, else the one of the widget's first Home Assistant value.</summary>
    public static Guid HomeAssistantOf(Widget widget, WidgetAction action) =>
        action.ConnectionId != Guid.Empty
            ? action.ConnectionId
            : widget.Values.FirstOrDefault(value => value.Source == WidgetSource.HomeAssistant)?.HomeAssistant.ConnectionId
              ?? (ConnectionService.OfKind(ConnectionKind.HomeAssistant) is [var only] ? only.Id : Guid.Empty);

    /// <summary>
    /// A widget as the form has it, checked but not saved (the live preview and "Jetzt testen" read it). The id is the widget's, or a new one.
    /// </summary>
    public static Widget Preview(WidgetInput input, Guid? id)
    {
        var checkedInput = Validate(input, id, checkName: false);
        // no time of its own: the widths a preview keeps stay the same from one preview to the next
        return Apply(new Widget { Id = id ?? Guid.Empty }, checkedInput);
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

    /// <summary>The secret header value of a web value without data source on this device ("" when none).</summary>
    internal static string WebSecretOf(Guid id) => SecretService.Read(WebSecretKey(id)) ?? "";

    /// <summary>The field of a value in the form ("Value1.Entities"): the form shows an error at the field of that value.</summary>
    public static string ValueField(int index, string field) => $"Value{index}.{field}";

    private static WidgetInput Validate(WidgetInput input, Guid? id, bool checkName = true)
    {
        var name = input.Name.Trim();
        if (checkName)
        {
            if (name.Length == 0)
            {
                throw new BusinessException(T("Bitte einen Namen für das Widget angeben.", "Please enter a name for the widget."), nameof(WidgetInput.Name));
            }

            if (name.Length > MaxNameLength)
            {
                throw new BusinessException(F("Der Name ist zu lang (höchstens {0} Zeichen).", "The name is too long (at most {0} characters).", MaxNameLength), nameof(WidgetInput.Name));
            }

            if (List().Any(other => other.Id != id && string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)))
            {
                throw new BusinessException(F("Ein Widget „{0}“ gibt es schon.", "A widget “{0}” already exists.", name), nameof(WidgetInput.Name));
            }
        }

        if (!Enum.IsDefined(input.Platforms))
        {
            throw new BusinessException(T("Diese Systeme gibt es nicht.", "These systems don’t exist."), "Platforms");
        }

        if (input.IntervalSeconds is < MinIntervalSeconds or > MaxIntervalSeconds)
        {
            throw new BusinessException(F("Das Intervall liegt zwischen {0} Sekunde und 24 Stunden.", "The interval is between {0} second and 24 hours.", MinIntervalSeconds), nameof(WidgetInput.IntervalSeconds));
        }

        if (input.Values.Count == 0)
        {
            throw new BusinessException(T("Bitte mindestens einen Wert angeben – das Widget zeigt seine Werte.", "Please add at least one value – the widget shows its values."), "Values");
        }

        if (input.Values.Count > MaxValues)
        {
            throw new BusinessException(F("Höchstens {0} Werte in einem Widget.", "At most {0} values in a widget.", MaxValues), "Values");
        }

        var values = input.Values.Select((value, index) => CheckValue(value, index)).ToList();
        var webSecret = "";
        if (values.Any(value => value.Source == WidgetSource.Web && value.Web.ConnectionId == Guid.Empty && value.Web.HeaderName.Length > 0))
        {
            webSecret = input.WebSecret.Trim();
            if (webSecret.Length == 0)
            {
                throw new BusinessException(T("Bitte den Wert für den Header angeben (er bleibt auf diesem Computer).", "Please enter the value for the header (it stays on this computer)."), "WebSecret");
            }
        }

        var look = CheckLook(input.Look, values);
        var checkedInput = input with { Name = name, Description = input.Description.Trim(), Values = values, Look = look, WebSecret = webSecret };
        var click = CheckAction(checkedInput.Click, "Click", isClick: true, values);
        if (checkedInput.QuickActions.Count > MaxQuickActions)
        {
            throw new BusinessException(F("Höchstens {0} Schnellaktionen.", "At most {0} quick actions.", MaxQuickActions), "QuickActions");
        }

        var quick = checkedInput.QuickActions.Select(action => CheckAction(action, "QuickActions", isClick: false, values)).ToList();
        if (quick.Any(action => action.Label.Length == 0))
        {
            throw new BusinessException(T("Jede Schnellaktion braucht eine Beschriftung.", "Every quick action needs a label."), "QuickActions");
        }

        return checkedInput with { Click = click, QuickActions = quick };
    }

    /// <summary>A value: its source and how it reads. Only the options of its source stay.</summary>
    private static WidgetValue CheckValue(WidgetValue value, int index)
    {
        if (!Enum.IsDefined(value.Source))
        {
            throw new BusinessException(T("Diese Quelle gibt es nicht.", "This source doesn’t exist."), ValueField(index, "Source"));
        }

        var label = value.Label.Trim();
        if (label.Length > 40)
        {
            throw new BusinessException(T("Der Name des Werts ist zu lang (höchstens 40 Zeichen).", "The name of the value is too long (at most 40 characters)."), ValueField(index, "Label"));
        }

        var checkedValue = new WidgetValue { Label = label, Source = value.Source, Look = CheckValueLook(value.Look, index) };
        return value.Source switch
        {
            WidgetSource.System => checkedValue with { System = CheckSystem(value.System, index) },
            WidgetSource.HomeAssistant => checkedValue with { HomeAssistant = CheckHomeAssistant(value.HomeAssistant, index) },
            WidgetSource.UniFi => checkedValue with { UniFi = CheckUniFi(value.UniFi, index) },
            WidgetSource.FritzBox => checkedValue with { FritzBox = CheckFritzBox(value.FritzBox, index) },
            WidgetSource.Web => checkedValue with { Web = CheckWeb(value.Web, index) },
            WidgetSource.Script => checkedValue with { Script = CheckScript(value.Script, index) },
            WidgetSource.Ping => checkedValue with { Ping = CheckPing(value.Ping, index) },
            _ => checkedValue with { Clock = CheckClock(value.Clock, index) },
        };
    }

    private static SystemSourceOptions CheckSystem(SystemSourceOptions options, int index)
    {
        if (!Enum.IsDefined(options.Metric))
        {
            throw new BusinessException(T("Diesen Messwert gibt es nicht.", "This metric doesn’t exist."), ValueField(index, "Metric"));
        }

        var target = options.Metric is SystemMetric.Disk or SystemMetric.DiskFree or SystemMetric.Network or SystemMetric.NetworkUp ? options.Target.Trim() : "";
        if (target == "*" && options.Metric is SystemMetric.Network or SystemMetric.NetworkUp)
        {
            target = "";
        }

        return options with { Target = target };
    }

    private static HomeAssistantSourceOptions CheckHomeAssistant(HomeAssistantSourceOptions options, int index)
    {
        CheckConnection(options.ConnectionId, ConnectionKind.HomeAssistant, ValueField(index, "Connection"));
        if (!Enum.IsDefined(options.Mode))
        {
            throw new BusinessException(T("Diese Art gibt es nicht.", "This kind doesn’t exist."), ValueField(index, "HaMode"));
        }

        var entities = options.Entities.Select(entity => entity.Trim()).Where(entity => entity.Length > 0).Distinct().ToList();
        if (options.Mode is HomeAssistantMode.State or HomeAssistantMode.Sum && entities.Count == 0)
        {
            throw new BusinessException(T("Bitte eine Entität angeben (z. B. sensor.wohnzimmer_temperatur).", "Please enter an entity (e.g. sensor.living_room_temperature)."), ValueField(index, "Entities"));
        }

        foreach (var entity in entities)
        {
            if (!IsEntityId(entity))
            {
                throw new BusinessException(F("„{0}“ ist keine Entität (Bereich.name, z. B. light.kueche).", "“{0}” isn’t an entity (domain.name, e.g. light.kitchen).", entity), ValueField(index, "Entities"));
            }
        }

        var domain = options.Domain.Trim().ToLowerInvariant();
        var state = options.CountedState.Trim();
        var area = options.Area.Trim();
        switch (options.Mode)
        {
            case HomeAssistantMode.Count when domain.Length == 0 || !domain.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_'):
                throw new BusinessException(T("Bitte einen Bereich angeben (z. B. light, switch, binary_sensor).", "Please enter a domain (e.g. light, switch, binary_sensor)."), ValueField(index, "Domain"));
            case HomeAssistantMode.Count when state.Length == 0:
                throw new BusinessException(T("Bitte den gezählten Zustand angeben (z. B. on).", "Please enter the state that is counted (e.g. on)."), ValueField(index, "CountedState"));
            case HomeAssistantMode.Area when area.Length == 0:
                throw new BusinessException(T("Bitte einen Raum angeben (wie in Home Assistant unter Einstellungen › Bereiche).", "Please enter a room (as in Home Assistant under Settings › Areas)."), ValueField(index, "Area"));
            case HomeAssistantMode.Area when area.Length > 80 || area.Any(char.IsControl):
                throw new BusinessException(T("Das ist kein gültiger Raum.", "That’s not a valid room."), ValueField(index, "Area"));
        }

        return options with
        {
            Entities = options.Mode is HomeAssistantMode.State ? entities.Take(1).ToList() : options.Mode is HomeAssistantMode.Sum ? entities : [],
            Domain = options.Mode == HomeAssistantMode.Count ? domain : "light",
            CountedState = options.Mode == HomeAssistantMode.Count ? state : "on",
            Attribute = options.Mode == HomeAssistantMode.State ? options.Attribute.Trim() : "",
            Area = options.Mode == HomeAssistantMode.Area ? area : "",
        };
    }

    private static UniFiSourceOptions CheckUniFi(UniFiSourceOptions options, int index)
    {
        CheckConnection(options.ConnectionId, ConnectionKind.UniFi, ValueField(index, "Connection"));
        if (!Enum.IsDefined(options.Metric))
        {
            throw new BusinessException(T("Diesen Messwert gibt es nicht.", "This metric doesn’t exist."), ValueField(index, "UniFiMetric"));
        }

        return options;
    }

    private static FritzBoxSourceOptions CheckFritzBox(FritzBoxSourceOptions options, int index)
    {
        CheckConnection(options.ConnectionId, ConnectionKind.FritzBox, ValueField(index, "Connection"));
        if (!Enum.IsDefined(options.Metric))
        {
            throw new BusinessException(T("Diesen Messwert gibt es nicht.", "This metric doesn’t exist."), ValueField(index, "FritzBoxMetric"));
        }

        return options;
    }

    private static WebSourceOptions CheckWeb(WebSourceOptions options, int index)
    {
        var url = options.Url.Trim();
        if (options.ConnectionId != Guid.Empty)
        {
            CheckConnection(options.ConnectionId, ConnectionKind.Web, ValueField(index, "Connection"));
            if (url.Length > 0 && !url.StartsWith('/') && !IsWebAddress(url))
            {
                throw new BusinessException(T("Bitte einen Pfad (/api/status) oder eine volle Adresse angeben.", "Please enter a path (/api/status) or a full address."), ValueField(index, "WebUrl"));
            }
        }
        else if (!IsWebAddress(url))
        {
            throw new BusinessException(T("Das ist keine Web-Adresse (https://…).", "That’s not a web address (https://…)."), ValueField(index, "WebUrl"));
        }

        var path = options.JsonPath.Trim();
        if (path.Length > 0 && !JsonPath.IsValid(path))
        {
            throw new BusinessException(F("„{0}“ ist kein gültiger Pfad (z. B. data.temperature oder items[0].count).", "“{0}” isn’t a valid path (e.g. data.temperature or items[0].count).", path), ValueField(index, "JsonPath"));
        }

        var header = options.ConnectionId == Guid.Empty ? options.HeaderName.Trim() : "";
        if (header.Any(character => character <= ' ' || character is ':' or '(' or ')' or ',' or '"'))
        {
            throw new BusinessException(T("Das ist kein gültiger Header-Name.", "That’s not a valid header name."), ValueField(index, "HeaderName"));
        }

        return options with { Url = url, JsonPath = path, HeaderName = header };
    }

    private static ScriptSourceOptions CheckScript(ScriptSourceOptions options, int index)
    {
        if (!Enum.IsDefined(options.Shell))
        {
            throw new BusinessException(T("Diese Shell gibt es nicht.", "This shell doesn’t exist."), ValueField(index, "Shell"));
        }

        if (options.Code.Trim().Length == 0)
        {
            throw new BusinessException(T("Bitte das Skript angeben.", "Please enter the script."), ValueField(index, "Script"));
        }

        if (options.Code.Length > MaxScriptLength)
        {
            throw new BusinessException(F("Das Skript ist zu lang (höchstens {0} KB).", "The script is too long (at most {0} KB).", MaxScriptLength / 1024), ValueField(index, "Script"));
        }

        if (options.TimeoutSeconds is < 1 or > 600)
        {
            throw new BusinessException(T("Die Laufzeit liegt zwischen 1 und 600 Sekunden.", "The time limit is between 1 and 600 seconds."), ValueField(index, "ScriptTimeout"));
        }

        return options with { Code = ScriptTrust.Normalized(options.Code) };
    }

    private static PingSourceOptions CheckPing(PingSourceOptions options, int index)
    {
        var host = options.Host.Trim();
        if (host.Length == 0 || host.Length > 253 || host.Any(character => char.IsWhiteSpace(character) || character is '/' or '\\'))
        {
            throw new BusinessException(T("Bitte einen Rechnernamen oder eine IP-Adresse angeben (z. B. 1.1.1.1).", "Please enter a computer name or an IP address (e.g. 1.1.1.1)."), ValueField(index, "PingHost"));
        }

        return options with { Host = host };
    }

    private static ClockSourceOptions CheckClock(ClockSourceOptions options, int index)
    {
        var format = options.Format.Trim();
        if (format.Length == 0)
        {
            format = "HH:mm";
        }

        try
        {
            _ = AppClock.Now.ToString(format, WidgetFormat.Culture);
        }
        catch (FormatException)
        {
            throw new BusinessException(T("Das ist kein gültiges Format (z. B. HH:mm oder ddd dd.MM. HH:mm).", "That’s not a valid format (e.g. HH:mm or ddd dd.MM. HH:mm)."), ValueField(index, "ClockFormat"));
        }

        var zone = options.TimeZone.Trim();
        if (zone.Length > 0 && WidgetSources.FindTimeZone(zone) is null)
        {
            throw new BusinessException(F("Die Zeitzone „{0}“ kennt dieses System nicht (z. B. Europe/Berlin, America/New_York).", "This system doesn’t know the time zone “{0}” (e.g. Europe/Berlin, America/New_York).", zone), ValueField(index, "TimeZone"));
        }

        return options with { Format = format, TimeZone = zone };
    }

    private static ValueLook CheckValueLook(ValueLook look, int index)
    {
        if (look.Decimals is < -1 or > 4)
        {
            throw new BusinessException(T("Die Nachkommastellen liegen zwischen 0 und 4.", "The decimals are between 0 and 4."), ValueField(index, "Decimals"));
        }

        if (look.Format.Length > 120 || look.Unit.Length > 16)
        {
            throw new BusinessException(T("Format oder Einheit sind zu lang.", "The format or unit is too long."), ValueField(index, "Format"));
        }

        if (look.MinWidth is < 0 or > 20)
        {
            throw new BusinessException(T("Die Mindestbreite liegt zwischen 0 (automatisch) und 20 Zeichen.", "The minimum width is between 0 (automatic) and 20 characters."), ValueField(index, "MinWidth"));
        }

        if (look.Min is { } min && look.Max is { } max && min >= max)
        {
            throw new BusinessException(T("Das Ende der Skala liegt über ihrem Anfang.", "The end of the scale is above its start."), ValueField(index, "Scale"));
        }

        if (look.WarningAbove is { } warning && look.CriticalAbove is { } critical && (look.LowIsBad ? warning < critical : warning > critical))
        {
            throw new BusinessException(look.LowIsBad ? T("Die Warnschwelle liegt über der kritischen Schwelle.", "The warning threshold is above the critical threshold.") : T("Die Warnschwelle liegt unter der kritischen Schwelle.", "The warning threshold is below the critical threshold."), ValueField(index, "Thresholds"));
        }

        return look with { Icon = look.Icon.Trim(), Format = look.Format.Trim(), Unit = look.Unit.Trim() };
    }

    private static WidgetLook CheckLook(WidgetLook look, IReadOnlyList<WidgetValue> values)
    {
        if (!Enum.IsDefined(look.Visual) || !Enum.IsDefined(look.GraphStyle) || !Enum.IsDefined(look.TextPlacement))
        {
            throw new BusinessException(T("Diese Darstellung gibt es nicht.", "This display doesn’t exist."), "Visual");
        }

        if (look.Label.Length > 40)
        {
            throw new BusinessException(T("Die Beschriftung ist zu lang (höchstens 40 Zeichen).", "The label is too long (at most 40 characters)."), "Label");
        }

        if (look.FontSize is not 0 and (< 8 or > 24))
        {
            throw new BusinessException(T("Die Schriftgröße liegt zwischen 8 und 24 (0: die der Leiste).", "The font size is between 8 and 24 (0: the bar’s)."), "FontSize");
        }

        if (look.ChartWidth is < 16 or > 240 || look.GraphPoints is < 10 or > WidgetEngine.HistoryLength || look.Thickness is < 1 or > 12)
        {
            throw new BusinessException(F("Breite 16–240 Pixel, 10–{0} Messungen, Stärke 1–12 Pixel.", "Width 16–240 pixels, 10–{0} readings, thickness 1–12 pixels.", WidgetEngine.HistoryLength), "Chart");
        }

        if (look.Visual == WidgetVisual.Switch && !values.Any(IsSwitchable))
        {
            throw new BusinessException(T("Ein Schalter braucht einen Wert von Home Assistant mit einer schaltbaren Entität (light., switch., fan., input_boolean. …) – oder das Gästenetz einer FRITZ!Box.", "A switch needs a value of Home Assistant with an entity that switches (light., switch., fan., input_boolean. …) – or the guest network of a FRITZ!Box."), "Visual");
        }

        if (look.Visual == WidgetVisual.Flow && !values.Any(IsEnergy))
        {
            throw new BusinessException(T("Der Energiefluss braucht einen Wert von Home Assistant „Energie-Dashboard“.", "The energy flow needs a Home Assistant value “Energy dashboard”."), "Visual");
        }

        return look with { Icon = look.Icon.Trim(), Label = look.Label.Trim() };
    }

    /// <summary>A value of the energy dashboard of Home Assistant.</summary>
    public static bool IsEnergy(WidgetValue value) => value is { Source: WidgetSource.HomeAssistant, HomeAssistant.Mode: HomeAssistantMode.Energy };

    /// <summary>A value that switches: an entity of Home Assistant (a light, a socket, a fan …) or the guest network of a FRITZ!Box.</summary>
    public static bool IsSwitchable(WidgetValue value) => IsHomeAssistantSwitch(value) || IsFritzBoxGuest(value);

    /// <summary>A value of one entity of Home Assistant that switches (a light, a socket, a fan …).</summary>
    public static bool IsHomeAssistantSwitch(WidgetValue value) =>
        value is { Source: WidgetSource.HomeAssistant, HomeAssistant.Mode: HomeAssistantMode.State } && value.HomeAssistant.Entities.Count > 0
        && HomeAssistantEntities.CanSwitch(value.HomeAssistant.Entities[0].Split('.')[0]);

    /// <summary>A value of the guest network of a FRITZ!Box.</summary>
    public static bool IsFritzBoxGuest(WidgetValue value) => value is { Source: WidgetSource.FritzBox, FritzBox.Metric: FritzBoxMetric.GuestWifi };

    private static WidgetAction CheckAction(WidgetAction action, string field, bool isClick, IReadOnlyList<WidgetValue> values)
    {
        if (!Enum.IsDefined(action.Kind) || !Enum.IsDefined(action.Shell))
        {
            throw new BusinessException(T("Diese Aktion gibt es nicht.", "This action doesn’t exist."), field);
        }

        var target = action.Target.Trim();
        var argument = action.Argument.Trim();
        // the data source of the action, of a Home Assistant value – or the only one there is (a widget of 0.1 called services without a value of
        // its own); the same rule as when the action runs (HomeAssistantOf)
        var hasHomeAssistant = action.ConnectionId != Guid.Empty || values.Any(value => value.Source == WidgetSource.HomeAssistant)
                               || ConnectionService.OfKind(ConnectionKind.HomeAssistant).Count == 1;
        switch (action.Kind)
        {
            case ActionKind.OpenUrl when !IsWebAddress(target):
                throw new BusinessException(T("Bitte eine Web-Adresse für die Aktion angeben (https://…).", "Please enter a web address for the action (https://…)."), field);
            case ActionKind.HomeAssistantService when !IsServiceName(target):
                throw new BusinessException(T("Bitte einen Dienst angeben (z. B. light.toggle oder scene.turn_on).", "Please enter a service (e.g. light.toggle or scene.turn_on)."), field);
            case ActionKind.HomeAssistantService when argument.Length > 0 && argument != "all" && !IsEntityId(argument):
                throw new BusinessException(F("„{0}“ ist keine Entität.", "“{0}” isn’t an entity.", argument), field);
            case ActionKind.ToggleEntity when argument.Length > 0 && !IsEntityId(argument):
                throw new BusinessException(F("„{0}“ ist keine Entität (geschaltet wird eine, z. B. light.kueche).", "“{0}” isn’t an entity (one entity is switched, e.g. light.kitchen).", argument), field);
            case ActionKind.HomeAssistantService or ActionKind.ToggleEntity or ActionKind.HomeAssistantDashboard when !hasHomeAssistant:
                throw new BusinessException(T("Diese Aktion braucht eine Home-Assistant-Datenquelle: einen Wert von Home Assistant, die Datenquelle der Aktion – oder genau eine Home-Assistant-Datenquelle.", "This action needs a Home Assistant data source: a value of Home Assistant, the data source of the action – or exactly one Home Assistant data source."), field);
            case ActionKind.ToggleEntity when argument.Length == 0 && !values.Any(IsHomeAssistantSwitch):
                throw new BusinessException(T("Bitte die Entität angeben, die geschaltet wird (z. B. light.kueche).", "Please enter the entity that is switched (e.g. light.kitchen)."), field);
            case ActionKind.HomeAssistantDashboard when target.Any(char.IsWhiteSpace):
                throw new BusinessException(T("Der Pfad des Dashboards hat keine Leerzeichen (z. B. lovelace/0 oder dashboard-wohnzimmer).", "The path of the dashboard has no spaces (e.g. lovelace/0 or dashboard-living-room)."), field);
            case ActionKind.HomeAssistantDashboard when action.Width is < 240 or > 2000 || action.Height is < 240 or > 1600:
                throw new BusinessException(T("Das Fenster des Dashboards ist 240–2000 Pixel breit und 240–1600 hoch.", "The window of the dashboard is 240–2000 pixels wide and 240–1600 high."), field);
            case ActionKind.RunScript when action.Code.Trim().Length == 0:
                throw new BusinessException(T("Bitte das Skript der Aktion angeben.", "Please enter the script of the action."), field);
            case ActionKind.RunScript when action.Code.Length > MaxScriptLength:
                throw new BusinessException(T("Das Skript der Aktion ist zu lang.", "The script of the action is too long."), field);
            case ActionKind.OpenProgram when target.Length == 0:
                throw new BusinessException(T("Bitte das Programm oder die Datei angeben.", "Please enter the program or the file."), field);
            case ActionKind.None when !isClick:
                throw new BusinessException(T("Eine Schnellaktion braucht eine Art.", "A quick action needs a kind."), field);
            case ActionKind.FritzBoxGuestNetwork when !FritzBoxActions.IsTarget(target):
                throw new BusinessException(T("Das Gästenetz wird umgeschaltet, ein- oder ausgeschaltet (toggle, on, off).", "The guest network is toggled, turned on or turned off (toggle, on, off)."), field);
            case ActionKind.FritzBoxGuestNetwork when action.ConnectionId == Guid.Empty && !values.Any(value => value.Source == WidgetSource.FritzBox)
                                                      && ConnectionService.OfKind(ConnectionKind.FritzBox).Count != 1:
                throw new BusinessException(T("Diese Aktion braucht eine FRITZ!Box: einen Wert der FRITZ!Box, die Datenquelle der Aktion – oder genau eine FRITZ!Box-Datenquelle.", "This action needs a FRITZ!Box: a value of the FRITZ!Box, the data source of the action – or exactly one FRITZ!Box data source."), field);
        }

        var isFritzBox = action.Kind == ActionKind.FritzBoxGuestNetwork;
        var kind = isFritzBox ? ConnectionKind.FritzBox : ConnectionKind.HomeAssistant;
        var source = isFritzBox ? WidgetSource.FritzBox : WidgetSource.HomeAssistant;
        if (action.ConnectionId != Guid.Empty)
        {
            CheckConnection(action.ConnectionId, kind, field);
        }

        var usesConnection = action.Kind is ActionKind.HomeAssistantService or ActionKind.ToggleEntity or ActionKind.HomeAssistantDashboard or ActionKind.FritzBoxGuestNetwork;
        // an action that took the only data source keeps it: it shows as used (no delete under it) and a second data source changes nothing
        var connectionId = action.ConnectionId == Guid.Empty && !values.Any(value => value.Source == source)
                           && ConnectionService.OfKind(kind) is [var only]
            ? only.Id
            : action.ConnectionId;
        return action with
        {
            Label = action.Label.Trim(),
            Icon = action.Icon.Trim(),
            Target = isFritzBox ? target.ToLowerInvariant() is "" ? "toggle" : target.ToLowerInvariant() : target,
            Argument = argument,
            Code = action.Kind == ActionKind.RunScript ? ScriptTrust.Normalized(action.Code) : "",
            ConnectionId = usesConnection ? connectionId : Guid.Empty,
            Width = action.Kind == ActionKind.HomeAssistantDashboard ? action.Width : new WidgetAction().Width,
            Height = action.Kind == ActionKind.HomeAssistantDashboard ? action.Height : new WidgetAction().Height,
        };
    }

    private static void CheckConnection(Guid id, ConnectionKind kind, string field)
    {
        if (id == Guid.Empty)
        {
            throw new BusinessException(kind switch
            {
                ConnectionKind.HomeAssistant => T("Bitte eine Home-Assistant-Datenquelle wählen (oder unter „Datenquellen“ anlegen).", "Please choose a Home Assistant data source (or create one under “Data sources”)."),
                ConnectionKind.UniFi => T("Bitte eine UniFi-Datenquelle wählen (oder unter „Datenquellen“ anlegen).", "Please choose a UniFi data source (or create one under “Data sources”)."),
                ConnectionKind.FritzBox => T("Bitte eine FRITZ!Box-Datenquelle wählen (oder unter „Datenquellen“ anlegen).", "Please choose a FRITZ!Box data source (or create one under “Data sources”)."),
                _ => T("Bitte eine Datenquelle wählen.", "Please choose a data source."),
            }, field);
        }

        if (ConnectionService.Get(id) is not { } connection || connection.Kind != kind)
        {
            throw new BusinessException(T("Diese Datenquelle gibt es nicht mehr.", "This data source no longer exists."), field);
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
        Legacy = false,
        Name = input.Name,
        Description = input.Description,
        IsEnabled = input.IsEnabled,
        Platforms = input.Platforms,
        TemplateId = input.TemplateId,
        Values = input.Values,
        Look = input.Look,
        IntervalSeconds = input.IntervalSeconds,
        Click = input.Click,
        QuickActions = input.QuickActions,
    };

    /// <summary>
    /// What belongs to this computer: the secret header, and the trust of the code written here – new or changed code (the person wrote it in
    /// the form); code the widget had before (<paramref name="before"/>: the stored widget, or the original of a copy) only when it was trusted.
    /// </summary>
    private static void SaveDeviceData(Widget widget, WidgetInput input, Widget? before)
    {
        if (input.WebSecret.Length > 0)
        {
            SecretService.Save(WebSecretKey(widget.Id), input.WebSecret);
        }
        else if (!TokenStore.IsLocked(WebSecretKey(widget.Id))) // Linux: a closed keyring, and the form could not show it
        {
            SecretService.Forget(WebSecretKey(widget.Id));
        }

        ScriptTrust.TrustWrittenHere(widget, before);
    }
}
