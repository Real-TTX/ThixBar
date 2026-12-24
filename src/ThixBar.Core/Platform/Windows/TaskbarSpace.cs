namespace ThixBar.Core.Platform.Windows;

/// <summary>A stretch of the task bar from <see cref="Left"/> to <see cref="Right"/> (physical pixels): a button of the task bar or a free place.</summary>
public readonly record struct TaskbarSpan(int Left, int Right)
{
    public int Width => Right - Left;
}

/// <summary>
/// Where the bar goes in the task bar: the free stretch it may use (<see cref="Left"/> to <see cref="Right"/>) and where the person wants it – its
/// left edge (<see cref="Anchor"/>, left side) or its right edge (right side, <see cref="AlignRight"/>). When the widgets are wider than the stretch,
/// the ones that do not fit go into "more" (<c>+n</c>).
/// </summary>
public sealed record BarSpot(int Left, int Right, bool AlignRight, int Anchor)
{
    public int Width => Right - Left;

    /// <summary>The left edge of a bar this wide (no wider than the stretch): as near to where the person wants it as the stretch allows.</summary>
    public int XFor(int width)
    {
        var shown = Math.Min(width, Width);
        return Math.Clamp(AlignRight ? Anchor - shown : Anchor, Left, Right - shown);
    }
}

/// <summary>
/// The free places of the task bar and where the bar goes: never over Start, the search, the buttons of the programs, the widgets of Windows or the
/// notification area. The person says the side (left or right) and how far from its end (the offset – also what dragging the bar sets); the bar
/// goes to the free place nearest to that – on its side, as long as that place shows at least one widget and "more" (the rest goes into "more").
/// Pure arithmetic on pixels – the task bar itself is read by <see cref="Taskbar"/> and <see cref="TaskbarItems"/>.
/// </summary>
public static class TaskbarSpace
{
    /// <summary>The start and the end of the place for widgets: a little inside the left end, before the notification area.</summary>
    public static (int Start, int End) Ends(TaskbarInfo bar, double scaling)
    {
        var start = bar.Left + Scaled(8, scaling);
        var end = (bar.NotifyLeft ?? bar.Right - Scaled(260, scaling)) - Scaled(8, scaling);
        return (start, Math.Max(start, end));
    }

    /// <summary>The free stretches between the items of the task bar (each kept at a distance), left to right; unknown items: the whole place.</summary>
    public static IReadOnlyList<TaskbarSpan> Free(TaskbarInfo bar, IReadOnlyList<TaskbarSpan>? items, double scaling)
    {
        var (start, end) = Ends(bar, scaling);
        var gap = Scaled(6, scaling);
        var free = new List<TaskbarSpan> { new(start, end) };
        foreach (var item in (items ?? []).Where(item => item.Width > 0).OrderBy(item => item.Left))
        {
            var (from, to) = (item.Left - gap, item.Right + gap);
            var next = new List<TaskbarSpan>(free.Count + 1);
            foreach (var span in free)
            {
                if (to <= span.Left || from >= span.Right)
                {
                    next.Add(span);
                    continue;
                }

                if (from > span.Left)
                {
                    next.Add(new TaskbarSpan(span.Left, from));
                }

                if (to < span.Right)
                {
                    next.Add(new TaskbarSpan(to, span.Right));
                }
            }

            free = next;
        }

        return free.Where(span => span.Width > 0).ToList();
    }

