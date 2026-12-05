using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;
using ThixBar.Core.Platform;

namespace ThixBar.Core.Business;

/// <summary>
/// Runs the click and the quick actions of a widget: a web address in the browser, a program, a script, a service of Home Assistant, the guest
/// network of a FRITZ!Box (<see cref="FritzBoxActions"/>), reading the value again. Every check is here: web addresses only http(s), scripts and programs only when allowed on this computer
/// (<see cref="ScriptTrust"/>), network actions only when the policy lets widgets use the network. "Details" is the window of the app (no
/// business of this class). Returns what happened, in words.
/// </summary>
public static class ActionService
{
    public static async Task<string> RunAsync(Widget widget, WidgetAction action, CancellationToken cancellationToken = default)
    {
        switch (action.Kind)
        {
            case ActionKind.OpenUrl:
                if (!(Uri.TryCreate(action.Target, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http"))
                {
                    throw new BusinessException("Diese Aktion öffnet nur Web-Adressen (https://…).");
                }

                FileSystemActions.Open(uri.AbsoluteUri);
                return $"{uri.Host} geöffnet";
            case ActionKind.OpenProgram:
                ScriptTrust.EnsureAllowed(widget.Id, ScriptTrust.ProgramOf(action) ?? "");
                try
                {
                    FileSystemActions.Start(action.Target, action.Argument);
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    throw new BusinessException($"„{action.Target}“ ließ sich nicht starten ({exception.Message}).");
                }

                return $"{Path.GetFileName(action.Target)} gestartet";
            case ActionKind.RunScript:
                ScriptTrust.EnsureAllowed(widget.Id, ScriptTrust.ProgramOf(action) ?? "");
                ProcessResult result;
                try
                {
                    result = await ScriptRunner.RunAsync(widget, action.Shell, action.Code, TimeSpan.FromSeconds(Math.Max(20, widget.Values.Where(value => value.Source == WidgetSource.Script).Select(value => value.Script.TimeoutSeconds).DefaultIfEmpty(20).Max())),
                        WidgetEngine.ReadingOf(widget.Id)?.Text ?? "", cancellationToken);
                }
                catch (SourceException exception)
                {
                    throw new BusinessException(exception.Message);
                }

                _ = WidgetEngine.RefreshAsync(widget.Id);
                var line = result.Message.Split('\n').FirstOrDefault()?.Trim() ?? "";
                if (!result.Succeeded)
                {
                    throw new BusinessException($"Das Skript endete mit Code {result.ExitCode}{(line.Length > 0 ? $": {line}" : ".")}");
                }

                return line.Length > 0 ? line : "Skript ausgeführt";
            case ActionKind.HomeAssistantService:
                var connection = HomeAssistantConnectionOf(widget, action);
                var entity = action.Argument.Length > 0 ? action.Argument : FittingEntityOf(widget, action.Target);
                try
                {
                    await HomeAssistantClient.CallServiceAsync(connection, ConnectionService.SecretOf(connection.Id), action.Target, entity, cancellationToken);
                }
                catch (SourceException exception)
                {
                    throw new BusinessException(exception.Message);
                }

                await Task.Delay(400, cancellationToken);
                _ = WidgetEngine.RefreshAsync(widget.Id);
                return $"{action.Target} ausgeführt";
            case ActionKind.ToggleEntity:
                var switched = EntityToSwitch(widget, action);
                await HomeAssistantEntities.ToggleAsync(switched, cancellationToken);
                await Task.Delay(300, cancellationToken);
                _ = WidgetEngine.RefreshAsync(widget.Id);
                return $"{switched.Name} geschaltet";
            case ActionKind.FritzBoxGuestNetwork:
                var fritzBox = WidgetService.FritzBoxOf(widget, action);
                if (fritzBox == Guid.Empty)
                {
                    throw new BusinessException("Für diese Aktion fehlt eine FRITZ!Box-Datenquelle (Datenquellen › Neue Datenquelle).");
                }

                var done = await FritzBoxActions.SetGuestNetworkAsync(fritzBox, FritzBoxActions.Wanted(action.Target), cancellationToken);
                await Task.Delay(300, cancellationToken);
                _ = WidgetEngine.RefreshAsync(widget.Id);
                return done;
            case ActionKind.Refresh:
                await WidgetEngine.RefreshAsync(widget.Id);
                return "Aktualisiert";
            default:
                return "";
        }
    }

    /// <summary>The Home Assistant of an action: its own data source, else the one of the widget's first Home Assistant value, else the only one there is.</summary>
    private static Connection HomeAssistantConnectionOf(Widget widget, WidgetAction action)
    {
        if (ConnectionService.Get(WidgetService.HomeAssistantOf(widget, action)) is { Kind: ConnectionKind.HomeAssistant } own)
        {
            return own;
        }

        var all = ConnectionService.OfKind(ConnectionKind.HomeAssistant);
        return all.Count switch
        {
            1 => all[0],
            0 => throw new BusinessException("Für diese Aktion fehlt eine Home-Assistant-Datenquelle (Datenquellen › Neue Datenquelle)."),
            _ => throw new BusinessException("Es gibt mehrere Home-Assistant-Datenquellen: wähle die der Aktion."),
        };
    }

    /// <summary>
    /// The entity a service without one of its own acts on: the widget's first entity whose domain fits the service ("light.toggle" – a light;
    /// "homeassistant.toggle" / turn_on / turn_off / update_entity – any). Services that act on no entity get none: "automation.reload",
    /// every "….reload…", "homeassistant.restart", "check_config" …
    /// </summary>
    private static string FittingEntityOf(Widget widget, string service)
    {
        var dot = service.IndexOf('.');
        var (domain, name) = dot > 0 ? (service[..dot], service[(dot + 1)..]) : (service, "");
        var actsOnEntity = domain == "homeassistant"
            ? name is "turn_on" or "turn_off" or "toggle" or "update_entity"
            : !name.StartsWith("reload", StringComparison.Ordinal);
        if (!actsOnEntity)
        {
            return "";
        }

        return widget.Values
            .Where(value => value is { Source: WidgetSource.HomeAssistant, HomeAssistant.Mode: HomeAssistantMode.State } && value.HomeAssistant.Entities.Count > 0)
            .Select(value => value.HomeAssistant.Entities[0])
            .FirstOrDefault(entity => domain == "homeassistant" || entity.Split('.')[0] == domain) ?? "";
    }

    /// <summary>
    /// The entity a click switches: the one the action names, else the widget's first switchable one – with its state from the last reading
    /// (a lock or a cover switches by its state).
    /// </summary>
    private static EntityState EntityToSwitch(Widget widget, WidgetAction action)
    {
        var entityId = action.Argument.Length > 0 ? action.Argument : widget.Values.FirstOrDefault(WidgetService.IsHomeAssistantSwitch)?.HomeAssistant.Entities[0] ?? "";
        if (entityId.Length == 0)
        {
            throw new BusinessException("Dieses Widget hat keine Entität zum Schalten.");
        }

        var known = WidgetEngine.ReadingOf(widget.Id)?.Values.SelectMany(value => value.Entities).FirstOrDefault(entity => entity.EntityId == entityId);
        return known ?? new EntityState { ConnectionId = HomeAssistantConnectionOf(widget, action).Id, EntityId = entityId, Name = entityId };
    }
}
