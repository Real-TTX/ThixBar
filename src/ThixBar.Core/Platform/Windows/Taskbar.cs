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
    private const int AbmNew = 0;
    private const int AbmRemove = 1;
    private const int AbmGetState = 4;
    private const int AbnFullScreenApp = 2;
    private const uint AppBarMessage = 0x8000 + 0x2B7; // WM_APP + n: what Explorer sends a registered app bar
    private const int AbsAutoHide = 1;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsMinimizeBox = 0x20000;
    private const long WsMaximizeBox = 0x10000;
    private const long WsSysMenu = 0x80000;
    private const long WsCaption = 0xC00000;
    private const int SwShowNoActivate = 4;
    private const int SwShowNa = 8;
    private const uint MonitorDefaultToPrimary = 1;
    private const int DwmCloaked = 14;
    private const int DwmExcludedFromPeek = 12;
    private const uint GwHwndPrev = 3;
    private const int QunsRunningD3DFullScreen = 3;
    private const int QunsPresentationMode = 4;

    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExAppWindow = 0x40000;
    private const long WsExTopMost = 0x8;
    private const uint SwpNoSize = 0x1;
    private const uint SwpNoMove = 0x2;
    private const uint SwpNoActivate = 0x10;
    private const uint SwpNoOwnerZOrder = 0x200;
    private const uint EventSystemForeground = 3;

    private static readonly IntPtr TopMost = new(-1);
    private static WinEventProc? _foregroundProc;
    private static IntPtr _tray;
    private static volatile bool _autoHide;
    private static long _autoHideAsked;
    private static int _askingAutoHide;
    private static readonly Lock AppBarGate = new();
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr window, int objectId, int childId, uint thread, uint time);

    /// <summary>
    /// The task bar of the main screen, or null (Explorer not running) – read without asking Explorer (its window's place and its screen: the bar
    /// never waits for an Explorer that hangs, e.g. while a remote session ends). Whether it hides itself is asked in the background.
    /// </summary>
    public static TaskbarInfo? Find()
    {
        var tray = FindWindowW("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out var rect) || rect.Right <= rect.Left || rect.Bottom <= rect.Top)
        {
            return null;
        }

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(tray, MonitorDefaultToPrimary), ref info))
        {
            return null;
        }

        // the edge it sits at: a wide bar at the top or the bottom, a tall one at the left or the right
        var screen = info.Monitor;
        var edge = rect.Right - rect.Left >= rect.Bottom - rect.Top
            ? Math.Abs(rect.Top - screen.Top) < Math.Abs(screen.Bottom - rect.Bottom) ? TaskbarEdge.Top : TaskbarEdge.Bottom
            : Math.Abs(rect.Left - screen.Left) < Math.Abs(screen.Right - rect.Right) ? TaskbarEdge.Left : TaskbarEdge.Right;
        int? notifyLeft = null;
        var notify = FindWindowExW(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        if (notify != IntPtr.Zero && GetWindowRect(notify, out var area) && area.Right > area.Left)
        {
            notifyLeft = area.Left;
        }

        AskAutoHide();
        return new TaskbarInfo(rect.Left, rect.Top, rect.Right, rect.Bottom, edge, notifyLeft, _autoHide);
    }

    /// <summary>Whether the task bar hides itself – asked of Explorer on a thread of its own, at most every few seconds (it may not answer at once).</summary>
    private static void AskAutoHide()
    {
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _autoHideAsked) < 3000 || Interlocked.Exchange(ref _askingAutoHide, 1) == 1)
        {
            return;
        }

        Interlocked.Exchange(ref _autoHideAsked, now);
        ThreadPool.UnsafeQueueUserWorkItem(_ =>
        {
            try
            {
                var state = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>() };
                _autoHide = (SHAppBarMessage(AbmGetState, ref state) & AbsAutoHide) != 0;
            }
            finally
            {
                Interlocked.Exchange(ref _askingAutoHide, 0);
            }
        }, null);
    }

    /// <summary>
    /// Asks Explorer to tell this window when a program goes into or out of full screen (ABN_FULLSCREENAPP, what every app bar gets). The window
    /// reserves no place of its own. In the background: the call waits for Explorer.
    /// </summary>
    public static void RegisterAppBar(IntPtr window) => ThreadPool.UnsafeQueueUserWorkItem(_ => SendAppBar(AbmNew, window), null);

    /// <summary>Takes the registration back (the bar ends) – waits only a moment for an Explorer that hangs.</summary>
    public static void UnregisterAppBar(IntPtr window) => Task.Run(() => SendAppBar(AbmRemove, window)).Wait(500);

    /// <summary>The message is Explorer saying that a program went into or out of full screen.</summary>
    public static bool IsFullScreenNotice(uint message, IntPtr wParam) => message == AppBarMessage && wParam == AbnFullScreenApp;

    /// <summary>The message says that Explorer started again: it forgot every app bar.</summary>
    public static bool IsTaskbarCreated(uint message) => TaskbarCreated != 0 && message == TaskbarCreated;

    private static void SendAppBar(uint message, IntPtr window)
    {
        lock (AppBarGate)
        {
            var data = new AppBarData { Size = (uint)Marshal.SizeOf<AppBarData>(), Window = window, CallbackMessage = AppBarMessage };
            SHAppBarMessage(message, ref data);
        }
    }

    /// <summary>
    /// Windows put the task bar behind a program in full screen: it takes "always on top" from the task bar while such a program is on its screen –
    /// also when another window has the focus (a second screen) and for a game that keeps the style of a title bar – and a window above the task bar
    /// covers that screen. Cheap while the task bar is on top as usual.
    /// </summary>
    public static bool IsBehindFullScreen()
    {
        var tray = FindWindowW("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || (GetWindowLongPtrW(tray, GwlExStyle).ToInt64() & WsExTopMost) != 0)
        {
            return false;
        }

        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(MonitorFromWindow(tray, MonitorDefaultToPrimary), ref info))
        {
            return false;
        }

        var steps = 0;
        for (var above = GetWindow(tray, GwHwndPrev); above != IntPtr.Zero && steps < 1024; above = GetWindow(above, GwHwndPrev), steps++)
        {
            if (IsProgramOver(above, info.Monitor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A window a person sees that covers the whole screen: not ThixBar's, not hidden or cloaked, no overlay, not a part of the shell.</summary>
    private static bool IsProgramOver(IntPtr window, Rect screen)
    {
        if (!IsWindowVisible(window) || IsIconic(window) || !GetWindowRect(window, out var rect)
            || !TaskbarSpace.Covers(new TaskbarSpan(rect.Left, rect.Right), rect.Top, rect.Bottom, new TaskbarSpan(screen.Left, screen.Right), screen.Top, screen.Bottom))
        {
            return false;
        }

        return GetWindowThreadProcessId(window, out var process) != 0 && process != (uint)Environment.ProcessId
               && !(DwmGetWindowAttribute(window, DwmCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
               && !TaskbarSpace.IsOverlay(GetWindowLongPtrW(window, GwlExStyle).ToInt64())
               && !TaskbarSpace.NotFullScreen.Contains(ClassOf(window));
    }

    /// <summary>
    /// A program runs in full screen on the screen of the task bar (a game, a video, a presentation – the bar steps aside): Windows put the task bar
    /// behind it (<see cref="IsBehindFullScreen"/>), says a Direct3D program or a presentation runs, or the window in front covers that whole screen.
    /// Not the desktop (Win+D or a click on it: Windows' own "busy" counts it as full screen), not the shell, not ThixBar itself, not a hidden or
    /// cloaked window, not a program on another screen.
    /// </summary>
    public static bool IsFullScreenAppRunning()
    {
        var state = SHQueryUserNotificationState(out var quns) == 0 ? quns : 0;
        if (state == QunsPresentationMode)
        {
            return true; // the person turned on presentation mode
        }

        if (IsBehindFullScreen())
        {
            return true;
        }

        var window = GetForegroundWindow();
        if (window == IntPtr.Zero || !IsWindowVisible(window) || IsIconic(window))
        {
            return false;
        }

        if (GetWindowThreadProcessId(window, out var process) == 0 || process == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (DwmGetWindowAttribute(window, DwmCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        // an overlay over the whole screen (click-through, never activated) is no program in full screen
        if (TaskbarSpace.IsOverlay(GetWindowLongPtrW(window, GwlExStyle).ToInt64()))
        {
            return false;
        }

        // the screen the task bar is on: a video in full screen on the second screen leaves the bar alone (a window over several screens counts)
        var tray = FindWindowW("Shell_TrayWnd", null);
        var screen = MonitorFromWindow(tray != IntPtr.Zero ? tray : window, MonitorDefaultToPrimary);
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(screen, ref info) || !GetWindowRect(window, out var rect))
        {
            return false;
        }

        var windowClass = ClassOf(window);
        var monitor = info.Monitor;
        if (state == QunsRunningD3DFullScreen)
        {
            // a game in exclusive full screen: when it is in front on the task bar's screen (its size may be odd while it switches modes)
            return !TaskbarSpace.NotFullScreen.Contains(windowClass)
                   && rect.Left < monitor.Right && rect.Right > monitor.Left && rect.Top < monitor.Bottom && rect.Bottom > monitor.Top;
        }

        // a window with a title bar is never full screen (maximized under a task bar that hides itself it covers the screen, too)
        var framed = (GetWindowLongPtrW(window, GwlStyle).ToInt64() & WsCaption) == WsCaption;
        return TaskbarSpace.IsFullScreen(windowClass, framed, new TaskbarSpan(rect.Left, rect.Right), rect.Top, rect.Bottom,
            new TaskbarSpan(monitor.Left, monitor.Right), monitor.Top, monitor.Bottom);
    }

    /// <summary>The window is on the screen (not minimized, not hidden) – the cheap check before <see cref="EnsureShown"/>.</summary>
    public static bool IsShown(IntPtr window) => IsWindowVisible(window) && !IsIconic(window);

    /// <summary>
    /// Shows the bar again when the system minimized or hid it (Win+D, Win+M, "minimize all") – without taking the focus – and keeps its style free of
    /// what lets the system minimize it. True when it had to.
    /// </summary>
    public static bool EnsureShown(IntPtr window)
    {
        var style = GetWindowLongPtrW(window, GwlStyle).ToInt64();
        if ((style & (WsMinimizeBox | WsMaximizeBox | WsSysMenu)) != 0)
        {
            SetWindowLongPtrW(window, GwlStyle, new IntPtr(style & ~(WsMinimizeBox | WsMaximizeBox | WsSysMenu)));
        }

        if (IsIconic(window))
        {
            ShowWindow(window, SwShowNoActivate);
            return true;
        }

        if (!IsWindowVisible(window))
        {
            ShowWindow(window, SwShowNa);
            return true;
        }

        return false;
    }

    private static unsafe string ClassOf(IntPtr window)
    {
        var name = stackalloc char[128];
        var length = GetClassNameW(window, name, 128);
        return length > 0 ? new string(name, 0, length) : "";
    }

    /// <summary>The task bar of the system is light (the bar shows dark text then).</summary>
    public static bool UsesLightTaskbar()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
    }

    /// <summary>
    /// A tool window that never takes the focus, has no button in the task bar and stays visible while the desktop is peeked at (the corner
    /// "Desktop anzeigen" fades every other window).
    /// </summary>
    public static void MakeToolWindow(IntPtr window)
    {
        var style = GetWindowLongPtrW(window, GwlExStyle).ToInt64();
        style = (style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow;
        SetWindowLongPtrW(window, GwlExStyle, new IntPtr(style));
        var excluded = 1;
        DwmSetWindowAttribute(window, DwmExcludedFromPeek, ref excluded, sizeof(int));
    }

    /// <summary>
    /// The task bar lies above the window (Explorer raised it again: after Win+D, a click on it, Start or search closing, a full-screen program
    /// ending) – only then does the window need to come up; it never fights Start, search or Alt+Tab.
    /// </summary>
    public static bool IsBelowTaskbar(IntPtr window)
    {
        // the task bar's window, kept while it lives (Explorer restarted: found again)
        var tray = _tray;
        if (tray == IntPtr.Zero || !IsWindow(tray))
        {
            _tray = tray = FindWindowW("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero)
            {
                return false;
            }
        }

        var steps = 0;
        for (var above = GetWindow(window, GwHwndPrev); above != IntPtr.Zero && steps < 1024; above = GetWindow(above, GwHwndPrev), steps++)
        {
            if (above == tray)
            {
                return true;
            }
        }

        return false;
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
    private struct MonitorInfo
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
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
    private static partial uint RegisterWindowMessageW(string name);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowW(string? className, string? windowName);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClassNameW(IntPtr window, char* name, int length);

    [LibraryImport("user32.dll")]
    private static partial IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr window, uint command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(IntPtr window);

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
