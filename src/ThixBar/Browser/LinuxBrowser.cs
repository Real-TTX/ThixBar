using Avalonia.Controls;
using ThixBar.Core.Models;

namespace ThixBar.Browser;

/// <summary>The browser of a window on Linux: WebKitGTK.</summary>
internal sealed class LinuxBrowser : IBrowser
{
    private readonly LinuxWebView _view = new();

    public Control Control => _view;

    public async Task StartAsync(BrowserOptions options)
    {
        if (LinuxWebView.Missing is not null)
        {
            throw new BusinessException(T("Dafür fehlt WebKitGTK 4.1 (Debian und Ubuntu: libwebkit2gtk-4.1-0).", "WebKitGTK 4.1 is missing for this (Debian and Ubuntu: libwebkit2gtk-4.1-0)."));
        }

        await _view.StartAsync(new LinuxWebOptions(options.DataFolder) { StartScript = options.StartScript, CertificateOrigin = options.CertificateOrigin });
        _view.Navigate(options.Start);
    }

    public void Reload() => _view.Reload();

    public void Close()
    {
        // the view goes with its control
    }
}
