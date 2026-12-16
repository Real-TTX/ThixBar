using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// What a widget does to a FRITZ!Box: switch its guest network on, off or over – from the switch in the bar, the switch in the widget's window or
/// a click / quick action. Every check is here: the policy (DisableNetwork), the data source exists and is a FRITZ!Box, a user with its password on
/// this computer. What the box refuses (a wrong password, the right "FRITZ!Box Einstellungen" missing) comes back as a BusinessException in words.
/// </summary>
public static class FritzBoxActions
{
    /// <summary>Switches the guest network of a FRITZ!Box (<paramref name="on"/> null: over). Returns what happened, in words.</summary>
    public static async Task<string> SetGuestNetworkAsync(Guid connectionId, bool? on, CancellationToken cancellationToken = default)
    {
        AccessPolicy.EnsureNetworkAllowed();
        var connection = ConnectionService.Get(connectionId) is { Kind: ConnectionKind.FritzBox } found
            ? found
            : throw new BusinessException(T("Diese FRITZ!Box-Datenquelle gibt es nicht mehr.", "This FRITZ!Box data source no longer exists."));
        var password = ConnectionService.SecretOf(connection.Id);
        if (!FritzBoxClient.HasSignIn(connection, password))
        {
            throw new BusinessException(F("Das Gästenetz schaltet ThixBar nur mit einem FRITZ!Box-Benutzer: bei „{0}“ Benutzer und Kennwort eintragen (Datenquellen › bearbeiten › Anmeldung).", "ThixBar switches the guest network only with a FRITZ!Box user: enter a user and password for “{0}” (Data sources › Edit › Sign-in).", connection.Name));
        }

        if (password.Length == 0)
        {
            throw new BusinessException(F("Für „{0}“ ist auf diesem Computer kein Kennwort gespeichert (Datenquellen › bearbeiten).", "No password for “{0}” is saved on this computer (Data sources › Edit).", connection.Name));
        }

        try
        {
            var guest = await FritzBoxClient.GuestAsync(connection, password, cancellationToken);
            var wanted = on ?? !guest.Enabled;
            var name = guest.Ssid.Length > 0 ? F("Gästenetz „{0}“", "Guest network “{0}”", guest.Ssid) : T("Gästenetz", "Guest network");
            if (wanted != guest.Enabled)
            {
                await FritzBoxClient.SetGuestAsync(connection, password, wanted, cancellationToken);
            }

            return $"{name} {(wanted ? T("eingeschaltet", "turned on") : T("ausgeschaltet", "turned off"))}";
        }
        catch (SourceException exception)
        {
            throw new BusinessException(exception.Message);
        }
    }

    /// <summary>"toggle" (or empty), "on", "off" of an action → over (null), on, off.</summary>
    public static bool? Wanted(string target) => target.Trim().ToLowerInvariant() switch
    {
        "on" => true,
        "off" => false,
        _ => null,
    };

    /// <summary>Whether a target of an action is one of "toggle", "on", "off" (or empty: toggle).</summary>
    public static bool IsTarget(string target) => target.Trim().ToLowerInvariant() is "" or "toggle" or "on" or "off";
}
