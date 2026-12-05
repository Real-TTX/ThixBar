using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MatDesktop;
using ThixBar.Bar;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Dialogs;

namespace ThixBar.Pages;

/// <summary>
/// "Widgets": every widget of the account in the order of the bar – the toolbar above the table (search, filter, sort), the live value of each
/// widget as the bar shows it, the actions below (Neues Widget, Bearbeiten, Nach links, Nach rechts, Duplizieren, Pausieren, Hier ausblenden …
/// Löschen) and the create/update page of one widget (<see cref="WidgetForm"/>). The list follows every change (also from the cloud).
/// </summary>
public sealed class WidgetsPage : UserControl, IBarPage
{
    private static readonly string[] Filters = ["Alle", "Aktiv", "Pausiert", "Hier ausgeblendet", "Dieser Computer", "Home Assistant", "UniFi", "FRITZ!Box", "Web / REST-API", "Skripte"];
    private static readonly string[] Sorts = ["Reihenfolge der Leiste", "Nach Name", "Nach Quelle", "Zuletzt geändert"];

    private readonly ListToolbar _toolbar = new("Widgets suchen", Filters, Sorts);
    private readonly DataTable _table;
    private readonly InfoBar _message = new();
    private readonly TextBlock _count = new();
    private readonly Button _newButton = PageLayout.Primary("plus", "Neues Widget");
    private readonly Button _editButton = PageLayout.Button("edit", "Bearbeiten");
    private readonly Button _leftButton = PageLayout.Button("chevron-left", "Nach links");
    private readonly Button _rightButton = PageLayout.Button("chevron-right", "Nach rechts");
    private readonly Button _duplicateButton = PageLayout.Button("copy", "Duplizieren");
    private readonly Button _pauseButton = PageLayout.Button("pause", "Pausieren");
    private readonly Button _hideButton = PageLayout.Button("eye-off", "Hier ausblenden");
    private readonly Button _deleteButton = PageLayout.Delete();
    private readonly Dictionary<Guid, WidgetChip> _chips = [];
    private readonly Control _listView;
    private readonly WidgetForm _form = new();
    private IReadOnlyList<Widget> _widgets = [];

    public WidgetsPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        _table = new DataTable(
        [
            new TableColumn("Widget", new GridLength(3, GridUnitType.Star), row => DataTable.TwoLines(((Widget)row).Name, Second((Widget)row), IconOf((Widget)row))),
            new TableColumn("In der Leiste", new GridLength(3, GridUnitType.Star), row => ChipOf((Widget)row)),
            new TableColumn("Aktualisiert", new GridLength(100), row => DataTable.Text(Texts.Interval(((Widget)row).IntervalSeconds), muted: true)),
            new TableColumn("Zustand", new GridLength(120), row => StateOf((Widget)row)),
            new TableColumn("Cloud", new GridLength(140), row => DataTable.Text(Texts.CloudState(((Widget)row).SyncState), muted: true)),
        ], "Widgets")
        {
            KeyOf = row => ((Widget)row).Id,
            EmptyText = "Noch keine Widgets. Lege eines mit „Neues Widget“ an – aus einer Vorlage für CPU, Netzwerk, Home Assistant, UniFi, FRITZ!Box, REST-APIs oder Skripte.",
        };
        _table.SelectionChanged += (_, _) => UpdateActions();
        _table.RowActivated += (_, row) => ShowEdit((Widget)row);

        _form.Closed += (_, result) =>
        {
            if (result is not null)
            {
                _message.Show(result.Message, InfoSeverity.Success);
            }
            else
            {
                _message.Hide();
            }

            ShowList();
            if (result?.Select is { } id && _widgets.FirstOrDefault(widget => widget.Id == id) is { } saved)
            {
                _table.SelectedItem = saved;
            }
        };

