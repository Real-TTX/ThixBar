using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>A FRITZ!Box refused a SOAP action (its UPnPError): the code and the words of the box, ours for the codes that matter.</summary>
internal sealed class FritzBoxFault(int code, string description, string message) : SourceException(message)
{
    public int Code => code;

    public string Description => description;
}

/// <summary>The speed of the internet now (bytes per second) and the rate of the line (bits per second; null: not known).</summary>
internal sealed record FritzBoxSpeed(double DownBytes, double UpBytes, double? LineDownBits, double? LineUpBits, bool ViaMonitor);

/// <summary>The line: the rates it synced at (bits per second) and its physical state ("Up", "Down" …).</summary>
internal sealed record FritzBoxLine(double DownBits, double UpBits, string PhysicalStatus);

/// <summary>The connection to the internet: "Connected" …, how long it is up, the external IPv4 address.</summary>
internal sealed record FritzBoxInternet(string Status, double? UptimeSeconds, string ExternalIp)
{
    public bool IsOnline => Status == "Connected";
}

/// <summary>The devices of the host list: those online now (by Wi-Fi and cable) and every one the box knows.</summary>
internal sealed record FritzBoxHosts(int Active, int Wireless, int Wired, int Known, IReadOnlyList<string> Names);

/// <summary>The guest network: the index of its WLANConfiguration service, on or off, its name, its state ("Up", "Disabled").</summary>
internal sealed record FritzBoxGuest(int Index, bool Enabled, string Ssid, string Status);

/// <summary>
/// What ThixBar keeps of a FRITZ!Box while the app runs: the last digest challenge (with its count of requests), the services its tr64desc.xml
/// lists, its model, which WLANConfiguration is the guest network, and – for five minutes – that its UPnP status is off. One per data source; a
/// changed data source starts a new one.
/// </summary>
internal sealed class FritzBoxSession
{
    private static readonly ConcurrentDictionary<Guid, FritzBoxSession> Sessions = new();
    private int _count;

    private FritzBoxSession(Connection connection) => Connection = connection;

    public Connection Connection { get; }

    public DigestChallenge? Challenge { get; set; }

    /// <summary>The services of tr64desc.xml: service type → control URL (null: not read yet).</summary>
    public IReadOnlyDictionary<string, string>? Services { get; set; }

    public string ModelName { get; set; } = "";

    /// <summary>The index of the guest network's WLANConfiguration (0: not known yet).</summary>
    public int GuestIndex { get; set; }

    /// <summary>Until then the speed is read through TR-064 (the UPnP status of the box was off).</summary>
    public DateTimeOffset UpnpOffUntil { get; set; }

    /// <summary>One request of TR-064 at a time: the count of the digest grows in the order the box sees it.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>The next "nc" of the digest (1, 2, 3 … for one nonce).</summary>
    public int NextCount() => Interlocked.Increment(ref _count);

    public void ResetCount() => Interlocked.Exchange(ref _count, 0);

    public static FritzBoxSession For(Connection connection)
    {
        var session = Sessions.GetOrAdd(connection.Id, _ => new FritzBoxSession(connection));
        if (session.Connection == connection)
        {
            return session;
        }

        Sessions.TryRemove(connection.Id, out _);
        return Sessions.GetOrAdd(connection.Id, _ => new FritzBoxSession(connection));
    }

    public static void Forget(Guid id) => Sessions.TryRemove(id, out _);

    internal static void ResetForTests() => Sessions.Clear();
}

/// <summary>
/// A FRITZ!Box of AVM, the way its own home network offers it on port 49000 (plain HTTP – inside the home network, simple):
/// <list type="bullet">
/// <item><b>UPnP IGD without sign-in</b> (<c>/igdupnp/control/…</c>, only when "Heimnetz › Netzwerk › Netzwerkeinstellungen › Statusinformationen über
/// UPnP übertragen" is on): the bytes per second now and in total (<c>GetAddonInfos</c>), the line (<c>GetCommonLinkProperties</c>), the state of
/// the connection and the external address (<c>WANIPConnection</c>).</item>
/// <item><b>TR-064 with HTTP digest authentication</b> (RFC 2617 / 7616, MD5, qop=auth; a FRITZ!Box user): the control URLs from
/// <c>/tr64desc.xml</c>; the online monitor (<c>X_AVM-DE_GetOnlineMonitor</c>) when the UPnP status is off, the host list, the device info and the
/// Wi-Fi – the guest network to read and to switch.</item>
/// </list>
/// Small SOAP envelopes written by hand, answers read with XDocument (nothing reflected: it survives trimming). Errors in German words.
/// </summary>
internal static class FritzBoxClient
{
    public const int Port = 49000;

