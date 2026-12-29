using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Runs the scripts of widgets and actions: PowerShell (Windows PowerShell 5.1 or PowerShell 7), PowerShell 7 on macOS, zsh on macOS / cmd on
/// Windows. The script goes into a file of its own (UTF-8; PowerShell is told to answer in UTF-8), runs without a window with a time limit and
/// the variables THIXBAR_WIDGET, THIXBAR_WIDGET_ID and THIXBAR_LAST, and is deleted afterwards. Its output becomes the widget:
/// plain text (a number in it is the value) or JSON (text, value, value2, unit, status, icon, color, tooltip, details).
/// Before anything runs: the policy and the trust of this computer (<see cref="ScriptTrust"/>).
/// </summary>
public static partial class ScriptRunner
{
    /// <summary>The output a script may give (more is cut).</summary>
    public const int MaxOutput = 64 * 1024;

    internal static async Task<IReadOnlyList<SourceValue>> ReadAsync(Widget widget, ScriptSourceOptions options, CancellationToken cancellationToken, bool codeWrittenHere = false)
    {
        if (codeWrittenHere)
        {
            AccessPolicy.EnsureScriptsAllowed();
        }
        else
        {
            ScriptTrust.EnsureAllowed(widget.Id, ScriptTrust.Normalized(options.Code));
        }

        var last = WidgetEngine.ReadingOf(widget.Id)?.Text ?? "";
        var result = await RunAsync(widget, options.Shell, options.Code, TimeSpan.FromSeconds(options.TimeoutSeconds), last, cancellationToken);
        if (!result.Succeeded)
        {
            var message = FirstLine(result.Error.Trim().Length > 0 ? result.Error : result.Output);
            throw new SourceException(F("Das Skript endete mit Code {0}", "The script ended with code {0}", result.ExitCode) + (message.Length > 0 ? $": {message}" : "."));
        }

        return ParseOutputs(result.Output);
    }

