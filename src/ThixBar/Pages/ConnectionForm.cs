using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;
using ThixBar.Dialogs;

namespace ThixBar.Pages;

/// <summary>
/// The create/update page of a data source: tabs Verbindung (kind, name, address, the console's kind and site, the self-signed certificate) |
/// Anmeldung (the user, the way of signing in, the token / password / API key of THIS computer; a FRITZ!Box: an optional user and its password,
/// with the words where the box keeps its users and which right switches the guest network). Only the fields of the kind show. Buttons
/// Speichern, Verbindung testen (before saving), Zurück … Löschen. The secret is never shown again: empty keeps the stored one.
/// </summary>
public sealed class ConnectionForm : UserControl
{
    private readonly TextBlock _title = new();
    private readonly TextBlock _subtitle = new();
    private readonly InfoBar _message = new();
    private readonly TabControl _tabs = new();
    private readonly ComboBox _kind = new() { ItemsSource = Enum.GetValues<ConnectionKind>().Select(Texts.ConnectionKindName).ToList(), MinWidth = 260 };
    private readonly TextBox _name = FormFields.TextBox(T("z. B. Zuhause", "e.g. Home"));
    private readonly TextBox _url = FormFields.TextBox("https://…");
    private readonly TextBlock _fritzHint = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontSize = MatTokens.Type.FsSm, Margin = new Avalonia.Thickness(0, 0, 0, 12) };
    private readonly ComboBox _console = new() { ItemsSource = new[] { T("UniFi-OS-Konsole (UDM, UCG, Cloud Key Gen2+)", "UniFi OS console (UDM, UCG, Cloud Key Gen2+)"), T("Klassische Network-Anwendung (Port 8443)", "Classic Network application (port 8443)") }, MinWidth = 360 };
    private readonly TextBox _site = FormFields.TextBox("default");
    private readonly CheckBox _invalidCertificate = FormFields.Check(T("Selbst signiertes Zertifikat erlauben (üblich bei Konsolen im Heimnetz)", "Allow a self-signed certificate (common for consoles in the home network)"));
    private readonly ComboBox _auth = new() { ItemsSource = new[] { T("Lokales Konto (Benutzer und Passwort)", "Local account (user and password)"), T("API-Schlüssel", "API key") }, MinWidth = 300 };
    private readonly TextBox _userName = FormFields.TextBox(T("ein lokales Konto ohne Zwei-Faktor-Anmeldung", "a local account without two-factor sign-in"));
    private readonly TextBox _headerName = FormFields.TextBox(T("Authorization oder X-API-Key – leer: ohne Schlüssel", "Authorization or X-API-Key – empty: no key"));
    private readonly TextBox _secret = new() { PasswordChar = '●' };
    private readonly CheckBox _forgetSecret = FormFields.Check(T("Gespeicherten Schlüssel auf diesem Computer löschen", "Delete the saved key on this computer"));
    private readonly MatFormField _kindField;
    private readonly MatFormField _consoleField;
    private readonly MatFormField _siteField;
    private readonly MatFormField _authField;
    private readonly MatFormField _userField;
    private readonly MatFormField _headerField;
    private readonly MatFormField _secretField;
    private readonly MatFormField _urlField;
    private readonly Button _saveButton = PageLayout.Primary("save", T("Speichern", "Save"));
    private readonly Button _testButton = PageLayout.Button("plug", T("Verbindung testen", "Test connection"));
    private readonly Button _deleteButton = PageLayout.Delete();
    private Connection? _connection;

    public ConnectionForm()
    {
        this.Use(BackgroundProperty, "Mat.Surface");
        AutomationProperties.SetName(_name, T("Name der Datenquelle", "Name of the data source"));
        AutomationProperties.SetName(_secret, T("Schlüssel", "Key"));
        AutomationProperties.SetName(_url, T("Adresse", "Address"));
        _kindField = FormFields.Field(T("Art", "Kind"), _kind, nameof(ConnectionInput.Kind));
        _consoleField = FormFields.Field(T("Konsole", "Console"), _console, "Console");
        _siteField = FormFields.Field(T("Standort", "Site"), _site, nameof(ConnectionInput.Site), T("Meist „default“ – bei mehreren Standorten der kurze Name aus der Adresse der Network-Anwendung.",
            "Usually “default” – with several sites the short name from the address of the Network application."));
        _authField = FormFields.Field(T("Anmeldung", "Sign-in"), _auth, nameof(ConnectionInput.UniFiAuth));
        _userField = FormFields.Field(T("Benutzer", "User"), _userName, nameof(ConnectionInput.UserName));
        _headerField = FormFields.Field(T("Header für den Schlüssel", "Header for the key"), _headerName, nameof(ConnectionInput.HeaderName));
        _secretField = FormFields.Field(T("Schlüssel", "Key"), _secret, nameof(ConnectionInput.Secret));

        _urlField = FormFields.Field(T("Adresse", "Address"), _url, nameof(ConnectionInput.Url));
        var connection = FormFields.Column(
            _kindField,
            FormFields.Field("Name", _name, nameof(ConnectionInput.Name)),
            _urlField,
            _consoleField,
            _siteField,
            _invalidCertificate);
        _fritzHint.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _fritzHint.Text = T("Ohne Benutzer liest ThixBar nur, was die FRITZ!Box per UPnP verrät: die Geschwindigkeit und die Leitung – wenn unter Heimnetz › Netzwerk › "
                          + "Netzwerkeinstellungen „Statusinformationen über UPnP übertragen“ an ist. Für die Geräte und das Gästenetz einen Benutzer anlegen: FRITZ!Box › System › "
                          + "FRITZ!Box-Benutzer; zum Schalten des Gästenetzes mit dem Recht „FRITZ!Box Einstellungen“. FRITZ!OS 7 und neuer verlangen meist einen Benutzer.",
                          "Without a user ThixBar reads only what the FRITZ!Box tells over UPnP: the speed and the line – if “Transmit status information over UPnP” is on under "
                          + "Home Network › Network › Network Settings. For the devices and the guest network create a user: FRITZ!Box › System › FRITZ!Box Users; "
                          + "to switch the guest network with the right “FRITZ!Box Settings”. FRITZ!OS 7 and later mostly require a user.");
        var signIn = FormFields.Column(_fritzHint, _authField, _userField, _headerField, _secretField, _forgetSecret);
        _tabs.ItemsSource = new[] { PageLayout.Tab(T("Verbindung", "Connection"), connection), PageLayout.Tab(T("Anmeldung", "Sign-in"), signIn) };

        _kind.SelectionChanged += (_, _) =>
        {
            if ((ConnectionKind)Math.Max(0, _kind.SelectedIndex) == ConnectionKind.FritzBox && (_url.Text ?? "").Trim().Length == 0)
            {
                _url.Text = "http://fritz.box";
            }

            ApplyKind();
        };
        _auth.SelectionChanged += (_, _) => ApplyKind();
        _headerName.TextChanged += (_, _) => ApplyKind();
        _saveButton.IsDefault = true;
        _saveButton.Click += (_, _) =>
        {
            if (Save() is { } saved)
            {
                Closed?.Invoke(this, new FormResult(F("Die Datenquelle „{0}“ ist gespeichert.", "The data source “{0}” has been saved.", saved.Name), saved.Id));
            }
        };
        _testButton.Click += async (_, _) => await TestAsync();
        var back = PageLayout.Back();
        back.Click += (_, _) => Closed?.Invoke(this, null);
        _deleteButton.Click += async (_, _) => await DeleteAsync();
        Content = PageLayout.Form(PageLayout.Header(_title, _subtitle), _message, _tabs, new ActionBar { Children = { _saveButton, _testButton, back, _deleteButton } });
    }

    public event EventHandler<FormResult?>? Closed;

    public TabControl Tabs => _tabs;

    public InfoBar Message => _message;

    public ComboBox KindBox => _kind;

    public TextBox NameBox => _name;

    public TextBox UrlBox => _url;

    public TextBox UserNameBox => _userName;

    /// <summary>The words about the users of a FRITZ!Box (only for a FRITZ!Box).</summary>
    public TextBlock FritzBoxHint => _fritzHint;

    public TextBox SecretBox => _secret;

    public Button SaveButton => _saveButton;

    public Button TestButton => _testButton;

    public Button DeleteButton => _deleteButton;

    public void Load(Connection? connection, ConnectionInput input)
    {
        _connection = connection;
        _message.Hide();
        FormErrors.ShowError(this, null, "");
        _kind.SelectedIndex = (int)input.Kind;
        _kindField.IsEnabled = connection is null;
        _name.Text = input.Name;
        _url.Text = input.Url;
        _console.SelectedIndex = input.IsUniFiOs ? 0 : 1;
        _site.Text = input.Site;
        _invalidCertificate.IsChecked = input.AllowInvalidCertificate;
        _auth.SelectedIndex = (int)input.UniFiAuth;
        _userName.Text = input.UserName;
        _headerName.Text = input.HeaderName;
        _secret.Text = "";
        _forgetSecret.IsChecked = false;
        _title.Text = connection is null ? T("Neue Datenquelle", "New data source") : connection.Name;
        _subtitle.Text = connection is null
            ? T("Adresse und Einstellungen gehen mit MatCloud auf alle Geräte – der Schlüssel bleibt auf diesem Computer.",
                "Address and settings go to every device with MatCloud – the key stays on this computer.")
            : $"{Texts.ConnectionKindName(connection.Kind)} · {Texts.CloudState(connection.SyncState)}";
        _deleteButton.IsVisible = connection is not null;
        _saveButton.IsEnabled = _deleteButton.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        _tabs.SelectedIndex = 0;
        ApplyKind();
        Dispatcher.UIThread.Post(() => _name.Focus(), DispatcherPriority.Loaded);
    }

    public ConnectionInput Read() => new()
    {
        Kind = (ConnectionKind)Math.Max(0, _kind.SelectedIndex),
        Name = _name.Text ?? "",
        Url = _url.Text ?? "",
        IsUniFiOs = _console.SelectedIndex != 1,
        Site = _site.Text ?? "",
        AllowInvalidCertificate = _invalidCertificate.IsChecked == true,
        UniFiAuth = (UniFiAuth)Math.Max(0, _auth.SelectedIndex),
        UserName = _userName.Text ?? "",
        HeaderName = _headerName.Text ?? "",
        Secret = _secret.Text ?? "",
        ForgetSecret = _forgetSecret.IsChecked == true,
    };

    public Connection? Save()
    {
        FormErrors.ShowError(this, null, "");
        _message.Hide();
        try
        {
            var input = Read();
            var connection = _connection is null ? ConnectionService.Create(input) : ConnectionService.Update(_connection.Id, input);
            _connection = connection;
            _deleteButton.IsVisible = true;
            return connection;
        }
        catch (BusinessException exception)
        {
            PageLayout.ShowError(this, _tabs, _message, exception);
            return null;
        }
    }

    /// <summary>"Verbindung testen": tries the data source as the form has it, before saving.</summary>
    public async Task TestAsync()
    {
        FormErrors.ShowError(this, null, "");
        _message.Show(T("Teste die Verbindung …", "Testing the connection …"), InfoSeverity.Info);
        _testButton.IsEnabled = false;
        try
        {
            _message.Show(await ConnectionService.TestAsync(Read(), _connection?.Id), InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            _message.Hide();
            PageLayout.ShowError(this, _tabs, _message, exception);
        }
        catch (SourceException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
        finally
        {
            _testButton.IsEnabled = true;
        }
    }

    /// <summary>Only the fields of the kind, with the words that fit it.</summary>
    private void ApplyKind()
    {
        var kind = (ConnectionKind)Math.Max(0, _kind.SelectedIndex);
        var isUniFi = kind == ConnectionKind.UniFi;
        var isFritzBox = kind == ConnectionKind.FritzBox;
        _consoleField.IsVisible = _siteField.IsVisible = _authField.IsVisible = isUniFi;
        _invalidCertificate.IsVisible = !isFritzBox;
        _fritzHint.IsVisible = isFritzBox;
        var apiKey = isUniFi && _auth.SelectedIndex == 1;
        _userField.IsVisible = isUniFi && !apiKey || isFritzBox;
        (_userField.Label, _userField.Hint, _userName.Watermark) = isFritzBox
            ? (T("Benutzer (optional)", "User (optional)"), T("Ein FRITZ!Box-Benutzer mit „Zugang aus dem Heimnetz“ – leer: nur der UPnP-Status.",
                "A FRITZ!Box user with “Access from the home network” – empty: only the UPnP status."), T("z. B. thixbar", "e.g. thixbar"))
            : (T("Benutzer", "User"), null, T("ein lokales Konto ohne Zwei-Faktor-Anmeldung", "a local account without two-factor sign-in"));
        _urlField.Hint = isFritzBox
            ? T("Meist http://fritz.box oder http://192.168.178.1 – ThixBar fragt die Box im Heimnetz auf Port 49000 (UPnP und TR-064).",
                "Usually http://fritz.box or http://192.168.178.1 – ThixBar asks the box in the home network on port 49000 (UPnP and TR-064).")
            : null;
        _headerField.IsVisible = kind == ConnectionKind.Web;
        _secretField.IsVisible = kind != ConnectionKind.Web || (_headerName.Text ?? "").Trim().Length > 0;
        var stored = _connection is { HasSecret: true } && _connection.Kind == kind;
        _forgetSecret.IsVisible = stored;
        (_secretField.Label, _secretField.Hint) = kind switch
        {
            ConnectionKind.HomeAssistant => (T("Langlebiges Zugriffstoken", "Long-lived access token"),
                T("In Home Assistant: Profil › Sicherheit › Langlebige Zugriffstoken › Token erstellen.", "In Home Assistant: Profile › Security › Long-lived access tokens › Create token.")),
            ConnectionKind.UniFi when apiKey => (T("API-Schlüssel", "API key"),
                T("In UniFi Network: Einstellungen › Steuerungsebene › Integrationen › API-Schlüssel erstellen.", "In UniFi Network: Settings › Control Plane › Integrations › Create API Key.")),
            ConnectionKind.UniFi => (T("Passwort", "Password"), T("Am besten ein eigenes lokales Konto nur zum Lesen (Rolle „Nur Ansicht“).", "Best a local account of its own that only reads (role “View Only”).")),
            ConnectionKind.FritzBox => (T("Kennwort", "Password"), T("Das Kennwort des FRITZ!Box-Benutzers – es bleibt auf diesem Computer.", "The password of the FRITZ!Box user – it stays on this computer.")),
            _ => (T("Wert des Headers", "Value of the header"), T("z. B. „Bearer abc…“ für Authorization.", "e.g. “Bearer abc…” for Authorization.")),
        };
        _secret.Watermark = stored ? T("gespeichert – leer lassen, um ihn zu behalten", "saved – leave empty to keep it") : T("bleibt auf diesem Computer", "stays on this computer");
        _url.Watermark = kind switch
        {
            ConnectionKind.HomeAssistant => "http://homeassistant.local:8123",
            ConnectionKind.UniFi => _console.SelectedIndex == 1 ? "https://controller.local:8443" : "https://192.168.1.1",
            ConnectionKind.FritzBox => "http://fritz.box",
            _ => "https://api.example.com",
        };
    }

    private async Task DeleteAsync()
    {
        if (_connection is not { } connection)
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
            Closed?.Invoke(this, new FormResult(F("Die Datenquelle „{0}“ ist gelöscht.", "The data source “{0}” has been deleted.", connection.Name), null));
        }
        catch (BusinessException exception)
        {
            _message.Show(exception.Message, InfoSeverity.Error);
        }
    }
}