    public static string UpnpOffMessage => T(
        "In der FRITZ!Box unter Heimnetz › Netzwerk › Netzwerkeinstellungen „Statusinformationen über UPnP übertragen“ einschalten – oder Benutzer und Kennwort eintragen.",
        "In the FRITZ!Box, turn on “Transmit status information over UPnP” under Home Network › Network › Network Settings – or enter a user and password.");

    private const string UpnpCommon = "urn:schemas-upnp-org:service:WANCommonInterfaceConfig:1";
    private const string UpnpIp = "urn:schemas-upnp-org:service:WANIPConnection:1";
    private const string Tr64 = "urn:dslforum-org:service:";

    /// <summary>The address of port 49000 of the box ("http://fritz.box:49000").</summary>
    public static string BaseOf(Connection connection) =>
        Uri.TryCreate(connection.Url, UriKind.Absolute, out var uri) ? $"http://{uri.Host}:{Port}" : $"http://fritz.box:{Port}";

    /// <summary>A user (or at least a password: FRITZ!OS without users) to sign in with.</summary>
    public static bool HasSignIn(Connection connection, string password) => connection.UserName.Length > 0 || password.Length > 0;

    // ---- What the widgets read ------------------------------------------------------------------------------------------

    /// <summary>The speed now: the UPnP status, else (off, a user given) the online monitor of TR-064.</summary>
    public static async Task<FritzBoxSpeed> SpeedAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var session = FritzBoxSession.For(connection);
        if (AppClock.UtcNow >= session.UpnpOffUntil)
        {
            try
            {
                var addon = await UpnpAsync(connection, "/igdupnp/control/WANCommonIFC1", UpnpCommon, "GetAddonInfos", cancellationToken);
                var link = await UpnpAsync(connection, "/igdupnp/control/WANCommonIFC1", UpnpCommon, "GetCommonLinkProperties", cancellationToken);
                return new FritzBoxSpeed(Number(addon, "NewByteReceiveRate") ?? 0, Number(addon, "NewByteSendRate") ?? 0,
                    Number(link, "NewLayer1DownstreamMaxBitRate"), Number(link, "NewLayer1UpstreamMaxBitRate"), ViaMonitor: false);
            }
            catch (UpnpOffException) when (HasSignIn(connection, password))
            {
                session.UpnpOffUntil = AppClock.UtcNow.AddMinutes(5);
            }
        }

