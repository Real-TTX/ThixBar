using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// Reading and changing the settings of this computer. Every change is checked here (values, policy) before it is
/// saved; the UI only offers. <see cref="Changed"/> tells the app (theme, bar, tray) what is new.
/// </summary>
public static class SettingsService
{
    public const double MinFontSize = 9;
    public const double MaxFontSize = 18;

    /// <summary>The largest distance of the bar from its end (physical pixels: wider than any screen, so a drag is never cut).</summary>
    public const int MaxPlacementOffset = 16384;

    /// <summary>Raised after every saved change (any thread).</summary>
    public static event EventHandler<AppSettings>? Changed;

    public static AppSettings Get() => SettingsStore.Read();

    /// <summary>Changes general settings (not the cloud connection: <see cref="SyncService"/>; not the secrets: <see cref="SecretService"/>).</summary>
    public static AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AccessPolicy.EnsureConfigurationEditable();
        var current = SettingsStore.Read();
        var changed = change(current);
        var next = changed with
        {
            Cloud = current.Cloud,
            ProtectedSecrets = current.ProtectedSecrets,
            TrustedScripts = current.TrustedScripts,
            HiddenWidgets = current.HiddenWidgets,
        };
        Validate(next);
        return Save(_ => next);
    }

    /// <summary>The modes of the main window that are remembered (MatDesktop's MatWindowMode): never minimised.</summary>
    private static readonly HashSet<string> WindowModes = new(StringComparer.Ordinal) { "Normal", "Maximized", "FullScreen" };

    /// <summary>Things the app remembers by itself (window place, size and mode, menu): no configuration lock.</summary>
    public static AppSettings Remember(Func<AppSettings, AppSettings> change)
    {
        var current = SettingsStore.Read();
        var next = change(current);
        return Save(_ => current with
        {
            WindowWidth = Math.Clamp(next.WindowWidth, 720, 4000),
            WindowHeight = Math.Clamp(next.WindowHeight, 480, 3000),
            WindowX = next.WindowX,
            WindowY = next.WindowY,
            WindowMode = WindowModes.Contains(next.WindowMode) ? next.WindowMode : "Normal",
            IsSidebarCollapsed = next.IsSidebarCollapsed,
        });
    }

    /// <summary>The cloud part (only <see cref="SyncService"/>).</summary>
    internal static AppSettings UpdateCloud(Func<CloudSettings, CloudSettings> change) =>
        Save(settings => settings with { Cloud = change(settings.Cloud) });

    /// <summary>The protected secrets (only <see cref="SecretService"/>).</summary>
    internal static AppSettings UpdateSecrets(Func<IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>> change) =>
        Save(settings => settings with { ProtectedSecrets = change(settings.ProtectedSecrets) });

    /// <summary>The scripts this computer trusts (only <see cref="ScriptTrust"/>).</summary>
    internal static AppSettings UpdateTrustedScripts(Func<IReadOnlyList<string>, IReadOnlyList<string>> change) =>
        Save(settings => settings with { TrustedScripts = change(settings.TrustedScripts) });

    /// <summary>The widgets hidden on this computer (only <see cref="WidgetService"/>).</summary>
    internal static AppSettings UpdateHiddenWidgets(Func<IReadOnlyList<Guid>, IReadOnlyList<Guid>> change) =>
        Save(settings => settings with { HiddenWidgets = change(settings.HiddenWidgets) });

    private static AppSettings Save(Func<AppSettings, AppSettings> change)
    {
        var saved = SettingsStore.Update(change);
        Changed?.Invoke(null, saved);
        return saved;
    }

    private static void Validate(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.Theme) || !Enum.IsDefined(settings.Placement) || !Enum.IsDefined(settings.Style))
        {
            throw new BusinessException(T("Diese Auswahl gibt es nicht.", "This choice doesn’t exist."));
        }

        if (settings.FontSize is < MinFontSize or > MaxFontSize || double.IsNaN(settings.FontSize))
        {
            throw new BusinessException(F("Die Schriftgröße liegt zwischen {0:0} und {1:0} Punkt.", "The font size is between {0:0} and {1:0} points.", MinFontSize, MaxFontSize), nameof(AppSettings.FontSize));
        }

        if (settings.Spacing is < 0 or > 40 || double.IsNaN(settings.Spacing))
        {
            throw new BusinessException(T("Der Abstand liegt zwischen 0 und 40 Pixel.", "The spacing is between 0 and 40 pixels."), nameof(AppSettings.Spacing));
        }

        if (settings.PlacementOffset is < 0 or > MaxPlacementOffset)
        {
            throw new BusinessException(F("Der Abstand liegt zwischen 0 und {0} Pixel.", "The offset is between 0 and {0} pixels.", MaxPlacementOffset), nameof(AppSettings.PlacementOffset));
        }
    }
}
