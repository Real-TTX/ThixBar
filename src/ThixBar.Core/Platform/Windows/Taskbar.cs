using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace ThixBar.Core.Platform.Windows;

/// <summary>Where the task bar is (physical pixels), on which edge, and where its notification area starts (null: not found).</summary>
public sealed record TaskbarInfo(int Left, int Top, int Right, int Bottom, TaskbarEdge Edge, int? NotifyLeft, bool IsAutoHide)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool IsHorizontal => Edge is TaskbarEdge.Bottom or TaskbarEdge.Top;
}

public enum TaskbarEdge
{
    Left = 0,
    Top = 1,
    Right = 2,
    Bottom = 3,
}

/// <summary>
/// The Windows task bar for the bar of widgets: where it is, whether it hides itself, whether a program runs in full screen, the light or dark
/// task bar of the system – and the window style the bar needs (a tool window that never takes the focus, kept above the task bar).
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class Taskbar
{
    private const int AbmGetState = 4;
    private const int AbmGetTaskbarPos = 5;
    private const int AbsAutoHide = 1;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExAppWindow = 0x40000;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoActivate = 0x10;
    private const uint SwpNoOwnerZOrder = 0x200;
    private const uint EventSystemForeground = 3;

    private static readonly IntPtr TopMost = new(-1);
    private static WinEventProc? _foregroundProc;

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);

    /// <summary>The task bar of the main screen, or null (Explorer not running).</summary>
    public static TaskbarInfo? Find()
    {
        var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>() };
        if (SHAppBarMessage(AbmGetTaskbarPos, ref data) == 0)
        {
            return null;
        }

        var state = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>() };
        var autoHide = (SHAppBarMessage(AbmGetState, ref state) & AbsAutoHide) != 0;
        int? notifyLeft = null;
        var tray = FindWindowW("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            var notify = FindWindowExW(tray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notify != IntPtr.Zero && GetWindowRect(notify, out var area) && area.Right > area.Left)
            {
                notifyLeft = area.Left;
            }
        }

        return new TaskbarInfo(data.Rect.Left, data.Rect.Top, data.Rect.Right, data.Rect.Bottom, (TaskbarEdge)data.Edge, notifyLeft, autoHide);
    }

    /// <summary>A program runs in full screen or a presentation is on (the bar steps aside).</summary>
    public static bool IsFullScreenAppRunning() =>
        SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;

    /// <summary>The task bar of the system is light (the bar shows dark text then).</summary>
    public static bool UsesLightTaskbar()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
    }

    /// <summary>A tool window that never takes the focus and has no button in the task bar.</summary>
    public static void MakeToolWindow(IntPtr window)
    {
        var style = GetWindowLongPtrW(window, GwlExStyle).ToInt64();
        style = (style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow;
        SetWindowLongPtrW(window, GwlExStyle, new IntPtr(style));
    }

    /// <summary>Puts the window above the task bar again (the task bar comes to the front whenever it is clicked).</summary>
    public static void KeepOnTop(IntPtr window) =>
        SetWindowPos(window, TopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);

    /// <summary>Calls <paramref name="changed"/> whenever another window comes to the front (on the thread that asked; it needs a message loop).</summary>
    public static IDisposable WatchForeground(Action changed)
    {
        _foregroundProc = (_, _, _, _, _, _, _) => changed();
        var hook = SetWinEventHook(EventSystemForeground, EventSystemForeground, IntPtr.Zero, _foregroundProc, 0, 0, 0);
        return new Unhook(hook);
    }

    private sealed class Unhook(IntPtr hook) : IDisposable
    {
        public void Dispose()
        {
            if (hook != IntPtr.Zero)
            {
                UnhookWinEvent(hook);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public uint Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect Rect;
        public IntPtr Param;
    }

    [LibraryImport("shell32.dll")]
    private static partial UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowW(string? className, string? windowName);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindowLongPtrW(IntPtr window, int index);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetWindowLongPtrW(IntPtr window, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWinEvent(IntPtr hook);
}