        var monitor = await ActionAsync(connection, password, "WANCommonInterfaceConfig:1", "X_AVM-DE_GetOnlineMonitor",
            new Dictionary<string, string> { ["NewSyncGroupIndex"] = "0" }, cancellationToken);
        return new FritzBoxSpeed(Newest(monitor, "Newds_current_bps"), Newest(monitor, "Newus_current_bps"),
            Number(monitor, "Newmax_ds") * 8, Number(monitor, "Newmax_us") * 8, ViaMonitor: true);
    }

    /// <summary>The rates the line synced at: by UPnP, else by TR-064.</summary>
    public static async Task<FritzBoxLine> LineAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var link = await UpnpOrTr64Async(connection, password, "/igdupnp/control/WANCommonIFC1", UpnpCommon, "WANCommonInterfaceConfig:1", "GetCommonLinkProperties", cancellationToken);
        return new FritzBoxLine(Number(link, "NewLayer1DownstreamMaxBitRate") ?? 0, Number(link, "NewLayer1UpstreamMaxBitRate") ?? 0, Text(link, "NewPhysicalLinkStatus"));
    }

    /// <summary>The connection to the internet: by UPnP, else by TR-064 (WANPPPConnection of a DSL box, else WANIPConnection).</summary>
    public static async Task<FritzBoxInternet> InternetAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var session = FritzBoxSession.For(connection);
        if (AppClock.UtcNow >= session.UpnpOffUntil)
        {
            try
            {
                var status = await UpnpAsync(connection, "/igdupnp/control/WANIPConn1", UpnpIp, "GetStatusInfo", cancellationToken);
                var address = await UpnpAsync(connection, "/igdupnp/control/WANIPConn1", UpnpIp, "GetExternalIPAddress", cancellationToken);
                return new FritzBoxInternet(Text(status, "NewConnectionStatus"), Number(status, "NewUptime"), Text(address, "NewExternalIPAddress"));
            }
            catch (UpnpOffException) when (HasSignIn(connection, password))
            {
                session.UpnpOffUntil = AppClock.UtcNow.AddMinutes(5);
            }
        }

        var services = await ServicesAsync(connection, cancellationToken);
        FritzBoxInternet? first = null;
        foreach (var service in new[] { "WANPPPConnection:1", "WANIPConnection:1" }.Where(service => services.ContainsKey(Tr64 + service)))
        {
            var status = await ActionAsync(connection, password, service, "GetStatusInfo", null, cancellationToken);
            var address = await ActionAsync(connection, password, service, "GetExternalIPAddress", null, cancellationToken);
            var internet = new FritzBoxInternet(Text(status, "NewConnectionStatus"), Number(status, "NewUptime"), Text(address, "NewExternalIPAddress"));
            if (internet.IsOnline)
            {
                return internet;
            }

            first ??= internet;
        }

        return first ?? throw new SourceException(T("Diese FRITZ!Box nennt keine Internetverbindung (WANPPPConnection / WANIPConnection).", "This FRITZ!Box names no internet connection (WANPPPConnection / WANIPConnection)."));
    }

    /// <summary>The host list (TR-064: X_AVM-DE_GetHostListPath, then the XML list from the box).</summary>
    public static async Task<FritzBoxHosts> HostsAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var answer = await ActionAsync(connection, password, "Hosts:1", "X_AVM-DE_GetHostListPath", null, cancellationToken);
        var path = Text(answer, "NewX_AVM-DE_HostListPath");
        if (path.Length == 0)
        {
            throw new SourceException(T("Die FRITZ!Box nennt keine Geräteliste.", "The FRITZ!Box names no device list."));
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, path.StartsWith('/') ? BaseOf(connection) + path : path);
        using var response = await SourceHttp.SendAsync(HttpClients.Shared(connection.AllowInvalidCertificate), request, connection.Name, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new SourceException(F("Die FRITZ!Box gibt die Geräteliste nicht heraus ({0}).", "The FRITZ!Box does not give out the device list ({0}).", (int)response.StatusCode));
        }

        return ParseHosts(await SourceHttp.ReadTextAsync(response, cancellationToken));
    }

    /// <summary>The guest network: which WLANConfiguration it is (see <see cref="FindGuestAsync"/>) and its state.</summary>
    public static async Task<FritzBoxGuest> GuestAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var index = await FindGuestAsync(connection, password, cancellationToken);
        var info = await ActionAsync(connection, password, $"WLANConfiguration:{index}", "GetInfo", null, cancellationToken);
        return new FritzBoxGuest(index, Text(info, "NewEnable") == "1", Text(info, "NewSSID"), Text(info, "NewStatus"));
    }

    /// <summary>Switches the guest network on or off (WLANConfiguration:n#SetEnable) – the user needs the right "FRITZ!Box Einstellungen".</summary>
    public static async Task SetGuestAsync(Connection connection, string password, bool on, CancellationToken cancellationToken)
    {
        var index = await FindGuestAsync(connection, password, cancellationToken);
        await ActionAsync(connection, password, $"WLANConfiguration:{index}", "SetEnable", new Dictionary<string, string> { ["NewEnable"] = on ? "1" : "0" }, cancellationToken);
    }

    /// <summary>
    /// Which WLANConfiguration is the guest network – the rule: of the WLANConfiguration services tr64desc.xml lists (1 … 4), from the highest down,
    /// the first whose <c>X_AVM-DE_GetWLANExtInfo</c> says <c>NewX_AVM-DE_APType</c> "guest" (the box may refuse the action for some: skipped).
    /// When none says so (an older FRITZ!OS), the highest one – when there are three or more (2,4 GHz, 5 GHz [, 6 GHz] and the guest network last);
    /// with fewer the box has no guest network to switch. Kept for the session.
    /// </summary>
    public static async Task<int> FindGuestAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        var session = FritzBoxSession.For(connection);
        if (session.GuestIndex > 0)
        {
            return session.GuestIndex;
        }

        var services = await ServicesAsync(connection, cancellationToken);
        var indexes = WlanIndexes(services);
        foreach (var index in indexes.OrderDescending())
        {
            try
            {
                var info = await ActionAsync(connection, password, $"WLANConfiguration:{index}", "X_AVM-DE_GetWLANExtInfo", null, cancellationToken);
                if (string.Equals(Text(info, "NewX_AVM-DE_APType"), "guest", StringComparison.OrdinalIgnoreCase))
                {
                    return session.GuestIndex = index;
                }
            }
            catch (FritzBoxFault fault) when (fault.Code != 606)
            {
                // the action is not offered for this one (or not at all): the next
            }
        }

        if (indexes.Count >= 3)
        {
            return session.GuestIndex = indexes.Max();
        }

        throw new SourceException(T("Diese FRITZ!Box bietet kein Gästenetz zum Schalten an (WLAN › Gastzugang).", "This FRITZ!Box offers no guest network to switch (Wi-Fi › Guest Access)."));
    }

    /// <summary>The indexes of the WLANConfiguration services a tr64desc.xml lists.</summary>
    internal static IReadOnlyList<int> WlanIndexes(IReadOnlyDictionary<string, string> services) =>
        services.Keys.Where(type => type.StartsWith(Tr64 + "WLANConfiguration:", StringComparison.Ordinal))
            .Select(type => int.TryParse(type[(Tr64 + "WLANConfiguration:").Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var index) ? index : 0)
            .Where(index => index > 0).Distinct().Order().ToList();

    /// <summary>"Verbindung testen": what works – the speed without sign-in (UPnP status on / off), the sign-in, model and FRITZ!OS, the right to switch.</summary>
    public static async Task<string> TestAsync(Connection connection, string password, CancellationToken cancellationToken)
    {
        // without TR-064 ("Zugriff für Anwendungen zulassen" off) the UPnP status may still answer: that is enough without a user
        IReadOnlyDictionary<string, string> services = new Dictionary<string, string>();
        SourceException? noDescription = null;
        try
        {
            services = await ServicesAsync(connection, cancellationToken);
        }
        catch (NoTr64Exception exception)
        {
            noDescription = exception;
        }

        var session = FritzBoxSession.For(connection);
        var parts = new List<string>();
        bool upnp;
        try
        {
            await UpnpAsync(connection, "/igdupnp/control/WANCommonIFC1", UpnpCommon, "GetAddonInfos", cancellationToken);
            upnp = true;
        }
        catch (UpnpOffException)
        {
            upnp = false;
        }

        if (!HasSignIn(connection, password))
        {
            if (!upnp)
            {
                throw new SourceException(F("Die FRITZ!Box antwortet, gibt ohne Anmeldung aber keinen Status heraus. {0}", "The FRITZ!Box answers but gives out no status without sign-in. {0}", UpnpOffMessage));
            }

            return F("Verbunden mit {0} · Geschwindigkeit ohne Anmeldung (UPnP-Status an) · für Geräte und Gästenetz Benutzer und Kennwort eintragen", "Connected to {0} · speed without sign-in (UPnP status on) · for devices and the guest network enter a user and password", Model(session));
        }

        if (noDescription is not null)
        {
            throw noDescription;
        }

        var info = await ActionAsync(connection, password, "DeviceInfo:1", "GetInfo", null, cancellationToken);
        var model = Text(info, "NewModelName");
        parts.Add(F("Verbunden mit {0}", "Connected to {0}", model.Length > 0 ? model : Model(session)));
        if (FritzOs(Text(info, "NewSoftwareVersion")) is { Length: > 0 } version)
        {
            parts.Add($"FRITZ!OS {version}");
        }

        parts.Add(connection.UserName.Length > 0 ? F("Anmeldung als „{0}“ OK", "signed in as “{0}” OK", connection.UserName) : T("Anmeldung OK", "sign-in OK"));
        parts.Add(upnp ? T("Geschwindigkeit ohne Anmeldung (UPnP-Status an)", "speed without sign-in (UPnP status on)") : T("Geschwindigkeit über TR-064 (UPnP-Status aus)", "speed over TR-064 (UPnP status off)"));
        if (services.ContainsKey(Tr64 + "LANConfigSecurity:1"))
        {
            try
            {
                var user = await ActionAsync(connection, password, "LANConfigSecurity:1", "X_AVM-DE_GetCurrentUser", null, cancellationToken);
                if (CanChangeSettings(Text(user, "NewX_AVM-DE_CurrentUserRights")) is { } allowed)
                {
                    parts.Add(allowed ? T("darf das Gästenetz schalten", "may switch the guest network") : T("ohne das Recht „FRITZ!Box Einstellungen“: Gästenetz nur lesen", "without the right “FRITZ!Box Settings”: guest network read only"));
                }
            }
            catch (FritzBoxFault)
            {
                // older FRITZ!OS: the rights stay unsaid
            }
        }

        return string.Join(" · ", parts);
    }

    private static string Model(FritzBoxSession session) => session.ModelName.Length > 0 ? session.ModelName : T("der FRITZ!Box", "the FRITZ!Box");

    /// <summary>"154.08.02" → "8.02", "164.07.57" → "7.57" (the last two parts; empty: none).</summary>
    internal static string FritzOs(string softwareVersion)
    {
        var parts = softwareVersion.Split('.');
        return parts.Length >= 3 && int.TryParse(parts[^2], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ? $"{major}.{parts[^1]}" : softwareVersion;
    }

    /// <summary>
    /// Whether the rights of the user (X_AVM-DE_GetCurrentUser, an XML list of path / access pairs) include changing the settings of the box
    /// ("BoxAdmin" with "readwrite"); null: not readable.
    /// </summary>
    internal static bool? CanChangeSettings(string rightsXml)
    {
        if (rightsXml.Trim().Length == 0)
        {
            return null;
        }

        try
        {
            var elements = XElement.Parse(rightsXml).Elements().ToList();
            for (var index = 0; index < elements.Count - 1; index++)
            {
                if (elements[index].Name.LocalName == "path" && elements[index].Value.Trim() == "BoxAdmin")
                {
                    return elements[index + 1].Name.LocalName == "access" && elements[index + 1].Value.Trim() == "readwrite";
                }
            }

            return false;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    // ---- The two protocols ----------------------------------------------------------------------------------------------

    /// <summary>The UPnP status is off (the box answers the IGD control URLs with an error): <see cref="UpnpOffMessage"/>.</summary>
    internal sealed class UpnpOffException() : SourceException(UpnpOffMessage);

    /// <summary>The box gives no tr64desc.xml: no FRITZ!Box at the address, or TR-064 is off.</summary>
    internal sealed class NoTr64Exception(int status) : SourceException(
        F("Unter dieser Adresse antwortet keine FRITZ!Box mit TR-064 (tr64desc.xml: {0}). In der FRITZ!Box unter Heimnetz › Netzwerk › Netzwerkeinstellungen „Zugriff für Anwendungen zulassen“ einschalten.", "No FRITZ!Box with TR-064 answers at this address (tr64desc.xml: {0}). In the FRITZ!Box, turn on “Allow access for applications” under Home Network › Network › Network Settings.", status));

    /// <summary>An action of UPnP IGD (no sign-in).</summary>
    internal static async Task<IReadOnlyDictionary<string, string>> UpnpAsync(Connection connection, string path, string serviceType, string action, CancellationToken cancellationToken)
    {
        using var request = SoapRequest(BaseOf(connection) + path, serviceType, action, null);
        using var response = await SourceHttp.SendAsync(HttpClients.Shared(connection.AllowInvalidCertificate), request, connection.Name, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new UpnpOffException();
        }

        return Soap.Parse(await SourceHttp.ReadTextAsync(response, cancellationToken), action);
    }

    private static async Task<IReadOnlyDictionary<string, string>> UpnpOrTr64Async(Connection connection, string password, string path, string upnpService, string tr64Service,
        string action, CancellationToken cancellationToken)
    {
        if (AppClock.UtcNow >= FritzBoxSession.For(connection).UpnpOffUntil)
        {
            try
            {
                return await UpnpAsync(connection, path, upnpService, action, cancellationToken);
            }
            catch (UpnpOffException) when (HasSignIn(connection, password))
            {
                FritzBoxSession.For(connection).UpnpOffUntil = AppClock.UtcNow.AddMinutes(5);
            }
        }

        return await ActionAsync(connection, password, tr64Service, action, null, cancellationToken);
    }

    /// <summary>The services of the box (tr64desc.xml, no sign-in): service type → control URL; kept for the session.</summary>
    internal static async Task<IReadOnlyDictionary<string, string>> ServicesAsync(Connection connection, CancellationToken cancellationToken)
    {
        var session = FritzBoxSession.For(connection);
        if (session.Services is { } known)
        {
            return known;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, BaseOf(connection) + "/tr64desc.xml");
        using var response = await SourceHttp.SendAsync(HttpClients.Shared(connection.AllowInvalidCertificate), request, connection.Name, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new NoTr64Exception((int)response.StatusCode);
        }

        var (services, model) = ParseDescription(await SourceHttp.ReadTextAsync(response, cancellationToken));
        session.ModelName = model;
        session.Services = services;
        return services;
    }

    /// <summary>The services (type → control URL) and the model of a tr64desc.xml.</summary>
    internal static (IReadOnlyDictionary<string, string> Services, string Model) ParseDescription(string xml)
    {
        var document = Soap.Load(xml);
        var services = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var service in document.Descendants().Where(element => element.Name.LocalName == "service"))
        {
            var type = Child(service, "serviceType");
            var control = Child(service, "controlURL");
            if (type.Length > 0 && control.Length > 0)
            {
                services.TryAdd(type, control);
            }
        }

        var device = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "device");
        var model = device is null ? "" : Child(device, "friendlyName") is { Length: > 0 } friendly ? friendly : Child(device, "modelName");
        return (services, model);
    }

    /// <summary>
    /// An action of TR-064 with digest authentication: the control URL from tr64desc.xml, the last challenge of the session (a new one when the box
    /// asks: a 401 with its nonce, "stale" or not) – a second 401 to a fresh challenge means user or password are wrong.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<string, string>> ActionAsync(Connection connection, string password, string service, string action,
        IReadOnlyDictionary<string, string>? arguments, CancellationToken cancellationToken)
    {
        if (!HasSignIn(connection, password))
        {
            throw new SourceException(F("Dafür braucht „{0}“ einen FRITZ!Box-Benutzer mit Kennwort (Datenquellen › bearbeiten › Anmeldung).", "For this “{0}” needs a FRITZ!Box user with a password (Data sources › Edit › Sign-in).", connection.Name));
        }

        if (password.Length == 0)
        {
            throw new SourceException(F("Für „{0}“ ist auf diesem Computer kein Kennwort gespeichert (Datenquellen › bearbeiten).", "No password for “{0}” is saved on this computer (Data sources › Edit).", connection.Name));
        }

        var services = await ServicesAsync(connection, cancellationToken);
        var serviceType = Tr64 + service;
        if (!services.TryGetValue(serviceType, out var control))
        {
            throw new SourceException(F("Diese FRITZ!Box bietet {0} über TR-064 nicht an.", "This FRITZ!Box does not offer {0} over TR-064.", service.Split(':')[0]));
        }

        var session = FritzBoxSession.For(connection);
        await session.Gate.WaitAsync(cancellationToken);
        try
        {
            return await SignedAsync(connection, session, password, control, serviceType, action, arguments, cancellationToken);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    private static async Task<IReadOnlyDictionary<string, string>> SignedAsync(Connection connection, FritzBoxSession session, string password, string control, string serviceType,
        string action, IReadOnlyDictionary<string, string>? arguments, CancellationToken cancellationToken)
    {
        var fresh = false;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var request = SoapRequest(BaseOf(connection) + control, serviceType, action, arguments);
            if (session.Challenge is { } challenge)
            {
                var uri = request.RequestUri!.PathAndQuery;
                request.Headers.TryAddWithoutValidation("Authorization",
                    Digest.Authorization(challenge, connection.UserName, password, "POST", uri, session.NextCount(), Digest.NewClientNonce()));
            }

            using var response = await SourceHttp.SendAsync(HttpClients.Shared(connection.AllowInvalidCertificate), request, connection.Name, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var offered = response.Headers.WwwAuthenticate.Select(header => Digest.Parse(header.ToString())).FirstOrDefault(parsed => parsed is not null);
                if (offered is null)
                {
                    throw new SourceException(T("Die FRITZ!Box lehnt die Anmeldung ab (kein Digest angeboten).", "The FRITZ!Box rejects the sign-in (no digest offered)."));
                }

                if (fresh && !offered.Stale)
                {
                    session.Challenge = null;
                    throw new SourceException(T("Benutzer oder Kennwort der FRITZ!Box stimmen nicht (FRITZ!Box › System › FRITZ!Box-Benutzer).", "The user or password of the FRITZ!Box is wrong (FRITZ!Box › System › FRITZ!Box Users)."));
                }

                session.Challenge = offered;
                session.ResetCount();
                fresh = true;
                continue;
            }

            var body = await SourceHttp.ReadTextAsync(response, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw Soap.Fault(body) ?? new SourceException(F("Die FRITZ!Box antwortet {0} auf {1}.", "The FRITZ!Box answers {0} to {1}.", (int)response.StatusCode, action));
            }

            return Soap.Parse(body, action);
        }

        throw new SourceException(T("Die FRITZ!Box lehnt die Anmeldung ab.", "The FRITZ!Box rejects the sign-in."));
    }

    private static HttpRequestMessage SoapRequest(string url, string serviceType, string action, IReadOnlyDictionary<string, string>? arguments)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(Soap.Envelope(serviceType, action, arguments), Encoding.UTF8, "text/xml") };
        request.Content.Headers.ContentType!.CharSet = "utf-8";
        request.Headers.TryAddWithoutValidation("SOAPACTION", $"\"{serviceType}#{action}\"");
        return request;
    }

    /// <summary>The devices of a host list (XML: List / Item with Active, InterfaceType, HostName).</summary>
    internal static FritzBoxHosts ParseHosts(string xml)
    {
        var items = Soap.Load(xml).Descendants().Where(element => element.Name.LocalName == "Item").ToList();
        var active = items.Where(item => Child(item, "Active") == "1").ToList();
        var wireless = active.Count(item => Child(item, "InterfaceType").StartsWith("802.11", StringComparison.Ordinal));
        var names = active.Select(item => Child(item, "HostName")).Where(name => name.Length > 0).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return new FritzBoxHosts(active.Count, wireless, active.Count - wireless, items.Count, names);
    }

    private static string Child(XElement element, string name) => element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value.Trim() ?? "";

    internal static string Text(IReadOnlyDictionary<string, string> answer, string name) => answer.TryGetValue(name, out var value) ? value : "";

    internal static double? Number(IReadOnlyDictionary<string, string> answer, string name) =>
        answer.TryGetValue(name, out var value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>The newest of a comma list of the online monitor ("2310000,2290000,…": the newest first).</summary>
    internal static double Newest(IReadOnlyDictionary<string, string> answer, string name) =>
        Text(answer, name).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0).FirstOrDefault();
}

