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
    private static string[] Filters => [T("Alle", "All"), "Home Assistant", "UniFi", "FRITZ!Box", T("Web-Dienste", "Web services"), T("Ohne Schlüssel auf diesem Computer", "No key on this computer")];
    private static string[] Sorts => [T("Nach Name", "By name"), T("Nach Art", "By kind"), T("Zuletzt geändert", "Last changed")];

    private readonly ListToolbar _toolbar = new(T("Datenquellen suchen", "Search data sources"), Filters, Sorts);
    private readonly DataTable _table;
    private readonly InfoBar _message = new();
    private readonly TextBlock _count = new();
    private readonly Button _newButton = PageLayout.Primary("plus", T("Neue Datenquelle", "New data source"));
    private readonly Button _editButton = PageLayout.Button("edit", T("Bearbeiten", "Edit"));
    private readonly Button _testButton = PageLayout.Button("plug", T("Verbindung testen", "Test connection"));
    private readonly Button _deleteButton = PageLayout.Delete();
    private readonly Control _listView;
    private readonly ConnectionForm _form = new();
    private IReadOnlyList<Connection> _connections = [];

    public ConnectionsPage()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        _table = new DataTable(
        [
            new TableColumn(T("Datenquelle", "Data source"), new GridLength(3, GridUnitType.Star), row => DataTable.TwoLines(((Connection)row).Name, ((Connection)row).Url, Texts.ConnectionIcon(((Connection)row).Kind))),
            new TableColumn(T("Art", "Kind"), new GridLength(150), row => DataTable.Badge(Texts.ConnectionKindName(((Connection)row).Kind))),
            new TableColumn(T("Auf diesem Computer", "On this computer"), new GridLength(200), row => DataTable.Text(SecretText((Connection)row), muted: true)),
            new TableColumn("Widgets", new GridLength(90), row => DataTable.Text(UsedBy((Connection)row).ToString(WidgetFormat.Culture), muted: true)),
            new TableColumn("Cloud", new GridLength(150), row => DataTable.Text(Texts.CloudState(((Connection)row).SyncState), muted: true)),
        ], T("Datenquellen", "Data sources"))
        {
            KeyOf = row => ((Connection)row).Id,
            EmptyText = T("Noch keine Datenquellen. Lege eine für Home Assistant, eine UniFi-Konsole, eine FRITZ!Box oder einen Web-Dienst an – Widgets lesen dann daraus.",
                "No data sources yet. Create one for Home Assistant, a UniFi console, a FRITZ!Box or a web service – widgets then read from it."),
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
        _count.Text = list.Count == _connections.Count
            ? Texts.Count(_connections.Count, "Datenquelle", "data source", "Datenquellen", "data sources")
            : F("{0} von {1} Datenquellen", "{0} of {1} data sources", list.Count, _connections.Count);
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

            _message.Show(F("Teste „{0}“ …", "Testing “{0}” …", connection.Name), InfoSeverity.Info);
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
        return PageLayout.List(T("Datenquellen", "Data sources"),
            T("Home Assistant, UniFi-Konsolen, FRITZ!Boxen und Web-Dienste, aus denen Widgets lesen. Adresse und Einstellungen gehen mit MatCloud auf alle Geräte – Token, Passwörter und Schlüssel nie: die gibst du auf jedem Computer einmal ein.",
                "Home Assistant, UniFi consoles, FRITZ!Boxes and web services that widgets read from. Address and settings go to every device with MatCloud – tokens, passwords and keys never: you enter them once on each computer."),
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

        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(this), T("Datenquelle löschen?", "Delete data source?"),
                F("„{0}“ wird gelöscht – auf allen Geräten der Cloud, mit dem Schlüssel dieses Computers.",
                    "“{0}” will be deleted – on every device of the cloud, with this computer’s key.", connection.Name), T("Löschen", "Delete"), isDestructive: true))
        {
            return;
        }

        try
        {
            ConnectionService.Delete(connection.Id);
            _message.Show(F("Die Datenquelle „{0}“ ist gelöscht.", "The data source “{0}” has been deleted.", connection.Name), InfoSeverity.Success);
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

    private static string SecretText(Connection connection) => !NeedsSecret(connection)
        ? connection.Kind == ConnectionKind.FritzBox
            ? connection.HasSecret ? T("Kennwort gespeichert", "Password saved") : T("ohne Anmeldung (UPnP)", "no sign-in (UPnP)")
            : T("ohne Schlüssel", "no key")
        : connection.HasSecret ? connection.Kind switch
        {
            ConnectionKind.FritzBox => F("Kennwort für {0} gespeichert", "Password for {0} saved", connection.UserName),
            ConnectionKind.HomeAssistant => T("Token gespeichert", "Token saved"),
            ConnectionKind.UniFi when connection.UniFiAuth == UniFiAuth.ApiKey => T("API-Schlüssel gespeichert", "API key saved"),
            ConnectionKind.UniFi => F("Passwort für {0} gespeichert", "Password for {0} saved", connection.UserName),
            _ => T("Schlüssel gespeichert", "Key saved"),
        }
        : T("Schlüssel fehlt hier – bearbeiten", "Key missing here – edit");

    private static int UsedBy(Connection connection) => WidgetService.List().Count(widget => WidgetService.UsesConnection(widget, connection.Id));
}