    /// <summary>Runs a script of a widget (its source or an action) – the caller checked the trust.</summary>
    internal static async Task<ProcessResult> RunAsync(Widget widget, ScriptShell shell, string code, TimeSpan timeout, string lastValue, CancellationToken cancellationToken)
    {
        var (program, arguments, extension, prelude) = Interpreter(shell);
        var folder = Path.Combine(AppPaths.DataDirectory, "scripts");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{widget.Id:N}-{Guid.NewGuid():N}{extension}");
        // exactly the code whose hash is trusted: every line end as "\n" (a lone "\r" would be one line for zsh but two for the trust)
        var text = prelude + ScriptTrust.Normalized(code);
        if (extension == ".cmd")
        {
            text = text.Replace("\n", "\r\n");
        }

        await File.WriteAllTextAsync(file, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: extension == ".ps1"), cancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var environment = new Dictionary<string, string>
            {
                ["THIXBAR_WIDGET"] = widget.Name,
                ["THIXBAR_WIDGET_ID"] = widget.Id.ToString("D"),
                ["THIXBAR_LAST"] = lastValue,
            };
            var result = await ProcessRunner.RunAsync(program, [.. arguments, file], environment: environment, workingDirectory: folder, cancellationToken: limit.Token);
            return result.Output.Length > MaxOutput ? result with { Output = result.Output[..MaxOutput] } : result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SourceException(F("Das Skript lief länger als {0:0} Sekunden und wurde beendet.", "The script ran longer than {0:0} seconds and was stopped.", timeout.TotalSeconds));
        }
        finally
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // still held by a process that is ending: the next start cleans up
            }
        }
    }

    /// <summary>Leftover script files of a run that ended abruptly (at start).</summary>
    public static void CleanUp()
    {
        var folder = Path.Combine(AppPaths.DataDirectory, "scripts");
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(folder))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // in use
            }
        }
    }

    /// <summary>What a script printed, as its first value (tests and the hint of the form).</summary>
    public static SourceValue ParseOutput(string output) => ParseOutputs(output)[0];

    /// <summary>
    /// What a script printed, as values: JSON with its fields (also "value2", or a list "values" – one value each), or the first line of text
    /// (a number in it is the value).
    /// </summary>
    public static IReadOnlyList<SourceValue> ParseOutputs(string output)
    {
        var trimmed = output.Trim();
        if (trimmed.StartsWith('{') && TryParseJson(trimmed) is { Count: > 0 } json)
        {
            return json;
        }

        var line = FirstLine(trimmed);
        var match = NumberWithUnit().Match(line);
        if (match.Success && WidgetFormat.ParseNumber(match.Groups["number"].Value) is { } value)
        {
            var decimals = match.Groups["number"].Value.Split('.', ',') is { Length: > 1 } parts ? Math.Min(parts[^1].Length, 2) : 0;
            return [new SourceValue { Value = value, Unit = match.Groups["unit"].Value, Text = line, DefaultFormat = "{value} {unit}", DefaultDecimals = decimals, Icon = "terminal" }];
        }

        return [new SourceValue { Text = line, DefaultFormat = "{text}", Icon = "terminal", Tooltip = trimmed.Length > line.Length ? Shorten(trimmed, 400) : "" }];
    }

    private static List<SourceValue>? TryParseJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.TryGetProperty("values", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                return list.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).Take(12).Select(item => ValueOf(item, root)).ToList();
            }

            var first = ValueOf(root, root);
            if (root.TryGetProperty("value2", out var second) && JsonPath.NumberOf(second) is { } number)
            {
                return [first, first with { Value = number, Text = "", Label = "", Details = [], Color = null, DefaultFormat = "{value} {unit}" }];
            }

            return [first];
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>One value of the JSON of a script (the fields it lacks come from the whole answer: unit, status, icon).</summary>
    private static SourceValue ValueOf(JsonElement element, JsonElement root)
    {
        string Get(string name) => element.TryGetProperty(name, out var value) ? JsonPath.TextOf(value)
            : name is "unit" or "icon" or "status" && root.TryGetProperty(name, out var shared) ? JsonPath.TextOf(shared) : "";
        double? Number(string name) => element.TryGetProperty(name, out var value) ? JsonPath.NumberOf(value) : null;
        var details = new List<ReadingDetail>();
        if (element.TryGetProperty("details", out var detailElement) && detailElement.ValueKind == JsonValueKind.Object)
        {
            details.AddRange(detailElement.EnumerateObject().Take(20).Select(property => new ReadingDetail(property.Name, JsonPath.TextOf(property.Value))));
        }

        var text = Get("text");
        var decimals = element.TryGetProperty("value", out var raw) && raw.ValueKind == JsonValueKind.Number && raw.GetRawText().Split('.') is { Length: 2 } parts ? Math.Min(parts[1].Length, 2) : 0;
        return new SourceValue
        {
            Label = Shorten(Get("label"), 40),
            Text = Shorten(text, 80),
            Value = Number("value"),
            Min = Number("min"),
            Max = Number("max"),
            Unit = Get("unit"),
            Status = Get("status").ToLowerInvariant() switch
            {
                "ok" or "success" or "green" => WidgetStatus.Ok,
                "warning" or "warn" or "amber" => WidgetStatus.Warning,
                "critical" or "error" or "failed" or "red" => WidgetStatus.Critical,
                _ => null,
            },
            Icon = Get("icon"),
            Color = ColorByName(Get("color")),
            Tooltip = Get("tooltip"),
            Details = details,
            DefaultFormat = text.Length > 0 ? "{text}" : "{value} {unit}",
            DefaultDecimals = decimals,
        };
    }

    /// <summary>A colour by its English or German name ("green", "grün", "accent") or a hex value ("#FF8800").</summary>
    public static WidgetColor? ColorByName(string name) => WidgetColor.TryParse(name, out var color) ? color : null;

    /// <summary>The program, its arguments, the extension of the script file and what goes before the script.</summary>
    private static (string Program, string[] Arguments, string Extension, string Prelude) Interpreter(ScriptShell shell)
    {
        const string powerShellPrelude = "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $OutputEncoding = [System.Text.Encoding]::UTF8\n";
        string[] powerShellArguments = ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File"];
        switch (shell)
        {
            case ScriptShell.PowerShell when OperatingSystem.IsWindows():
                var windowsPowerShell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
                return (File.Exists(windowsPowerShell) ? windowsPowerShell : FindPwsh(), powerShellArguments, ".ps1", powerShellPrelude);
            case ScriptShell.PowerShell or ScriptShell.Pwsh:
                return (FindPwsh(), powerShellArguments, ".ps1", powerShellPrelude);
            default:
                return OperatingSystem.IsWindows()
                    ? (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), ["/d", "/q", "/c"], ".cmd", "@chcp 65001 >nul\n")
                    : (OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/bash", [], ".sh", "");
        }
    }

    private static string FindPwsh() =>
        ProcessRunner.Find("pwsh", "/usr/local/bin/pwsh", "/opt/homebrew/bin/pwsh", @"C:\Program Files\PowerShell\7\pwsh.exe")
        ?? throw new SourceException(OperatingSystem.IsMacOS()
            ? T("PowerShell 7 ist auf diesem Mac nicht installiert (brew install powershell) – oder nimm die Shell (zsh).", "PowerShell 7 is not installed on this Mac (brew install powershell) – or use the shell (zsh).")
            : T("PowerShell 7 (pwsh) ist auf diesem Computer nicht installiert.", "PowerShell 7 (pwsh) is not installed on this computer."));

    private static string FirstLine(string text) => text.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) is { } line ? Shorten(line, 120) : "";

    private static string Shorten(string text, int length) => text.Length > length ? text[..length] + "…" : text;

    [GeneratedRegex(@"^(?<number>-?\d[\d.,]*)\s*(?<unit>[^\d\s][^\s]{0,7})?$")]
    private static partial Regex NumberWithUnit();
}