/// <summary>SOAP 1.1 as the FRITZ!Box speaks it: the envelope of an action, its answer as name → value, a fault as words.</summary>
internal static class Soap
{
    public static string Envelope(string serviceType, string action, IReadOnlyDictionary<string, string>? arguments)
    {
        var body = new StringBuilder();
        foreach (var (name, value) in arguments ?? new Dictionary<string, string>())
        {
            body.Append('<').Append(name).Append('>').Append(new XText(value)).Append("</").Append(name).Append('>');
        }

        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>"
               + "<s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\">"
               + $"<s:Body><u:{action} xmlns:u=\"{new XText(serviceType)}\">{body}</u:{action}></s:Body></s:Envelope>";
    }

    /// <summary>The out arguments of the answer to an action (the children of its "…Response" element).</summary>
    public static IReadOnlyDictionary<string, string> Parse(string xml, string action)
    {
        var document = Load(xml);
        var bodyElement = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "Body")
                          ?? throw new SourceException(F("Die FRITZ!Box antwortet auf {0} ohne SOAP.", "The FRITZ!Box answers {0} without SOAP.", action));
        var answer = bodyElement.Elements().FirstOrDefault() ?? throw new SourceException(F("Die FRITZ!Box antwortet auf {0} leer.", "The FRITZ!Box answers {0} with nothing.", action));
        if (answer.Name.LocalName == "Fault")
        {
            throw Fault(xml) ?? new SourceException(F("Die FRITZ!Box lehnt {0} ab.", "The FRITZ!Box refuses {0}.", action));
        }

