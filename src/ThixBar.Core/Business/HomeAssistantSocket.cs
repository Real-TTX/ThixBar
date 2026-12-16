using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// The WebSocket API of Home Assistant – for what its REST API does not give (the energy dashboard and its statistics): connects
/// (ws(s)://…/api/websocket), signs in with the data source's token, sends the commands one after the other (ids counting up), reads each result
/// (a large answer comes in several frames) and closes. A command Home Assistant refuses becomes a <see cref="SourceException"/> with its words.
/// </summary>
internal static class HomeAssistantSocket
{
    /// <summary>The largest answer read (statistics of a large home).</summary>
    private const int MaxMessage = 16 * 1024 * 1024;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Tests: answers the commands instead of a Home Assistant (the command → its "result", or an error code and message).</summary>
    internal static Func<string, JsonObject, (JsonNode? Result, string? ErrorCode, string? ErrorMessage)>? ForTests { get; set; }

    /// <summary>Runs the commands (each {"type": …, …} without an id) and gives their results in the same order.</summary>
    public static async Task<IReadOnlyList<JsonElement>> RunAsync(Connection connection, string token, IReadOnlyList<JsonObject> commands, CancellationToken cancellationToken)
    {
        if (token.Length == 0)
        {
            throw new SourceException(F("Für „{0}“ ist auf diesem Computer kein Zugriffstoken gespeichert (Datenquellen › bearbeiten).", "No access token for “{0}” is saved on this computer (Data sources › Edit).", connection.Name));
        }

        if (!Uri.TryCreate(connection.Url.TrimEnd('/') + "/api/websocket", UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https"))
        {
            throw new SourceException(T("Die Adresse der Datenquelle ist keine Web-Adresse (http://homeassistant.local:8123).", "The address of the data source is not a web address (http://homeassistant.local:8123)."));
        }

        if (ForTests is { } fake)
        {
            return commands.Select(command => Result(fake(connection.Url, command))).ToList();
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        if (connection.AllowInvalidCertificate)
        {
            // like the REST calls of this data source: its own certificate (a Home Assistant at home) is accepted
            socket.Options.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
        }

        var target = new UriBuilder(address) { Scheme = address.Scheme == "https" ? "wss" : "ws" }.Uri;
        try
        {
            await socket.ConnectAsync(target, limit.Token);
            var hello = await ReceiveAsync(socket, limit.Token);
            if (TypeOf(hello) != "auth_required")
            {
                throw new SourceException(T("Home Assistant hat die Anmeldung über WebSocket nicht angeboten.", "Home Assistant did not offer sign-in over WebSocket."));
            }

            await SendAsync(socket, new JsonObject { ["type"] = "auth", ["access_token"] = token }, limit.Token);
            var auth = await ReceiveAsync(socket, limit.Token);
            if (TypeOf(auth) != "auth_ok")
            {
                throw new SourceException(T("Home Assistant hat das Zugriffstoken abgelehnt (Datenquellen › bearbeiten).", "Home Assistant rejected the access token (Data sources › Edit)."));
            }

            var results = new List<JsonElement>(commands.Count);
            var id = 0;
            foreach (var command in commands)
            {
                id++;
                var message = (JsonObject)command.DeepClone();
                message["id"] = id;
                await SendAsync(socket, message, limit.Token);
                results.Add(await ResultAsync(socket, id, limit.Token));
            }

            await CloseAsync(socket);
            return results;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SourceException(F("„{0}“ hat über WebSocket nicht rechtzeitig geantwortet.", "“{0}” did not answer over WebSocket in time.", connection.Name));
        }
        catch (Exception exception) when (exception is WebSocketException or HttpRequestException or IOException)
        {
            throw new SourceException(F("„{0}“ ist über WebSocket nicht erreichbar: {1}", "“{0}” cannot be reached over WebSocket: {1}", connection.Name, exception.Message));
        }
    }

    /// <summary>Waits for the result of command <paramref name="id"/> (events and pongs in between are passed over).</summary>
    private static async Task<JsonElement> ResultAsync(ClientWebSocket socket, int id, CancellationToken cancellationToken)
    {
        while (true)
        {
            var message = await ReceiveAsync(socket, cancellationToken);
            if (TypeOf(message) == "result" && message.TryGetProperty("id", out var answered) && answered.ValueKind == JsonValueKind.Number && answered.GetInt32() == id)
            {
                if (message.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True)
                {
                    return message.TryGetProperty("result", out var result) ? result.Clone() : default;
                }

                var error = message.TryGetProperty("error", out var details) ? details : default;
                throw new HomeAssistantCommandException(Text(error, "code"), Text(error, "message"));
            }
        }
    }

    private static JsonElement Result((JsonNode? Result, string? ErrorCode, string? ErrorMessage) answer)
    {
        if (answer.ErrorCode is { } code)
        {
            throw new HomeAssistantCommandException(code, answer.ErrorMessage ?? "");
        }

        return answer.Result is null ? default : JsonDocument.Parse(answer.Result.ToJsonString()).RootElement.Clone();
    }

    private static async Task SendAsync(ClientWebSocket socket, JsonObject message, CancellationToken cancellationToken) =>
        await socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

    /// <summary>One whole message (its frames put together), as JSON.</summary>
    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        using var whole = new MemoryStream();
        while (true)
        {
            var received = await socket.ReceiveAsync(buffer, cancellationToken);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                throw new SourceException(T("Home Assistant hat die WebSocket-Verbindung beendet.", "Home Assistant closed the WebSocket connection."));
            }

            whole.Write(buffer, 0, received.Count);
            if (whole.Length > MaxMessage)
            {
                throw new SourceException(T("Die Antwort von Home Assistant ist zu groß.", "The answer of Home Assistant is too large."));
            }

            if (received.EndOfMessage)
            {
                break;
            }
        }

        try
        {
            using var document = JsonDocument.Parse(whole.ToArray());
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new SourceException(T("Home Assistant hat über WebSocket kein JSON geantwortet.", "Home Assistant did not answer with JSON over WebSocket."));
        }
    }

    private static async Task CloseAsync(ClientWebSocket socket)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", limit.Token);
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or IOException)
        {
            // the results are in: how the connection ends does not matter
        }
    }

    private static string TypeOf(JsonElement message) => Text(message, "type");

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}

/// <summary>Home Assistant refused a command of its WebSocket API ("not_found": "No prefs").</summary>
internal sealed class HomeAssistantCommandException(string code, string message)
    : SourceException(message.Length > 0 ? $"Home Assistant: {message}" : F("Home Assistant hat den Befehl abgelehnt ({0}).", "Home Assistant rejected the command ({0}).", code))
{
    public string Code => code;
}
