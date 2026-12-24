using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using ThixBar.Core.Infrastructure;

namespace ThixBar.Core.Platform.Windows;

/// <summary>
/// What the task bar shows besides the notification area – Start, the search, task view, the widgets of Windows, Copilot and the button of every
/// program – as stretches in physical pixels, so the bar never covers them. Read through UI Automation (what screen readers use; Windows 11 draws
/// its task bar without windows of its own), together with the windows Windows 10 still has for them. A thread of its own looks every few seconds
/// while someone watches, and soon after a window came to the front (a program started or ended); <see cref="Changed"/> tells when it differs.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class TaskbarItems
{
    private const int TreeScopeDescendants = 4;
    private const int ButtonType = 50000;
    private const int ComboBoxType = 50003;
    private const int EditType = 50004;
    private const int MenuItemType = 50011;
    private const int SplitButtonType = 50031;
    private static readonly Guid AutomationClass = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    private static readonly Guid AutomationInterface = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    private static readonly string[] WindowClasses = ["Start", "TrayButton", "TrayDummySearchControl"];
    private static readonly AutoResetEvent Wake = new(false);
    private static readonly Lock Gate = new();
    private static IReadOnlyList<TaskbarSpan>? _items;
    private static Thread? _thread;
    private static volatile bool _watching;
    private static volatile bool _known;

    /// <summary>Raised (on the scanning thread) when what the task bar shows changed.</summary>
    public static event EventHandler? Changed;

    /// <summary>The items the task bar shows now, left to right; null: not known (yet, or UI Automation does not answer).</summary>
    public static IReadOnlyList<TaskbarSpan>? Items
    {
        get
        {
            lock (Gate)
            {
                return _items;
            }
        }
    }

    /// <summary>
    /// The task bar was looked at since watching began: <see cref="Items"/> is what it shows (or null: UI Automation does not answer here). Until
    /// then the bar waits – it would not know where the buttons are.
    /// </summary>
    public static bool IsKnown => _known;

    /// <summary>
    /// Looks at the task bar while <paramref name="on"/> (the bar sits in it), else rests – keeping the last look, so a bar coming back (after a
    /// full-screen program) shows at once where it was; the next look a moment later corrects it.
    /// </summary>
    public static void Watch(bool on)
    {
        var was = _watching;
        _watching = on;
        if (!on)
        {
            return;
        }

        if (was)
        {
            return;
        }

        lock (Gate)
        {
            if (_thread is null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "ThixBar task bar items" };
                _thread.SetApartmentState(ApartmentState.MTA);
                _thread.Start();
            }
        }

        Wake.Set();
    }

    /// <summary>Looks again soon (a window came to the front: a program may have started or ended).</summary>
    public static void Refresh()
    {
        if (_watching)
        {
            Wake.Set();
        }
    }

    /// <summary>Reads the task bar once, now, on this thread (the self test: UI Automation answers in the published program).</summary>
    public static IReadOnlyList<TaskbarSpan>? ScanOnce()
    {
        var automation = Create();
        try
        {
            return Scan(automation);
        }
        finally
        {
            Release(automation);
        }
    }

    private static void Run()
    {
        IUIAutomation? automation = null;
        var again = false;
        var failures = 0;
        while (true)
        {
            var woken = Wake.WaitOne(!_watching ? Timeout.Infinite : again ? 900 : 3000);
            if (!_watching)
            {
                continue;
            }

            if (woken)
            {
                Thread.Sleep(250); // the task bar slides a new button in
                if (!_watching)
                {
                    continue; // a program went into full screen meanwhile: the last look at the free task bar stays
                }
            }

            // after a change one more look a moment later: the buttons of a centred task bar move while they settle
            again = woken;
            IReadOnlyList<TaskbarSpan>? items;
            try
            {
                automation ??= Create();
                items = Scan(automation);
                failures = 0;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Explorer restarted, a button went while it was read, UI Automation timed out: a fresh start, and the last good look stays
                // (a single failure must not let the bar spread over the buttons) – only when it keeps failing is the task bar unknown
                Log.Warning($"The task bar could not be read: {exception.Message}");
                Release(automation);
                automation = null;
                again = true;
                failures++;
                if (failures < 3 && Items is not null)
                {
                    continue;
                }

                items = null;
            }

            bool changed;
            lock (Gate)
            {
                changed = !Same(_items, items) || !_known;
                _items = items;
            }

            _known = true;
            try
            {
                if (changed)
                {
                    Changed?.Invoke(null, EventArgs.Empty);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Log.Warning($"A listener of the task bar failed: {exception.Message}");
            }
        }
    }

    private static IUIAutomation Create()
    {
        var result = CoCreateInstance(AutomationClass, IntPtr.Zero, 1, AutomationInterface, out var automation);
        return result == 0 && automation is not null ? automation : throw new COMException("UI Automation is not available.", result);
    }

    /// <summary>The buttons (and search boxes) of the task bar left of its notification area, merged into stretches.</summary>
    private static IReadOnlyList<TaskbarSpan>? Scan(IUIAutomation automation)
    {
        var tray = FindWindowW("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out var bar))
        {
            return null;
        }

        var notify = FindWindowExW(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        var notifyLeft = notify != IntPtr.Zero && GetWindowRect(notify, out var area) && area.Right > area.Left ? area.Left : bar.Right;
        var spans = new List<TaskbarSpan>();
        void Add(Rect rect)
        {
            // only what sits in the task bar, before the notification area (its icons and the clock are not in the way)
            if (rect.Right > rect.Left && rect.Bottom > bar.Top && rect.Top < bar.Bottom && rect.Left < notifyLeft && rect.Right > bar.Left)
            {
                spans.Add(new TaskbarSpan(Math.Max(rect.Left, bar.Left), Math.Min(rect.Right, notifyLeft)));
            }
        }

        // Windows 10: Start, task view, the search and the other buttons are windows of their own
        var child = IntPtr.Zero;
        while ((child = FindWindowExW(tray, child, null, null)) != IntPtr.Zero)
        {
            if (IsWindowVisible(child) && GetWindowRect(child, out var rect) && WindowClasses.Contains(ClassOf(child)))
            {
                Add(rect);
            }
        }

        // Windows 10 and 11: every button UI Automation knows (Windows 11 draws Start, the search and the programs without windows)
        automation.ElementFromHandle(tray, out var root);
        automation.GetControlViewCondition(out var condition);
        root.FindAll(TreeScopeDescendants, condition, out var found);
        try
        {
            found.GetLength(out var count);
            for (var index = 0; index < Math.Min(count, 400); index++)
            {
                IUIAutomationElement? element = null;
                try
                {
                    found.GetElement(index, out element);
                    element.GetCurrentControlType(out var type);
                    if (type is not (ButtonType or SplitButtonType or MenuItemType or EditType or ComboBoxType))
                    {
                        continue;
                    }

                    element.GetCurrentIsOffscreen(out var offscreen);
                    element.GetCurrentBoundingRectangle(out var rect);
                    if (offscreen == 0)
                    {
                        Add(rect);
                    }
                }
                catch (COMException)
                {
                    // this button went while it was read (a program ended): the others still count
                }
                finally
                {
                    Release(element);
                }
            }
        }
        finally
        {
            Release(found);
            Release(condition);
            Release(root);
        }

        return TaskbarSpace.Merge(spans);
    }

    /// <summary>Lets go of an object of Explorer at once (not when the collector comes by: each is a unique instance for this).</summary>
    private static void Release(object? item)
    {
        if (item is ComObject comObject)
        {
            comObject.FinalRelease();
        }
    }

    private static bool Same(IReadOnlyList<TaskbarSpan>? a, IReadOnlyList<TaskbarSpan>? b) =>
        a is null ? b is null : b is not null && a.SequenceEqual(b);

    private static unsafe string ClassOf(IntPtr window)
    {
        var name = stackalloc char[64];
        var length = GetClassNameW(window, name, 64);
        return length > 0 ? new string(name, 0, length) : "";
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    // ---- UI Automation (UIAutomationClient.h): only the calls used are typed, the others keep their place in the table --------------------

    [GeneratedComInterface]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    internal partial interface IUIAutomation
    {
        void CompareElements();

        void CompareRuntimeIds();

        void GetRootElement();

        void ElementFromHandle(IntPtr window, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationElement>))] out IUIAutomationElement element);

        void ElementFromPoint();

        void GetFocusedElement();

        void GetRootElementBuildCache();

        void ElementFromHandleBuildCache();

        void ElementFromPointBuildCache();

        void GetFocusedElementBuildCache();

        void CreateTreeWalker();

        void GetControlViewWalker();

        void GetContentViewWalker();

        void GetRawViewWalker();

        void GetRawViewCondition();

        void GetControlViewCondition([MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationCondition>))] out IUIAutomationCondition condition);
    }

    [GeneratedComInterface]
    [Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
    internal partial interface IUIAutomationCondition
    {
    }

    [GeneratedComInterface]
    [Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
    internal partial interface IUIAutomationElementArray
    {
        void GetLength(out int length);

        void GetElement(int index, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationElement>))] out IUIAutomationElement element);
    }

    [GeneratedComInterface]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    internal partial interface IUIAutomationElement
    {
        void SetFocus();

        void GetRuntimeId();

        void FindFirst();

        void FindAll(int scope, IUIAutomationCondition condition, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationElementArray>))] out IUIAutomationElementArray found);

        void FindFirstBuildCache();

        void FindAllBuildCache();

        void BuildUpdatedCache();

        void GetCurrentPropertyValue();

        void GetCurrentPropertyValueEx();

        void GetCachedPropertyValue();

        void GetCachedPropertyValueEx();

        void GetCurrentPatternAs();

        void GetCachedPatternAs();

        void GetCurrentPattern();

        void GetCachedPattern();

        void GetCachedParent();

        void GetCachedChildren();

        void GetCurrentProcessId();

        void GetCurrentControlType(out int type);

        void GetCurrentLocalizedControlType();

        void GetCurrentName();

        void GetCurrentAcceleratorKey();

        void GetCurrentAccessKey();

        void GetCurrentHasKeyboardFocus();

        void GetCurrentIsKeyboardFocusable();

        void GetCurrentIsEnabled();

        void GetCurrentAutomationId();

        void GetCurrentClassName();

        void GetCurrentHelpText();

        void GetCurrentCulture();

        void GetCurrentIsControlElement();

        void GetCurrentIsContentElement();

        void GetCurrentIsPassword();

        void GetCurrentNativeWindowHandle();

        void GetCurrentItemType();

        void GetCurrentIsOffscreen(out int offscreen);

        void GetCurrentOrientation();

        void GetCurrentFrameworkId();

        void GetCurrentIsRequiredForForm();

        void GetCurrentItemStatus();

        void GetCurrentBoundingRectangle(out Rect rect);
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, IntPtr outer, uint context, in Guid interfaceId, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomation>))] out IUIAutomation? automation);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowW(string? className, string? windowName);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Rect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClassNameW(IntPtr window, char* name, int length);
}