        return answer.Elements().ToDictionary(element => element.Name.LocalName, element => element.Value.Trim(), StringComparer.Ordinal);
    }

    /// <summary>A SOAP fault with its UPnPError as words (null: none in the answer).</summary>
    public static FritzBoxFault? Fault(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            return null;
        }

        var error = document.Descendants().FirstOrDefault(element => element.Name.LocalName == "UPnPError");
        if (error is null)
        {
            return null;
        }

        var code = int.TryParse(error.Elements().FirstOrDefault(element => element.Name.LocalName == "errorCode")?.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;
        var description = error.Elements().FirstOrDefault(element => element.Name.LocalName == "errorDescription")?.Value.Trim() ?? "";
        var message = code switch
        {
            606 => T("Dem FRITZ!Box-Benutzer fehlt ein Recht: für das Gästenetz „FRITZ!Box Einstellungen“ (FRITZ!Box › System › FRITZ!Box-Benutzer).", "The FRITZ!Box user lacks a right: for the guest network “FRITZ!Box Settings” (FRITZ!Box › System › FRITZ!Box Users)."),
            401 => T("Diese FRITZ!Box kennt die Aktion nicht (älteres FRITZ!OS?).", "This FRITZ!Box does not know the action (older FRITZ!OS?)."),
            820 => T("Die FRITZ!Box lehnt das ab: das WLAN ist ausgeschaltet oder wird gerade umgestellt.", "The FRITZ!Box refuses: the Wi-Fi is off or being changed right now."),
            _ => F("Die FRITZ!Box lehnt ab: {0} ({1}).", "The FRITZ!Box refuses: {0} ({1}).", description.Length > 0 ? description : T("Fehler", "error"), code),
        };
        return new FritzBoxFault(code, description, message);
    }

    /// <summary>XML of the box (no DTD); broken XML is a SourceException.</summary>
    public static XDocument Load(string xml)
    {
        try
        {
            return XDocument.Parse(xml);
        }
        catch (XmlException)
        {
            throw new SourceException(T("Die FRITZ!Box antwortet kein gültiges XML.", "The FRITZ!Box does not answer valid XML."));
        }
    }
}

