using Avalonia;
using Avalonia.Controls;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Dialogs;

namespace ThixBar.Pages;

/// <summary>
/// "Datenquellen": the Home Assistants, UniFi consoles and web services the widgets read from – the toolbar above the table (search, filter,
/// sort), the actions below (Neue Datenquelle, Bearbeiten, Testen … Löschen) and the create/update page of one (<see cref="ConnectionForm"/>).
/// A data source whose secret is not on this computer says so: the token or password is entered once per computer.
/// </summary>
public sealed class ConnectionsPage : UserControl, IBarPage
{
    private static readonly string[] Filters = ["Alle", "Home Assistant", "UniFi", "FRITZ!Box", "Web-Dienste", "Ohne Schlüssel auf diesem Computer"];
    private static readonly string[] Sorts = ["Nach Name", "Nach Art", "Zuletzt geändert"];

    private readonly ListToolbar _toolbar = new("Datenquellen suchen", Filters, Sorts);
    private readonly DataTable _table;
    private readonly InfoBar _message = new();
    private readonly TextBlock _count = new();
    private readonly Button _newButton = PageLayout.Primary("plus", "Neue Datenquelle");
    private readonly Button _editButton = PageLayout.Button("edit", "Bearbeiten");
    private readonly Button _testButton = PageLayout.Button("plug", "Verbindung testen");
    private readonly Button _deleteButton = PageLayout.Delete();
    private readonly Control _listView;
    private readonly ConnectionForm _form = new();
    private IReadOnlyList<Connection> _connections = [];

