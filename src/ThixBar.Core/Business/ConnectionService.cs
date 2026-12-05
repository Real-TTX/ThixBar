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
        var existing = BarStore.Find<Connection>(id) ?? throw new BusinessException("Diese Datenquelle gibt es nicht mehr.");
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
        var connection = BarStore.Find<Connection>(id) ?? throw new BusinessException("Diese Datenquelle gibt es nicht mehr.");
        var users = WidgetService.List().Where(widget => WidgetService.UsesConnection(widget, id)).ToList();
        if (users.Count > 0)
        {
            throw new BusinessException(
                $"„{connection.Name}“ wird noch von {(users.Count == 1 ? "dem Widget" : $"{users.Count} Widgets:")} {string.Join(", ", users.Take(3).Select(widget => $"„{widget.Name}“"))} genutzt. Lösche oder ändere {(users.Count == 1 ? "es" : "sie")} zuerst.");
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
            throw new BusinessException("Bitte einen Namen für die Datenquelle angeben.", nameof(ConnectionInput.Name));
        }

        if (name.Length > MaxNameLength)
        {
            throw new BusinessException($"Der Name ist zu lang (höchstens {MaxNameLength} Zeichen).", nameof(ConnectionInput.Name));
        }

        if (List().Any(other => other.Id != id && string.Equals(other.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            throw new BusinessException($"Eine Datenquelle „{name}“ gibt es schon.", nameof(ConnectionInput.Name));
        }

        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.UniFiAuth))
        {
            throw new BusinessException("Diese Art von Datenquelle gibt es nicht.", nameof(ConnectionInput.Kind));
        }

        var url = input.Url.Trim().TrimEnd('/');
        if (!(Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"))
        {
            throw new BusinessException("Das ist keine Web-Adresse (https://…).", nameof(ConnectionInput.Url));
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
                throw new BusinessException("Bitte den Benutzer eines lokalen Kontos der Konsole angeben.", nameof(ConnectionInput.UserName));
            }

            if (site.Length == 0)
            {
                site = "default";
            }

            if (site.Any(character => !(char.IsLetterOrDigit(character) || character is '-' or '_')))
            {
                throw new BusinessException("Der Standort ist ein kurzer Name aus Buchstaben und Ziffern (meist „default“).", nameof(ConnectionInput.Site));
            }
        }

        if (header.Length > 0 && header.Any(character => character <= ' ' || character is ':' or '(' or ')' or ',' or '"'))
        {
            throw new BusinessException("Das ist kein gültiger Header-Name (z. B. „Authorization“ oder „X-API-Key“).", nameof(ConnectionInput.HeaderName));
        }

        var hasStoredSecret = id is { } existing && SecretService.Has(SecretKey(existing)) && !input.ForgetSecret;
        if (needsSecret && input.Secret.Length == 0 && !hasStoredSecret)
        {
            throw new BusinessException(input.Kind switch
            {
                ConnectionKind.HomeAssistant => "Bitte ein langlebiges Zugriffstoken von Home Assistant angeben (Profil › Sicherheit).",
                ConnectionKind.UniFi when input.UniFiAuth == UniFiAuth.ApiKey => "Bitte den API-Schlüssel der Konsole angeben.",
                ConnectionKind.UniFi => "Bitte das Passwort angeben.",
                ConnectionKind.FritzBox => "Bitte das Kennwort des FRITZ!Box-Benutzers angeben.",
                _ => "Bitte den Wert für den Header angeben.",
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
