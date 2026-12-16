#if WINDOWS
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Microsoft.Web.WebView2.Core;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Browser;

/// <summary>
/// The browser on Windows: WebView2 (Edge's engine, on every Windows 10/11) in a child window, InPrivate – nothing it is given (the sign-in of
/// Home Assistant) stays on the disk. The start script runs on every page before the page's own; a certificate error is accepted only for the
/// origin of the data source when it says so; a new window of the same origin opens in the view, a link the person clicks to elsewhere in the
/// system's browser, anything else not at all. (From ThixGate's website tab.)
/// </summary>
internal sealed class WebView2Browser : NativeControlHost, IBrowser
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;

    private readonly TaskCompletionSource<IntPtr> _window = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _hwnd;
    private CoreWebView2Controller? _controller;

    public WebView2Browser()
    {
        SizeChanged += (_, _) => Fit();
    }

    public Control Control => this;

    /// <summary>The first page finished loading (true) or failed (false) - the self test waits for it.</summary>
    public Task<bool> FirstPage => _loaded.Task;

    /// <summary>The version of the WebView2 runtime (the self test reports it).</summary>
    public string EngineVersion { get; private set; } = "";

    public async Task StartAsync(BrowserOptions options)
    {
        var hwnd = await _window.Task;
        try
        {
            Directory.CreateDirectory(options.DataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, options.DataFolder);
            EngineVersion = environment.BrowserVersionString;
            var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
            controllerOptions.IsInPrivateModeEnabled = true;
            _controller = await environment.CreateCoreWebView2ControllerAsync(hwnd, controllerOptions);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or COMException or ArgumentException or InvalidOperationException)
        {
            Log.Warning($"WebView2: {exception.Message}");
            throw new BusinessException(T("Der Browser von Windows (WebView2) fehlt oder startet nicht – „Im Browser öffnen“ zeigt das Dashboard.",
                "The browser of Windows (WebView2) is missing or does not start – “Open in browser” shows the dashboard."));
        }

        var core = _controller.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        var startOrigin = options.Start.GetLeftPart(UriPartial.Authority);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) || target.Scheme is not ("http" or "https"))
            {
                return;
            }

            if (string.Equals(target.GetLeftPart(UriPartial.Authority), startOrigin, StringComparison.OrdinalIgnoreCase))
            {
                core.Navigate(target.AbsoluteUri);
            }
            else if (e.IsUserInitiated)
            {
                ThixBar.Core.Platform.FileSystemActions.Open(target.AbsoluteUri);
            }
        };
        core.ServerCertificateErrorDetected += (_, e) =>
        {
            if (options.CertificateOrigin.Length > 0 && Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var uri)
                && string.Equals(uri.GetLeftPart(UriPartial.Authority), options.CertificateOrigin, StringComparison.OrdinalIgnoreCase))
            {
                e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            }
        };
        core.NavigationCompleted += (_, e) => _loaded.TrySetResult(e.IsSuccess);
        if (options.StartScript.Length > 0)
        {
            await core.AddScriptToExecuteOnDocumentCreatedAsync(options.StartScript);
        }

        Fit();
        _controller.IsVisible = true;
        core.Navigate(options.Start.ToString());
    }

    public void Reload() => _controller?.CoreWebView2.Reload();

    public void Close()
    {
        _controller?.Close();
        _controller = null;
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = CreateWindowEx(0, "Static", "", WsChild | WsVisible | WsClipChildren, 0, 0, 100, 100, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        _window.TrySetResult(_hwnd);
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Close();
        DestroyWindow(control.Handle);
        _hwnd = IntPtr.Zero;
    }

    private void Fit()
    {
        if (_controller is null || _hwnd == IntPtr.Zero)
        {
            return;
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, (int)(Bounds.Width * scale), (int)(Bounds.Height * scale));
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);
}
#endif