    public ConnectionsPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        _table = new DataTable(
        [
            new TableColumn("Datenquelle", new GridLength(3, GridUnitType.Star), row => DataTable.TwoLines(((Connection)row).Name, ((Connection)row).Url, Texts.ConnectionIcon(((Connection)row).Kind))),
            new TableColumn("Art", new GridLength(150), row => DataTable.Badge(Texts.ConnectionKindName(((Connection)row).Kind))),
            new TableColumn("Auf diesem Computer", new GridLength(200), row => DataTable.Text(SecretText((Connection)row), muted: true)),
            new TableColumn("Widgets", new GridLength(90), row => DataTable.Text(UsedBy((Connection)row).ToString(WidgetFormat.German), muted: true)),
            new TableColumn("Cloud", new GridLength(150), row => DataTable.Text(Texts.CloudState(((Connection)row).SyncState), muted: true)),
        ], "Datenquellen")
        {
            KeyOf = row => ((Connection)row).Id,
            EmptyText = "Noch keine Datenquellen. Lege eine für Home Assistant, eine UniFi-Konsole, eine FRITZ!Box oder einen Web-Dienst an – Widgets lesen dann daraus.",
        };
        _table.SelectionChanged += (_, _) => UpdateActions();
        _table.RowActivated += (_, row) => ShowEdit((Connection)row);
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
            if (result?.Select is { } id && _connections.FirstOrDefault(connection => connection.Id == id) is { } saved)
            {
                _table.SelectedItem = saved;
            }
        };
        _toolbar.Changed += (_, _) => Show();
        _listView = BuildList();
        Content = _listView;
        DataEvents.Changed += (_, change) =>
        {
            if (change.Kind is EntityKind.Connection or EntityKind.Widget)
            {
                Ui.Post(Load);
            }
        };
        Load();
    }

    public DataTable Table => _table;

    public InfoBar Message => _message;

    public ConnectionForm Form => _form;

    public Button NewButton => _newButton;

    public Button EditButton => _editButton;

    public Button TestButton => _testButton;

    public Button DeleteButton => _deleteButton;

    public IReadOnlyList<Connection> Connections => _connections;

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

    public void ShowNew(ConnectionKind kind)
    {
        Content = _form;
        _form.Load(null, new ConnectionInput
        {
            Kind = kind,
            Url = kind switch { ConnectionKind.HomeAssistant => "http://homeassistant.local:8123", ConnectionKind.FritzBox => "http://fritz.box", _ => "" },
        });
    }

    public void ShowEdit(Connection connection)
    {
        Content = _form;
        _form.Load(connection, ConnectionService.ToInput(connection));
    }

    private void Load()
    {
        _connections = ConnectionService.List();
        Show();
    }

    private void Show()
    {
        IEnumerable<Connection> shown = _connections.Where(connection => _toolbar.Matches(connection.Name, connection.Url, Texts.ConnectionKindName(connection.Kind)));
        shown = _toolbar.FilterIndex switch
        {
            1 => shown.Where(connection => connection.Kind == ConnectionKind.HomeAssistant),
            2 => shown.Where(connection => connection.Kind == ConnectionKind.UniFi),
            3 => shown.Where(connection => connection.Kind == ConnectionKind.FritzBox),
            4 => shown.Where(connection => connection.Kind == ConnectionKind.Web),
            5 => shown.Where(connection => NeedsSecret(connection) && !connection.HasSecret),
            _ => shown,
        };
        shown = _toolbar.SortIndex switch
        {
            1 => shown.OrderBy(connection => connection.Kind).ThenBy(connection => connection.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => shown.OrderByDescending(connection => connection.UpdateDate),
            _ => shown.OrderBy(connection => connection.Name, StringComparer.CurrentCultureIgnoreCase),
        };
        var list = shown.ToList();
        _table.Items = list.Cast<object>().ToList();
        _count.Text = list.Count == _connections.Count ? Texts.Count(_connections.Count, "Datenquelle", "Datenquellen") : $"{list.Count} von {_connections.Count} Datenquellen";
        UpdateActions();
    }

    private Control BuildList()
    {
        _newButton.Click += (_, _) => ShowNew(ConnectionKind.HomeAssistant);
        _editButton.Click += (_, _) =>
        {
            if (Selected() is { } connection)
            {
                ShowEdit(connection);
            }
        };
        _testButton.Click += async (_, _) =>
        {
            if (Selected() is not { } connection)
            {
                return;
            }

            _message.Show($"Teste „{connection.Name}“ …", InfoSeverity.Info);
            try
            {
                _message.Show(await ConnectionService.TestAsync(ConnectionService.ToInput(connection), connection.Id), InfoSeverity.Success);
            }
            catch (Exception exception) when (exception is BusinessException or SourceException)
            {
                _message.Show(exception.Message, InfoSeverity.Error);
            }
        };
        _deleteButton.Click += async (_, _) => await DeleteAsync();
        return PageLayout.List("Datenquellen",
            "Home Assistant, UniFi-Konsolen, FRITZ!Boxen und Web-Dienste, aus denen Widgets lesen. Adresse und Einstellungen gehen mit ThixCloud auf alle Geräte – Token, Passwörter und Schlüssel nie: die gibst du auf jedem Computer einmal ein.",
            _toolbar, _message, _table, new ActionBar { Children = { _newButton, _editButton, _testButton, _deleteButton } }, _count);
    }

    private Connection? Selected() => _table.SelectedItems.Count == 1 ? _table.SelectedItem as Connection : null;

    private void UpdateActions()
    {
        var one = Selected() is not null;
        var locked = AccessPolicy.IsConfigurationLocked;
        _newButton.IsEnabled = !locked;
        _editButton.IsEnabled = one;
        _testButton.IsEnabled = one && !AccessPolicy.IsNetworkDisabled;
        _deleteButton.IsEnabled = one && !locked;
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } connection)
        {
            return;
        }

        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), "Datenquelle löschen?",
                $"„{connection.Name}“ wird gelöscht – auf allen Geräten der Cloud, mit dem Schlüssel dieses Computers.", "Löschen", isDestructive: true))
        {
            return;
        }

        try
        {
            ConnectionService.Delete(connection.Id);
            _message.Show($"Die Datenquelle „{connection.Name}“ ist gelöscht.", InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }

        Load();
    }

    private static bool NeedsSecret(Connection connection) => connection.Kind switch
    {
        ConnectionKind.Web => connection.HeaderName.Length > 0,
        ConnectionKind.FritzBox => connection.UserName.Length > 0,
        _ => true,
    };

    private static string SecretText(Connection connection) => !NeedsSecret(connection) ? connection.Kind == ConnectionKind.FritzBox ? connection.HasSecret ? "Kennwort gespeichert" : "ohne Anmeldung (UPnP)" : "ohne Schlüssel"
        : connection.HasSecret ? connection.Kind switch
        {
            ConnectionKind.FritzBox => $"Kennwort für {connection.UserName} gespeichert",
            ConnectionKind.HomeAssistant => "Token gespeichert",
            ConnectionKind.UniFi when connection.UniFiAuth == UniFiAuth.ApiKey => "API-Schlüssel gespeichert",
            ConnectionKind.UniFi => $"Passwort für {connection.UserName} gespeichert",
            _ => "Schlüssel gespeichert",
        }
        : "Schlüssel fehlt hier – bearbeiten";

    private static int UsedBy(Connection connection) => WidgetService.List().Count(widget => WidgetService.UsesConnection(widget, connection.Id));
}
