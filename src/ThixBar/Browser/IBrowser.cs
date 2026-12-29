using Avalonia.Controls;

namespace ThixBar.Browser;

/// <summary>
/// What the browser of a window is given: the page, its data folder, a script for every page before its own, and the one origin
/// ("https://ha.local:8123") whose self-signed certificate is accepted ("": none).
/// </summary>
internal sealed record BrowserOptions(Uri Start, string DataFolder, string StartScript, string CertificateOrigin);

/// <summary>The browser engine of the platform in a control: WebView2 (Windows), WKWebView (macOS), WebKitGTK (Linux). (The same as ThixGate's website tab.)</summary>
internal interface IBrowser
{
    Control Control { get; }

    /// <summary>Starts the engine and opens the start address; throws a BusinessException when the engine is missing.</summary>
    Task StartAsync(BrowserOptions options);

    void Reload();

    void Close();
}

/// <summary>The browser of this platform (null: none – the window offers "Im Browser öffnen").</summary>
internal static class Browsers
{
    /// <summary>Tests and snapshots give their own (headless has no native view).</summary>
    public static Func<IBrowser?> Factory { get; set; } = Default;

    private static IBrowser? Default()
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
        {
            return new WebView2Browser();
        }
#endif
        return OperatingSystem.IsMacOS() ? new WebKitBrowser() : OperatingSystem.IsLinux() ? new LinuxBrowser() : null;
    }
}
