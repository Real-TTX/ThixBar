using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The data sources ("Datenquellen"): a Home Assistant, a UniFi console, a FRITZ!Box or a web service that widgets read from – list, create, change, delete,
/// test. Synced through the cloud; the token, password or API key stays on this device (SecretService) and is entered once per computer.
/// </summary>
public static class ConnectionService
{
    public const int MaxNameLength = 60;

    public static IReadOnlyList<Connection> List() => BarStore.Load<Connection>().Select(WithDeviceData).ToList();

    public static IReadOnlyList<Connection> OfKind(ConnectionKind kind) => List().Where(connection => connection.Kind == kind).ToList();

    public static Connection? Get(Guid id) => BarStore.Find<Connection>(id) is { } connection ? WithDeviceData(connection) : null;

    public static Connection Create(ConnectionInput input)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var checkedInput = Validate(input, null);
        var now = AppClock.Stamp();
        var connection = Apply(new Connection { CreateDate = now }, checkedInput) with { UpdateDate = now };
        BarStore.Save(connection);
        SaveSecret(connection.Id, checkedInput);
        DataEvents.Raise(EntityKind.Connection, connection.Id);
        return Get(connection.Id)!;
    }

    public static Connection Update(Guid id, ConnectionInput input)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var existing = BarStore.Find<Connection>(id) ?? throw new BusinessException(T("Diese Datenquelle gibt es nicht mehr.", "This data source no longer exists."));
        var checkedInput = Validate(input, id);
        var connection = Apply(existing, checkedInput) with { UpdateDate = AppClock.Stamp() };
        BarStore.Save(connection);
        SaveSecret(id, checkedInput);
        UniFiSession.Forget(id);
        FritzBoxSession.Forget(id);
        EnergyDashboard.Forget(id);
        DataEvents.Raise(EntityKind.Connection, id);
        return Get(id)!;
    }

    /// <summary>Deletes a data source; refused while widgets read from it (they would show an error everywhere).</summary>
    public static void Delete(Guid id)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var connection = BarStore.Find<Connection>(id) ?? throw new BusinessException(T("Diese Datenquelle gibt es nicht mehr.", "This data source no longer exists."));
        var users = WidgetService.List().Where(widget => WidgetService.UsesConnection(widget, id)).ToList();
        if (users.Count > 0)
        {
            var names = string.Join(", ", users.Take(3).Select(widget => T($"„{widget.Name}“", $"“{widget.Name}”")));
            throw new BusinessException(users.Count == 1
                ? F("„{0}“ wird noch von dem Widget {1} genutzt. Lösche oder ändere es zuerst.", "“{0}” is still used by the widget {1}. Delete or change it first.", connection.Name, names)
                : F("„{0}“ wird noch von {1} Widgets: {2} genutzt. Lösche oder ändere sie zuerst.", "“{0}” is still used by {1} widgets: {2}. Delete or change them first.", connection.Name, users.Count, names));
        }

        BarStore.Delete(EntityKind.Connection, id, AppClock.Stamp(), keepTombstone: true);
        ForgetDeviceData(id);
        DataEvents.Raise(EntityKind.Connection, id);
    }

    /// <summary>The input of the form for a data source (the secret is never shown: empty keeps it).</summary>
    public static ConnectionInput ToInput(Connection connection) => new()
    {
        Name = connection.Name,
        Kind = connection.Kind,
        Url = connection.Url,
        UserName = connection.UserName,
        Site = connection.Site,
        UniFiAuth = connection.UniFiAuth,
        IsUniFiOs = connection.IsUniFiOs,
        HeaderName = connection.HeaderName,
        AllowInvalidCertificate = connection.AllowInvalidCertificate,
    };

    /// <summary>
    /// Tries the data source as the form has it (before saving): signs in and reads something small. Returns what it found ("Home Assistant
    /// 2026.11.2 · 214 Entitäten"); a failure is a BusinessException with the reason.
    /// </summary>
    public static async Task<string> TestAsync(ConnectionInput input, Guid? id, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureNetworkAllowed();
        var checkedInput = Validate(input, id);
        var secret = checkedInput.Secret.Length > 0 ? checkedInput.Secret : id is { } known && !checkedInput.ForgetSecret ? SecretOf(known) : "";
        var connection = Apply(new Connection { Id = id ?? Guid.NewGuid() }, checkedInput);
        try
        {
            return connection.Kind switch
            {
                ConnectionKind.HomeAssistant => await HomeAssistantClient.TestAsync(connection, secret, cancellationToken),
                ConnectionKind.UniFi => await UniFiClient.TestAsync(connection, secret, cancellationToken),
                ConnectionKind.FritzBox => await FritzBoxClient.TestAsync(connection, secret, cancellationToken),
                _ => await WebClient.TestAsync(connection, secret, cancellationToken),
            };
        }
        finally
        {
            if (id is null)
            {
                UniFiSession.Forget(connection.Id);
                EnergyDashboard.Forget(connection.Id);
            }

            // a test of changed settings must not leave its session (challenge, guest network) to the saved data source
            FritzBoxSession.Forget(connection.Id);
        }
    }

    /// <summary>The secret of a data source on this device ("" when none).</summary>
    internal static string SecretOf(Guid id) => SecretService.Read(SecretKey(id)) ?? "";

    /// <summary>The device data of a data source go (it was deleted here or in the cloud).</summary>
    internal static void ForgetDeviceData(Guid id)
    {
        SecretService.Forget(SecretKey(id));
        UniFiSession.Forget(id);
        FritzBoxSession.Forget(id);
        EnergyDashboard.Forget(id);
    }

    internal static string SecretKey(Guid id) => $"connection:{id:D}:secret";

    private static ConnectionInput Validate(ConnectionInput input, Guid? id)
    {
        var name = input.Name.Trim();
        if (name.Length == 0)
        {
            throw new BusinessException(T("Bitte einen Namen für die Datenquelle angeben.", "Please enter a name for the data source."), nameof(ConnectionInput.Name));
        }

        if (name.Length > MaxNameLength)
        {
            throw new BusinessException(F("Der Name ist zu lang (höchstens {0} Zeichen).", "The name is too long (at most {0} characters).", MaxNameLength), nameof(ConnectionInput.Name));
        }

        if (List().Any(other => other.Id != id && string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new BusinessException(F("Eine Datenquelle „{0}“ gibt es schon.", "A data source “{0}” already exists.", name), nameof(ConnectionInput.Name));
        }

        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.UniFiAuth))
        {
            throw new BusinessException(T("Diese Art von Datenquelle gibt es nicht.", "This kind of data source doesn’t exist."), nameof(ConnectionInput.Kind));
        }

        var url = input.Url.Trim().TrimEnd('/');
        if (!(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"))
        {
            throw new BusinessException(T("Das ist keine Web-Adresse (https://…).", "That’s not a web address (https://…)."), nameof(ConnectionInput.Url));
        }

        var userName = input.UserName.Trim();
        var site = input.Site.Trim();
        var header = input.HeaderName.Trim();
        var needsSecret = input.Kind switch
        {
            ConnectionKind.HomeAssistant => true,
            ConnectionKind.UniFi => true,
            ConnectionKind.FritzBox => userName.Length > 0,
            _ => header.Length > 0,
        };
        if (input.Kind == ConnectionKind.UniFi)
        {
            if (input.UniFiAuth == UniFiAuth.Password && userName.Length == 0)
            {
                throw new BusinessException(T("Bitte den Benutzer eines lokalen Kontos der Konsole angeben.", "Please enter the user of a local account of the console."), nameof(ConnectionInput.UserName));
            }

            if (site.Length == 0)
            {
                site = "default";
            }

            if (site.Any(character => !(char.IsLetterOrDigit(character) || character is '-' or '_')))
            {
                throw new BusinessException(T("Der Standort ist ein kurzer Name aus Buchstaben und Ziffern (meist „default“).", "The site is a short name of letters and digits (usually “default”)."), nameof(ConnectionInput.Site));
            }
        }

        if (header.Length > 0 && header.Any(character => character <= ' ' || character is ':' or '(' or ')' or ',' or '"'))
        {
            throw new BusinessException(T("Das ist kein gültiger Header-Name (z. B. „Authorization“ oder „X-API-Key“).", "That’s not a valid header name (e.g. “Authorization” or “X-API-Key”)."), nameof(ConnectionInput.HeaderName));
        }

        var hasStoredSecret = id is { } existing && SecretService.Has(SecretKey(existing)) && !input.ForgetSecret;
        if (needsSecret && input.Secret.Length == 0 && !hasStoredSecret)
        {
            throw new BusinessException(input.Kind switch
            {
                ConnectionKind.HomeAssistant => T("Bitte ein langlebiges Zugriffstoken von Home Assistant angeben (Profil › Sicherheit).", "Please enter a long-lived access token of Home Assistant (Profile › Security)."),
                ConnectionKind.UniFi when input.UniFiAuth == UniFiAuth.ApiKey => T("Bitte den API-Schlüssel der Konsole angeben.", "Please enter the API key of the console."),
                ConnectionKind.UniFi => T("Bitte das Passwort angeben.", "Please enter the password."),
                ConnectionKind.FritzBox => T("Bitte das Kennwort des FRITZ!Box-Benutzers angeben.", "Please enter the password of the FRITZ!Box user."),
                _ => T("Bitte den Wert für den Header angeben.", "Please enter the value for the header."),
            }, nameof(ConnectionInput.Secret));
        }

        return input with
        {
            Name = name,
            Url = url,
            UserName = input.Kind == ConnectionKind.UniFi && input.UniFiAuth == UniFiAuth.Password || input.Kind == ConnectionKind.FritzBox ? userName : "",
            Site = input.Kind == ConnectionKind.UniFi ? site : "default",
            HeaderName = input.Kind == ConnectionKind.Web ? header : "",
            Secret = input.Secret.Trim(),
        };
    }

    private static Connection Apply(Connection connection, ConnectionInput input) => connection with
    {
        Name = input.Name,
        Kind = input.Kind,
        Url = input.Url,
        UserName = input.UserName,
        Site = input.Site,
        UniFiAuth = input.UniFiAuth,
        IsUniFiOs = input.IsUniFiOs,
        HeaderName = input.HeaderName,
        AllowInvalidCertificate = input.AllowInvalidCertificate,
    };

    private static void SaveSecret(Guid id, ConnectionInput input)
    {
        if (input.Secret.Length > 0)
        {
            SecretService.Save(SecretKey(id), input.Secret);
        }
        else if (input.ForgetSecret)
        {
            SecretService.Forget(SecretKey(id));
        }
    }

    private static Connection WithDeviceData(Connection connection) => connection with { HasSecret = SecretService.Has(SecretKey(connection.Id)) };
}