/// <summary>A digest challenge of a WWW-Authenticate header (RFC 2617 / 7616).</summary>
internal sealed record DigestChallenge(string Realm, string Nonce, string Qop, string Opaque, string Algorithm, bool Stale);

/// <summary>HTTP digest authentication, MD5 with qop=auth (and the old form without qop): what the FRITZ!Box asks for TR-064.</summary>
internal static class Digest
{
    /// <summary>The challenge of a header "Digest realm=…, nonce=…, qop=…" (null: no digest).</summary>
    public static DigestChallenge? Parse(string header)
    {
        var text = header.Trim();
        if (!text.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var values = Pairs(text["Digest ".Length..]);
        if (!values.TryGetValue("nonce", out var nonce) || nonce.Length == 0)
        {
            return null;
        }

        var qop = values.TryGetValue("qop", out var offered)
            ? offered.Split(',', StringSplitOptions.TrimEntries).Contains("auth", StringComparer.OrdinalIgnoreCase) ? "auth" : ""
            : "";
        return new DigestChallenge(values.GetValueOrDefault("realm", ""), nonce, qop, values.GetValueOrDefault("opaque", ""),
            values.GetValueOrDefault("algorithm", "MD5"), string.Equals(values.GetValueOrDefault("stale", ""), "true", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The Authorization header for a request: response = MD5(HA1:nonce:nc:cnonce:qop:HA2), HA1 = MD5(user:realm:password), HA2 = MD5(method:uri).</summary>
    public static string Authorization(DigestChallenge challenge, string user, string password, string method, string uri, int count, string clientNonce)
    {
        var ha1 = Md5($"{user}:{challenge.Realm}:{password}");
        var ha2 = Md5($"{method}:{uri}");
        var nc = count.ToString("x8", CultureInfo.InvariantCulture);
        var response = challenge.Qop == "auth" ? Md5($"{ha1}:{challenge.Nonce}:{nc}:{clientNonce}:auth:{ha2}") : Md5($"{ha1}:{challenge.Nonce}:{ha2}");
        var header = new StringBuilder($"Digest username=\"{Quote(user)}\", realm=\"{Quote(challenge.Realm)}\", nonce=\"{Quote(challenge.Nonce)}\", uri=\"{Quote(uri)}\", algorithm=MD5");
        if (challenge.Qop == "auth")
        {
            header.Append($", qop=auth, nc={nc}, cnonce=\"{clientNonce}\"");
        }

        header.Append($", response=\"{response}\"");
        if (challenge.Opaque.Length > 0)
        {
            header.Append($", opaque=\"{Quote(challenge.Opaque)}\"");
        }

        return header.ToString();
    }

    public static string NewClientNonce() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    public static string Md5(string text) => Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The name=value pairs of a header (values quoted or not; commas inside quotes stay).</summary>
    internal static Dictionary<string, string> Pairs(string text)
    {
        var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        while (index < text.Length)
        {
            while (index < text.Length && (text[index] == ',' || char.IsWhiteSpace(text[index])))
            {
                index++;
            }

            var equals = text.IndexOf('=', index);
            if (equals < 0)
            {
                break;
            }

            var name = text[index..equals].Trim();
            index = equals + 1;
            var value = new StringBuilder();
            if (index < text.Length && text[index] == '"')
            {
                index++;
                while (index < text.Length && text[index] != '"')
                {
                    if (text[index] == '\\' && index + 1 < text.Length)
                    {
                        index++;
                    }

                    value.Append(text[index++]);
                }

                index++;
            }
            else
            {
                while (index < text.Length && text[index] != ',')
                {
                    value.Append(text[index++]);
                }
            }

            pairs[name] = value.ToString().Trim();
        }

        return pairs;
    }

    private static string Quote(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
