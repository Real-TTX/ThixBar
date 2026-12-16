using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Bar;

/// <summary>
/// One entity of Home Assistant in the window of a widget, with the control that fits it – ONE code base for every entity of every widget: a
/// light (switch, and a slider to dim it), a socket / switch / fan (switch), a thermostat (the temperature in the room, − and + for the one it aims
/// at, its modes), a cover (open, stop, close), a scene / script / button (Ausführen), a media player (back, play / pause, next, volume), a sensor
/// (its value) – and the guest network of a FRITZ!Box (a switch, through FritzBoxActions). What it does goes to Home Assistant (or the box) at once;
/// the row shows the new state straight away, the widget reads again shortly after.
/// </summary>
internal sealed class EntityRow : Border
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly TextBlock _state = new() { FontSize = MatTokens.Type.FsSm, TextTrimming = TextTrimming.CharacterEllipsis };
    private EntityState _entity;
    private readonly List<(string Mode, ToggleButton Button)> _modeButtons = [];
    private Func<Task>? _pending;
    private DateTime _lastTouched;
    private MatIcon? _icon;
    private int _sending;
    private bool _sliderHeld;

    /// <summary>The controls show a change Home Assistant refused (the dimmer was still held): the next reading puts them right.</summary>
    private bool _showsRefused;
    private bool _loading;

    public EntityRow(EntityState entity)
    {
        _entity = entity;
        Padding = new Thickness(0, 6);
        _state.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            if (_pending is { } pending)
            {
                _pending = null;
                await pending();
            }
        };
        Build();
    }

    /// <summary>
    /// The entity as the last reading says it – shown unless the person is at it (a dimmer held or moving, − / + clicked, a change on its way or
    /// just sent). The row changes in place – the switch, the dimmer, the target keep the focus –; only a row whose controls differ (a light that
    /// can dim now, other modes of a thermostat) is built again.
    /// </summary>
    public void Update(EntityState entity)
    {
        if (_pending is not null || _debounce.IsEnabled || _sending > 0 || _sliderHeld || DateTime.UtcNow - _lastTouched < TimeSpan.FromMilliseconds(300)
            || Same(entity, _entity) && !_showsRefused)
        {
            return;
        }

        _showsRefused = false;

        if (!SameControls(entity, _entity))
        {
            _entity = entity;
            Build();
            return;
        }

        _entity = entity;
        _loading = true;
        _state.Text = StateText(entity);
        _icon?.Use(MatIcon.ForegroundProperty, entity.IsOn ? "Mat.AccentText" : "Mat.TextMuted");
        if (Toggle is not null)
        {
            Toggle.IsChecked = entity.IsOn;
        }

        if (Slider is not null && !Slider.IsFocused)
        {
            Slider.Value = entity.Domain == "light" ? entity.IsOn ? entity.Brightness ?? 100 : 0 : entity.Volume ?? 0;
        }

        if (Target is not null)
        {
            Target.Text = TargetText(entity.TargetTemperature);
        }

        foreach (var (mode, button) in _modeButtons)
        {
            button.IsChecked = mode == entity.State;
        }

        _loading = false;
    }

    /// <summary>The same state (the modes of a thermostat by their content, not their list).</summary>
    private static bool Same(EntityState next, EntityState shown) =>
        next with { HvacModes = shown.HvacModes } == shown && next.HvacModes.SequenceEqual(shown.HvacModes);

    /// <summary>The same controls: what decides which controls a row has (and the play / pause button of a player).</summary>
    private static bool SameControls(EntityState next, EntityState shown) =>
        next.Domain == shown.Domain && next.IsAvailable == shown.IsAvailable && next.CanDim == shown.CanDim
        && (next.Volume is null) == (shown.Volume is null) && next.HvacModes.SequenceEqual(shown.HvacModes)
        && (next.Domain != "media_player" || (next.State == "playing") == (shown.State == "playing"));

    /// <summary>Home Assistant was asked to do something (the window reads the widget again); a failure in words.</summary>
    public event EventHandler<string?>? Acted;

    public EntityState Entity => _entity;

    /// <summary>The switch of a light, socket, fan … (tests).</summary>
    public ToggleSwitch? Toggle { get; private set; }

    /// <summary>The dimmer of a light, the volume of a player (tests).</summary>
    public Slider? Slider { get; private set; }

    /// <summary>The target temperature of a thermostat as shown (tests).</summary>
    public TextBlock? Target { get; private set; }

    public IReadOnlyList<Button> Buttons { get; private set; } = [];

    /// <summary>Sends what waits for the pause after the last change (a dimmer that moves, − / + clicked in a row) at once – tests.</summary>
    internal async Task FlushAsync()
    {
        _debounce.Stop();
        if (_pending is { } pending)
        {
            _pending = null;
            await pending();
        }
    }

    private void Build()
    {
        _loading = true;
        var entity = _entity;
        var icon = new MatIcon { Icon = HomeAssistantEntities.IconOf(entity.EntityId), Size = 18, VerticalAlignment = VerticalAlignment.Center };
        icon.Use(MatIcon.ForegroundProperty, entity.IsOn ? "Mat.AccentText" : "Mat.TextMuted");
        _icon = icon;
        _modeButtons.Clear();
        Toggle = null;
        Slider = null;
        Target = null;
        var name = new TextBlock { Text = entity.Name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        _state.Text = StateText(entity);
        // the state line is the row's own: a second build takes it from the first one's panel
        (_state.Parent as Panel)?.Children.Remove(_state);
        var titles = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { name, _state } };
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        head.Children.Add(icon);
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        var control = ControlFor(entity);
        if (control is not null)
        {
            Grid.SetColumn(control, 2);
            control.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(control);
        }

        var body = new StackPanel { Spacing = 4, Children = { head } };
        if (BelowFor(entity) is { } below)
        {
            below.Margin = new Thickness(28, 0, 0, 0);
            body.Children.Add(below);
        }

        Child = body;
        AutomationProperties.SetName(this, entity.Name);
        _loading = false;
    }

    /// <summary>The control at the right: a switch, − / + of a thermostat, the buttons of a cover, Ausführen.</summary>
    private Control? ControlFor(EntityState entity)
    {
        if (!entity.IsAvailable)
        {
            return null;
        }

        switch (entity.Domain)
        {
            case "climate":
                var minus = IconButton("minus", T("Kälter", "Cooler"));
                var plus = IconButton("plus", T("Wärmer", "Warmer"));
                Target = new TextBlock { Text = TargetText(entity.TargetTemperature), FontSize = MatTokens.Type.FsLg, FontWeight = FontWeight.SemiBold, MinWidth = 64, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                minus.Click += (_, _) => StepTemperature(-1);
                plus.Click += (_, _) => StepTemperature(1);
                Buttons = [minus, plus];
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { minus, Target, plus } };
            case "cover":
                var open = IconButton("chevron-up", T("Öffnen", "Open"));
                var stop = IconButton("stop", T("Anhalten", "Stop"));
                var close = IconButton("chevron-down", T("Schließen", "Close"));
                open.Click += (_, _) => Act(() => HomeAssistantEntities.CoverAsync(_entity, "open"), _entity with { State = "opening" });
                stop.Click += (_, _) => Act(() => HomeAssistantEntities.CoverAsync(_entity, "stop"), null);
                close.Click += (_, _) => Act(() => HomeAssistantEntities.CoverAsync(_entity, "close"), _entity with { State = "closing" });
                Buttons = [open, stop, close];
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { open, stop, close } };
            case "media_player":
                var back = IconButton("chevron-left", T("Zurück", "Back"));
                var play = IconButton(entity.State == "playing" ? "pause" : "play", entity.State == "playing" ? "Pause" : T("Abspielen", "Play"));
                var next = IconButton("chevron-right", T("Weiter", "Next"));
                back.Click += (_, _) => Act(() => HomeAssistantEntities.MediaAsync(_entity, "previous"), null);
                play.Click += (_, _) => Act(() => HomeAssistantEntities.MediaAsync(_entity, "play_pause"), _entity with { State = _entity.State == "playing" ? "paused" : "playing" });
                next.Click += (_, _) => Act(() => HomeAssistantEntities.MediaAsync(_entity, "next"), null);
                Buttons = [back, play, next];
                return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { back, play, next } };
            case "fritzbox":
                Toggle = new ToggleSwitch { IsChecked = entity.IsOn, OnContent = "", OffContent = "", MinWidth = 0 };
                AutomationProperties.SetName(Toggle, F("{0} schalten", "Switch {0}", entity.Name));
                Toggle.IsCheckedChanged += (_, _) =>
                {
                    if (!_loading)
                    {
                        var on = Toggle.IsChecked == true;
                        Act(() => FritzBoxActions.SetGuestNetworkAsync(_entity.ConnectionId, on), _entity with { State = on ? "on" : "off" }, rebuild: false);
                    }
                };
                return Toggle;
            case var domain when HomeAssistantEntities.CanRun(domain):
                var run = PageLayout.Button("play", T("Ausführen", "Run"));
                run.Click += (_, _) => Act(() => HomeAssistantEntities.RunAsync(_entity), null);
                Buttons = [run];
                return run;
            case var domain when HomeAssistantEntities.CanSwitch(domain):
                Toggle = new ToggleSwitch { IsChecked = entity.IsOn, OnContent = "", OffContent = "", MinWidth = 0 };
                AutomationProperties.SetName(Toggle, F("{0} schalten", "Switch {0}", entity.Name));
                Toggle.IsCheckedChanged += (_, _) =>
                {
                    if (!_loading)
                    {
                        var on = Toggle.IsChecked == true;
                        Act(() => domain == "lock" ? HomeAssistantEntities.ToggleAsync(_entity) : HomeAssistantEntities.SetOnAsync(_entity, on),
                            _entity with { State = domain == "lock" ? on ? "unlocked" : "locked" : on ? "on" : "off" }, rebuild: false);
                    }
                };
                return Toggle;
            default:
                return null;
        }
    }

    /// <summary>What goes under the name: the dimmer of a light, the modes of a thermostat, the volume of a player.</summary>
    private Control? BelowFor(EntityState entity)
    {
        if (!entity.IsAvailable)
        {
            return null;
        }

        switch (entity.Domain)
        {
            case "light" when entity.CanDim:
                Slider = HeldSlider(new Slider { Minimum = 0, Maximum = 100, Value = entity.IsOn ? entity.Brightness ?? 100 : 0, SmallChange = 1, LargeChange = 10 });
                AutomationProperties.SetName(Slider, F("{0} dimmen", "Dim {0}", entity.Name));
                Slider.ValueChanged += (_, e) =>
                {
                    if (_loading)
                    {
                        return;
                    }

                    var percent = Math.Round(e.NewValue);
                    _state.Text = percent <= 0 ? T("aus", "off") : F("an · {0:0} %", "on · {0:0} %", percent);
                    Later(() => Send(() => HomeAssistantEntities.SetBrightnessAsync(_entity, percent), _entity with { State = percent > 0 ? "on" : "off", Brightness = percent }));
                };
                return Slider;
            case "media_player" when entity.Volume is not null:
                Slider = HeldSlider(new Slider { Minimum = 0, Maximum = 100, Value = entity.Volume ?? 0, SmallChange = 2, LargeChange = 10 });
                AutomationProperties.SetName(Slider, F("{0} Lautstärke", "{0} volume", entity.Name));
                Slider.ValueChanged += (_, e) =>
                {
                    if (!_loading)
                    {
                        var percent = Math.Round(e.NewValue);
                        Later(() => Send(() => HomeAssistantEntities.SetVolumeAsync(_entity, percent), _entity with { Volume = percent }));
                    }
                };
                return Slider;
            case "climate" when entity.HvacModes.Count > 1:
                var modes = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var mode in entity.HvacModes)
                {
                    var button = new ToggleButton { Content = ModeName(mode), IsChecked = mode == entity.State, Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(10, 3) };
                    AutomationProperties.SetName(button, ModeName(mode));
                    button.Click += (_, _) => Act(() => HomeAssistantEntities.SetHvacModeAsync(_entity, mode), _entity with { State = mode });
                    modes.Children.Add(button);
                    _modeButtons.Add((mode, button));
                }

                return modes;
            default:
                return null;
        }
    }

    private void StepTemperature(int direction)
    {
        var step = _entity.TemperatureStep > 0 ? _entity.TemperatureStep : 0.5;
        var target = Math.Clamp((_entity.TargetTemperature ?? _entity.CurrentTemperature ?? 20) + direction * step, _entity.MinTemperature, _entity.MaxTemperature);
        _entity = _entity with { TargetTemperature = target };
        if (Target is not null)
        {
            Target.Text = TargetText(target);
        }

        // several clicks in a row send the last value once
        Later(() => Send(() => HomeAssistantEntities.SetTemperatureAsync(_entity, target), _entity with { TargetTemperature = target }));
    }

    private void Later(Func<Task> send)
    {
        _lastTouched = DateTime.UtcNow;
        _pending = send;
        _debounce.Stop();
        _debounce.Start();
    }

    private void Act(Func<Task> call, EntityState? expected, bool rebuild = true) => _ = Send(call, expected, rebuild);

    /// <summary>A slider whose thumb is held: no reading moves it then.</summary>
    private Slider HeldSlider(Slider slider)
    {
        slider.AddHandler(PointerPressedEvent, (_, _) => _sliderHeld = true, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        slider.AddHandler(PointerReleasedEvent, (_, _) => Released(), Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        slider.AddHandler(PointerCaptureLostEvent, (_, _) => Released(), Avalonia.Interactivity.RoutingStrategies.Direct | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        return slider;
    }

    /// <summary>The thumb is let go: a change refused meanwhile shows what Home Assistant last reported.</summary>
    private void Released()
    {
        _sliderHeld = false;
        if (_showsRefused && _pending is null && !_debounce.IsEnabled && _sending == 0)
        {
            _showsRefused = false;
            Build();
        }
    }

    private async Task Send(Func<Task> call, EntityState? expected, bool rebuild = false)
    {
        _sending++;
        _lastTouched = DateTime.UtcNow;
        try
        {
            await call();
            if (expected is not null)
            {
                _entity = expected;
                _state.Text = StateText(expected);
                if (rebuild)
                {
                    Build();
                }
            }

            Acted?.Invoke(this, null);
        }
        catch (BusinessException exception)
        {
            // Home Assistant did not do it: the row shows again what it last reported (unless the person is already at the next change)
            if (_pending is null && !_debounce.IsEnabled && !_sliderHeld)
            {
                Build();
            }
            else
            {
                _showsRefused = true;
            }

            Acted?.Invoke(this, exception.Message);
        }
        finally
        {
            _sending--;
            _lastTouched = DateTime.UtcNow;
        }
    }

    private static Button IconButton(string icon, string name)
    {
        var button = new Button { Content = new MatIcon { Icon = icon, Size = 16 }, Padding = new Thickness(7), MinWidth = 0 };
        ToolTip.SetTip(button, name);
        return PageLayout.Named(button, name);
    }

    private static string TargetText(double? celsius) => celsius is { } value ? $"{WidgetFormat.Number(value, 1)} °C" : "–";

    /// <summary>The line under the name: "an · 60 %", "21,5 °C · heizt", "offen · 80 %", "48 %".</summary>
    internal static string StateText(EntityState entity)
    {
        if (!entity.IsAvailable)
        {
            return T("nicht verfügbar", "unavailable");
        }

        return entity.Domain switch
        {
            "light" when entity.IsOn && entity.CanDim && entity.Brightness is { } level => F("an · {0:0} %", "on · {0:0} %", level),
            "climate" => $"{(entity.CurrentTemperature is { } current ? $"{WidgetFormat.Number(current, 1)} °C · " : "")}{WidgetSources.StateWord(entity.State)}",
            "cover" when entity.Position is { } position => $"{WidgetSources.StateWord(entity.State)} · {position:0} %",
            "scene" or "script" or "button" or "input_button" => T("ausführen", "run"),
            _ => $"{WidgetSources.StateWord(entity.State)} {entity.Unit}".Trim(),
        };
    }

    private static string ModeName(string mode) => mode switch
    {
        "off" => T("Aus", "Off"),
        "heat" => T("Heizen", "Heat"),
        "cool" => T("Kühlen", "Cool"),
        "heat_cool" => T("Heizen / Kühlen", "Heat / cool"),
        "auto" => T("Automatisch", "Auto"),
        "dry" => T("Entfeuchten", "Dry"),
        "fan_only" => T("Lüften", "Fan only"),
        _ => mode,
    };
}
