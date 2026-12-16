using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using ThixBar.Core.Models;

namespace ThixBar.Browser;

/// <summary>
/// The browser on macOS: WKWebView (Safari's engine) as a native view, driven through the Objective-C runtime – no binding library. Its data
/// store is not persistent: nothing it is given (the sign-in of Home Assistant) stays on the disk. The start script is a user script at the start
/// of every page. A self-signed certificate is not accepted (that needs a WebKit delegate this host does not have) – the window says so.
/// (From ThixGate's website tab.)
/// </summary>
internal sealed class WebKitBrowser : NativeControlHost, IBrowser
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    private readonly TaskCompletionSource<IntPtr> _view = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IntPtr _webView;
    private IntPtr _configuration;

    public Control Control => this;

    public async Task StartAsync(BrowserOptions options)
    {
        await _view.Task;
        if (_webView == IntPtr.Zero)
        {
            throw new BusinessException(T("WebKit startet auf diesem Mac nicht – „Im Browser öffnen“ zeigt das Dashboard.", "WebKit does not start on this Mac – “Open in browser” shows the dashboard."));
        }

        AddStartScript(options.StartScript);

        var url = Send(Class("NSURL"), Selector("URLWithString:"), NSString(options.Start.ToString()));
        var request = Send(Class("NSURLRequest"), Selector("requestWithURL:"), url);
        Send(_webView, Selector("loadRequest:"), request);
    }

    public void Reload() => Call("reload");

    public void Close() => Call("stopLoading");

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        NativeLibrary.TryLoad("/System/Library/Frameworks/WebKit.framework/WebKit", out _);
        var configuration = Send(Send(Class("WKWebViewConfiguration"), Selector("alloc")), Selector("init"));
        var store = Send(Class("WKWebsiteDataStore"), Selector("nonPersistentDataStore"));
        if (store != IntPtr.Zero)
        {
            SendVoid(configuration, Selector("setWebsiteDataStore:"), store);
        }

        _configuration = configuration;
        _webView = SendRect(Send(Class("WKWebView"), Selector("alloc")), Selector("initWithFrame:configuration:"), new CGRect(0, 0, 480, 640), configuration);
        _view.TrySetResult(_webView);
        return new PlatformHandle(_webView, "NSView");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        Close();
        Send(control.Handle, Selector("release"));
        _webView = IntPtr.Zero;
    }

    /// <summary>The script that runs at the start of every page (added before the first page loads).</summary>
    private void AddStartScript(string script)
    {
        if (_configuration == IntPtr.Zero || script.Length == 0)
        {
            return;
        }

        var controller = Send(_configuration, Selector("userContentController"));
        var userScript = SendScript(Send(Class("WKUserScript"), Selector("alloc")), Selector("initWithSource:injectionTime:forMainFrameOnly:"), NSString(script), 0, true);
        Send(controller, Selector("addUserScript:"), userScript);
    }

    private void Call(string selector)
    {
        if (_webView != IntPtr.Zero)
        {
            Send(_webView, Selector(selector));
        }
    }

    private static IntPtr NSString(string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text + "\0");
        var pointer = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
            return Send(Class("NSString"), Selector("stringWithUTF8String:"), pointer);
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static IntPtr Class(string name) => objc_getClass(name);

    private static IntPtr Selector(string name) => sel_registerName(name);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct CGRect(double X, double Y, double Width, double Height);

    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(string name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendScript(IntPtr receiver, IntPtr selector, IntPtr source, nint injectionTime, [MarshalAs(UnmanagedType.I1)] bool forMainFrameOnly);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendRect(IntPtr receiver, IntPtr selector, CGRect rect, IntPtr argument);
}
