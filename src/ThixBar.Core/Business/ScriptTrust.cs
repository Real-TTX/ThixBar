using System.Security.Cryptography;
using System.Text;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Which scripts and programs this computer runs. A widget's code travels with the cloud to every device of the account – so code is only run
/// where it was written, or after it was allowed on that computer ("Skript erlauben"). The trust is the widget's id plus the SHA-256 of the code:
/// a changed script (here or elsewhere) is a new script. An administrator can forbid scripts altogether (policy DisableScripts).
/// </summary>
public static class ScriptTrust
{
    /// <summary>
    /// The code of a widget that needs trust: its script sources, the scripts of its actions and the programs they start – in the form the
    /// business layer saves it (line ends "\n", program and arguments trimmed), so a save never mistakes old code for code written here.
    /// </summary>
    public static IReadOnlyList<string> CodeOf(Widget widget)
    {
        var code = new List<string>();
        foreach (var value in widget.Values.Where(value => value.Source == WidgetSource.Script && value.Script.Code.Trim().Length > 0))
        {
            code.Add(Normalized(value.Script.Code));
        }

        foreach (var action in widget.QuickActions.Prepend(widget.Click))
        {
            if (ProgramOf(action) is { } program)
            {
                code.Add(program);
            }
        }

        return code;
    }

    /// <summary>Every piece of code of the widget may run on this computer.</summary>
    public static bool IsTrusted(Widget widget)
    {
        var trusted = SettingsService.Get().TrustedScripts;
        return CodeOf(widget).All(code => trusted.Contains(Key(widget.Id, code)));
    }

    /// <summary>
    /// Allows every piece of code of the widget on this computer (the person wrote it here, or pressed "Skript erlauben" after reading it).
    /// Trust in older versions of the widget's code goes.
    /// </summary>
    public static void Trust(Widget widget)
    {
        var keys = CodeOf(widget).Select(code => Key(widget.Id, code)).ToHashSet();
        var prefix = $"{widget.Id:D}:";
        SettingsService.UpdateTrustedScripts(trusted => trusted.Where(key => !key.StartsWith(prefix, StringComparison.Ordinal)).Concat(keys).ToList());
    }

    /// <summary>
    /// Trusts the code of a widget saved here: what is new or changed against <paramref name="before"/> was written on this computer; what
    /// <paramref name="before"/> already had keeps its trust – none when it came from another device and was never allowed here.
    /// </summary>
    internal static void TrustWrittenHere(Widget widget, Widget? before)
    {
        var trusted = SettingsService.Get().TrustedScripts;
        var known = before is null ? [] : CodeOf(before).ToHashSet(StringComparer.Ordinal);
        var keys = CodeOf(widget)
            .Where(code => !known.Contains(code) || trusted.Contains(Key(before!.Id, code)))
            .Select(code => Key(widget.Id, code))
            .ToHashSet();
        var prefix = $"{widget.Id:D}:";
        SettingsService.UpdateTrustedScripts(current => current.Where(key => !key.StartsWith(prefix, StringComparison.Ordinal)).Concat(keys).ToList());
    }

    /// <summary>Forgets the trust of a widget (deleted here or in the cloud).</summary>
    public static void Forget(Guid widgetId)
    {
        var prefix = $"{widgetId:D}:";
        SettingsService.UpdateTrustedScripts(trusted => trusted.Where(key => !key.StartsWith(prefix, StringComparison.Ordinal)).ToList());
    }

    /// <summary>The last check before code runs: scripts allowed by policy, and this code trusted for this widget on this computer.</summary>
    public static void EnsureAllowed(Guid widgetId, string code)
    {
        AccessPolicy.EnsureScriptsAllowed();
        if (!SettingsService.Get().TrustedScripts.Contains(Key(widgetId, code)))
        {
            throw new BusinessException(T("Dieses Skript kam von einem anderen Gerät. Prüfe es und erlaube es auf diesem Computer (Widget bearbeiten › „Skript erlauben“).", "This script came from another device. Check it and allow it on this computer (Edit widget › “Allow script”)."), "Script");
        }
    }

    /// <summary>The "code" of an action: the script it runs or the program it starts (null: it runs nothing).</summary>
    internal static string? ProgramOf(WidgetAction action) => action.Kind switch
    {
        ActionKind.RunScript when action.Code.Trim().Length > 0 => Normalized(action.Code),
        ActionKind.OpenProgram when action.Target.Trim().Length > 0 => $"program:{action.Target.Trim()}\n{action.Argument.Trim()}",
        _ => null,
    };

    /// <summary>Code as WidgetService saves it: every line end "\n" – the same after a second time ("\r\r\n" too), so saving never changes it.</summary>
    internal static string Normalized(string code) => code.ReplaceLineEndings("\n");

    internal static string Key(Guid widgetId, string code) =>
        $"{widgetId:D}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Normalized(code)))).ToLowerInvariant()}";
}
