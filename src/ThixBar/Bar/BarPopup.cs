using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MatDesktop;

namespace ThixBar.Bar;

/// <summary>Where a popup of the bar opens: the rectangle of the widget (physical pixels) and whether the bar is at the top of the screen.</summary>
internal sealed record BarAnchor(PixelRect Widget, bool BarAtTop);

/// <summary>
/// A popup of the bar (the window of a widget, the menu of a widget): a rounded panel with a soft shadow in the theme, opened next to its widget –
/// above a bar at the bottom of the screen, below a bar at the top –, kept on the screen (no higher than it: on a small screen its content
/// scrolls), closed by Esc or a click elsewhere.
/// </summary>
internal abstract class BarPopup : Window
{
    private readonly Border _panel = new() { Margin = new Thickness(16), ClipToBounds = false };
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };
    private BarAnchor? _anchor;
    private bool _closing;

    protected BarPopup()
    {
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        Background = null; // transparent: the window has no colour of its own
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        SizeToContent = SizeToContent.WidthAndHeight;
        Icon = MatWindow.DefaultIcon;
        _panel.Use(Border.BackgroundProperty, "Mat.Surface").Use(Border.BorderBrushProperty, "Mat.Border");
        _panel.BorderThickness = new Thickness(1);
        _panel.CornerRadius = new CornerRadius(14);
        var shade = MatTheme.ToColor(MatTheme.ColorOf("--mat-overlay"));
        _panel.BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 12, Blur = 32, Color = new Color(72, shade.R, shade.G, shade.B) });
        _panel.Child = _scroll;
        base.Content = _panel;
        Deactivated += (_, _) => CloseOnce();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseOnce();
            }
        };
        SizeChanged += (_, _) => Place();
        Opened += (_, _) =>
        {
            Place();
            Activate();
        };
    }

    /// <summary>What the panel shows.</summary>
    protected Control? Body
    {
        get => _scroll.Content as Control;
        set => _scroll.Content = value;
    }

    /// <summary>Opens the popup at its widget.</summary>
    public void ShowAt(BarAnchor anchor)
    {
        _anchor = anchor;
        Show();
        Place();
    }

    /// <summary>Closes once (a click elsewhere and Esc may come together).</summary>
    public void CloseOnce()
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        Close();
    }

    private void Place()
    {
        if (_anchor is not { } anchor || (Screens.ScreenFromPoint(anchor.Widget.Center) ?? Screens.Primary) is not { } screen)
        {
            return;
        }

        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        // never higher than the screen: the shadow's margin above and below, a little air
        var most = Math.Max(160, screen.WorkingArea.Height / scaling - 2 * 16 - 8);
        if (Math.Abs(_scroll.MaxHeight - most) > 0.5)
        {
            _scroll.MaxHeight = most;
        }

        var width = (int)Math.Ceiling(Bounds.Width * scaling);
        var height = (int)Math.Ceiling(Bounds.Height * scaling);
        var area = screen.WorkingArea;
        var shadow = (int)(16 * scaling);
        var x = anchor.Widget.Center.X - width / 2;
        var y = anchor.BarAtTop ? anchor.Widget.Bottom - shadow + (int)(6 * scaling) : anchor.Widget.Y - height + shadow - (int)(6 * scaling);
        x = Math.Clamp(x, area.X - shadow, Math.Max(area.X - shadow, area.Right - width + shadow));
        y = Math.Clamp(y, area.Y - shadow, Math.Max(area.Y - shadow, area.Bottom - height + shadow));
        Position = new PixelPoint(x, y);
    }
}