        _toolbar.Changed += (_, _) => Show();
        _listView = BuildList();
        Content = _listView;
        DataEvents.Changed += (_, change) =>
        {
            if (change.Kind is EntityKind.Widget or EntityKind.Connection)
            {
                Ui.Post(Load);
            }
        };
        WidgetEngine.ReadingChanged += (_, change) => Ui.Post(() => UpdateChip(change.Widget.Id, change.Reading));
        SettingsService.Changed += (_, _) => Ui.Post(() =>
        {
            if (Content == _listView)
            {
                Load();
            }
        });
        Load();
    }

    public DataTable Table => _table;

    public ListToolbar Toolbar => _toolbar;

    public InfoBar Message => _message;

    public WidgetForm Form => _form;

    public Button NewButton => _newButton;

    public Button EditButton => _editButton;

    public Button LeftButton => _leftButton;

    public Button RightButton => _rightButton;

    public Button DuplicateButton => _duplicateButton;

    public Button PauseButton => _pauseButton;

    public Button HideButton => _hideButton;

    public Button DeleteButton => _deleteButton;

    public IReadOnlyList<Widget> Widgets => _widgets;

    public void Refresh()
    {
        if (Content == _listView)
        {
            Load();
        }
    }

    public void ShowList()
    {
        Content = _listView;
        Load();
    }

    /// <summary>The form of a new widget, filled (from a template or empty).</summary>
    public void ShowNew(WidgetInput input)
    {
        Content = _form;
        _form.Load(null, input);
    }

    /// <summary>The form of a widget.</summary>
    public void ShowEdit(Widget widget)
    {
        Content = _form;
        _form.Load(widget, WidgetService.ToInput(widget));
    }

    private void Load()
    {
        _widgets = WidgetService.List();
        Show();
    }

    private void Show()
    {
        var hidden = SettingsService.Get().HiddenWidgets;
        IEnumerable<Widget> shown = _widgets.Where(widget => _toolbar.Matches(widget.Name, widget.Description, Texts.SourceLine(widget)));
        shown = _toolbar.FilterIndex switch
        {
            1 => shown.Where(widget => widget.IsEnabled),
            2 => shown.Where(widget => !widget.IsEnabled),
            3 => shown.Where(widget => hidden.Contains(widget.Id)),
            4 => shown.Where(widget => widget.Values.Any(value => value.Source is WidgetSource.System or WidgetSource.Clock or WidgetSource.Ping)),
            5 => shown.Where(widget => widget.Values.Any(value => value.Source == WidgetSource.HomeAssistant)),
            6 => shown.Where(widget => widget.Values.Any(value => value.Source == WidgetSource.UniFi)),
            7 => shown.Where(widget => widget.Values.Any(value => value.Source == WidgetSource.FritzBox)),
            8 => shown.Where(widget => widget.Values.Any(value => value.Source == WidgetSource.Web)),
            9 => shown.Where(widget => widget.Values.Any(value => value.Source == WidgetSource.Script)),
            _ => shown,
        };
        shown = _toolbar.SortIndex switch
        {
            1 => shown.OrderBy(widget => widget.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => shown.OrderBy(widget => widget.PrimarySource).ThenBy(widget => widget.Name, StringComparer.CurrentCultureIgnoreCase),
            3 => shown.OrderByDescending(widget => widget.UpdateDate),
            _ => shown,
        };
        var list = shown.ToList();
        _chips.Clear();
        _table.Items = list.Cast<object>().ToList();
        _count.Text = list.Count == _widgets.Count ? Texts.Count(_widgets.Count, "Widget", "Widgets") : $"{list.Count} von {_widgets.Count} Widgets";
        UpdateActions();
    }

    private Control BuildList()
    {
        _newButton.Click += (_, _) =>
        {
            if (Ui.WindowOf(this) is MainWindow window)
            {
                window.ShowTemplates();
            }
        };
        _editButton.Click += (_, _) =>
        {
            if (Selected() is { } widget)
            {
                ShowEdit(widget);
            }
        };
        _leftButton.Click += (_, _) => Move(-1);
        _rightButton.Click += (_, _) => Move(1);
        _duplicateButton.Click += (_, _) => Do(widget =>
        {
            var copy = WidgetService.Duplicate(widget.Id);
            Load();
            _table.SelectedItem = _widgets.FirstOrDefault(other => other.Id == copy.Id);
            return $"„{copy.Name}“ ist angelegt.";
        });
        _pauseButton.Click += (_, _) => Do(widget =>
        {
            WidgetService.SetEnabled(widget.Id, !widget.IsEnabled);
            return widget.IsEnabled ? $"„{widget.Name}“ ist pausiert – auf allen Geräten." : $"„{widget.Name}“ ist wieder aktiv.";
        });
        _hideButton.Click += (_, _) => Do(widget =>
        {
            var hide = !WidgetService.IsHiddenHere(widget.Id);
            WidgetService.SetHiddenHere(widget.Id, hide);
            return hide ? $"„{widget.Name}“ ist auf diesem Computer ausgeblendet (die anderen Geräte zeigen es weiter)." : $"„{widget.Name}“ ist hier wieder zu sehen.";
        });
        _deleteButton.Click += async (_, _) => await DeleteAsync();
        var actions = new ActionBar { Children = { _newButton, _editButton, _leftButton, _rightButton, _duplicateButton, _pauseButton, _hideButton, _deleteButton } };
        return PageLayout.List("Widgets",
            "Deine Widgets für die Taskleiste und die Menüleiste – in der Reihenfolge der Leiste. Mit ThixCloud auf allen Geräten; Passwörter und Schlüssel bleiben auf jedem Computer.",
            _toolbar, _message, _table, actions, _count);
    }

    private Widget? Selected() => _table.SelectedItems.Count == 1 ? _table.SelectedItem as Widget : null;

    private void UpdateActions()
    {
        var widget = Selected();
        var locked = AccessPolicy.IsConfigurationLocked;
        _newButton.IsEnabled = !locked;
        _editButton.IsEnabled = widget is not null;
        var index = widget is null ? -1 : WidgetService.List().ToList().FindIndex(other => other.Id == widget.Id);
        _leftButton.IsEnabled = !locked && index > 0;
        _rightButton.IsEnabled = !locked && index >= 0 && index < _widgets.Count - 1;
        _duplicateButton.IsEnabled = !locked && widget is not null;
        _pauseButton.IsEnabled = !locked && widget is not null;
        _pauseButton.Content = new IconLabel { Icon = widget is { IsEnabled: false } ? "play" : "pause", Text = widget is { IsEnabled: false } ? "Aktivieren" : "Pausieren" };
        Avalonia.Automation.AutomationProperties.SetName(_pauseButton, widget is { IsEnabled: false } ? "Aktivieren" : "Pausieren");
        _hideButton.IsEnabled = widget is not null;
        var hidden = widget is not null && WidgetService.IsHiddenHere(widget.Id);
        _hideButton.Content = new IconLabel { Icon = hidden ? "eye" : "eye-off", Text = hidden ? "Hier einblenden" : "Hier ausblenden" };
        Avalonia.Automation.AutomationProperties.SetName(_hideButton, hidden ? "Hier einblenden" : "Hier ausblenden");
        _deleteButton.IsEnabled = !locked && widget is not null;
    }

    private void Move(int delta) => Do(widget =>
    {
        var moved = WidgetService.Move(widget.Id, delta);
        Load();
        _table.SelectedItem = _widgets.FirstOrDefault(other => other.Id == moved.Id);
        return "";
    });

    private void Do(Func<Widget, string> action)
    {
        if (Selected() is not { } widget)
        {
            return;
        }

        try
        {
            var message = action(widget);
            if (message.Length > 0)
            {
                _message.Show(message, InfoSeverity.Success);
            }
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } widget)
        {
            return;
        }

        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), "Widget löschen?", $"„{widget.Name}“ verschwindet aus der Leiste – auf allen Geräten der Cloud.", "Löschen", isDestructive: true))
        {
            return;
        }

        try
        {
            WidgetService.Delete(widget.Id);
            _message.Show($"Das Widget „{widget.Name}“ ist gelöscht.", InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }

        Load();
    }

    private static string IconOf(Widget widget) => widget.Look.Icon.Length > 0 ? widget.Look.Icon : Texts.SourceIcon(widget.PrimarySource);

    private static string Second(Widget widget)
    {
        var line = widget.Description.Length > 0 ? widget.Description : Texts.SourceLine(widget);
        return WidgetService.IsHiddenHere(widget.Id) ? $"{line} · hier ausgeblendet"
            : !WidgetService.IsForThisSystem(widget) ? $"{line} · {Texts.PlatformName(widget.Platforms)}"
            : line;
    }

    /// <summary>The widget as the bar shows it (its reading follows live).</summary>
    private Control ChipOf(Widget widget)
    {
        var chip = new WidgetChip { HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        var settings = SettingsService.Get();
        var reading = WidgetEngine.ReadingOf(widget.Id) ?? (widget.IsEnabled ? null : WidgetFormat.Paused(widget, AppClock.UtcNow));
        chip.Show(widget, reading, WidgetEngine.HistoryOf(widget.Id), settings.Style, Math.Min(13, settings.FontSize));
        _chips[widget.Id] = chip;
        return chip;
    }

    private void UpdateChip(Guid id, WidgetReading reading)
    {
        if (_chips.TryGetValue(id, out var chip) && chip.Widget is { } widget)
        {
            var settings = SettingsService.Get();
            chip.Show(widget, reading, WidgetEngine.HistoryOf(id), settings.Style, Math.Min(13, settings.FontSize));
        }
    }

    private static Control StateOf(Widget widget)
    {
        var reading = WidgetEngine.ReadingOf(widget.Id);
        var status = !widget.IsEnabled ? WidgetStatus.Paused : reading?.Status ?? WidgetStatus.Unknown;
        var untrusted = ScriptTrust.CodeOf(widget).Count > 0 && !ScriptTrust.IsTrusted(widget);
        var text = untrusted ? "Skript nicht erlaubt" : Texts.StatusName(status);
        var token = untrusted ? "--mat-warning" : status switch
        {
            WidgetStatus.Ok => "--mat-success",
            WidgetStatus.Warning => "--mat-warning",
            WidgetStatus.Critical or WidgetStatus.Error => "--mat-danger",
            _ => "--mat-text-muted",
        };
        var row = new MatStateDot { VerticalAlignment = VerticalAlignment.Center, State = MatState.Custom(text, token, MatStateMark.Dot) };
        if (reading is { Error.Length: > 0 } failed)
        {
            ToolTip.SetTip(row, failed.Error);
        }

        return row;
    }
}