    /// <summary>
    /// Where a bar <paramref name="wanted"/> pixels wide goes: on the <paramref name="left"/> or right side, <paramref name="offset"/> pixels from
    /// that end – in the free place nearest to that which shows at least <paramref name="useful"/> pixels (the first widget and "+n"; the whole bar
    /// when it is narrower), else in the widest free place at least <paramref name="minimum"/> wide ("+n" alone); null: no room at all.
    /// </summary>
    public static BarSpot? Place(TaskbarInfo bar, IReadOnlyList<TaskbarSpan>? items, bool left, int wanted, int offset, int minimum, double scaling, int useful = 0)
    {
        var (start, end) = Ends(bar, scaling);
        var free = Free(bar, items, scaling);
        var anchor = left ? start + offset : end - offset;
        var enough = Math.Max(minimum, Math.Min(wanted, useful));

        // the free place nearest to where the person wants the bar (measured at the edge they set), of equally near ones the one showing most
        var nearest = free.Where(span => span.Width >= enough)
            .Select(span => new BarSpot(span.Left, span.Right, !left, anchor))
            .OrderBy(spot => Math.Abs(Edge(spot, wanted) - anchor))
            .ThenByDescending(spot => Math.Min(wanted, spot.Width))
            .FirstOrDefault();
        if (nearest is not null)
        {
            return nearest;
        }

        // no place shows even one widget: the widest, for "+n"
        var widest = free.Where(span => span.Width >= minimum).OrderByDescending(span => span.Width).FirstOrDefault();
        return widest.Width > 0 ? new BarSpot(widest.Left, widest.Right, !left, anchor) : null;
    }

    /// <summary>The side and the offset of a bar put at <paramref name="x"/> (dragged there): the nearer end of the task bar, the distance from it.</summary>
    public static (bool Left, int Offset) SideOf(TaskbarInfo bar, int x, int width, double scaling)
    {
        var (start, end) = Ends(bar, scaling);
        var left = x + width / 2 < (start + end) / 2;
        var offset = left ? x - start : end - (x + width);
        return (left, Math.Max(0, offset));
    }

    /// <summary>
    /// Windows in front that are never "a program in full screen" although they cover the screen: the desktop (after Win+D or a click on it), the
    /// task bars, task view and Alt+Tab, the start and search panels.
    /// </summary>
    public static readonly IReadOnlySet<string> NotFullScreen = new HashSet<string>(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "TaskSwitcherWnd", "ForegroundStaging", "Windows.UI.Core.CoreWindow", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow",
    };

    /// <summary>
    /// The window in front (its class, whether it has a title bar, left/right, top and bottom) is a program in full screen on the task bar's screen:
    /// it covers all of it (also when it spans several screens), has no title bar – a maximized window has one, also under a task bar that hides
    /// itself – and it is not the desktop or a part of the shell.
    /// </summary>
    public static bool IsFullScreen(string windowClass, bool framed, TaskbarSpan window, int windowTop, int windowBottom, TaskbarSpan screen, int screenTop, int screenBottom) =>
        !framed && !NotFullScreen.Contains(windowClass) && Covers(window, windowTop, windowBottom, screen, screenTop, screenBottom);

    /// <summary>The window lies over the whole screen (also when it spans several).</summary>
    public static bool Covers(TaskbarSpan window, int windowTop, int windowBottom, TaskbarSpan screen, int screenTop, int screenBottom) =>
        window.Left <= screen.Left && window.Right >= screen.Right && windowTop <= screenTop && windowBottom >= screenBottom;

    /// <summary>
    /// The window in front is an overlay, never "a program in full screen" although it may cover the screen: clicks go through it
    /// (WS_EX_TRANSPARENT) or it cannot be activated (WS_EX_NOACTIVATE) – the frames of screen recorders, the Game Bar, remote control.
    /// </summary>
    public static bool IsOverlay(long extendedStyle) => (extendedStyle & (0x20L | 0x08000000L)) != 0;

    /// <summary>Stretches that touch or overlap become one, left to right.</summary>
    public static IReadOnlyList<TaskbarSpan> Merge(IEnumerable<TaskbarSpan> spans)
    {
        var merged = new List<TaskbarSpan>();
        foreach (var span in spans.Where(span => span.Width > 0).OrderBy(span => span.Left))
        {
            if (merged.Count > 0 && span.Left <= merged[^1].Right)
            {
                merged[^1] = new TaskbarSpan(merged[^1].Left, Math.Max(merged[^1].Right, span.Right));
            }
            else
            {
                merged.Add(span);
            }
        }

        return merged;
    }

    /// <summary>Where the edge the person set (left edge on the left side, right edge on the right) of a bar would be in a place.</summary>
    private static int Edge(BarSpot spot, int wanted)
    {
        var x = spot.XFor(wanted);
        return spot.AlignRight ? x + Math.Min(wanted, spot.Width) : x;
    }

    private static int Scaled(double value, double scaling) => (int)Math.Round(value * scaling);
}
