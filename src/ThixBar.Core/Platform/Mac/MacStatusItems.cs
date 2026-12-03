using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ThixBar.Core.Platform.Mac;

/// <summary>A part of the title of a menu bar entry: its text and its colour (null: the menu bar's own text colour).</summary>
public sealed record MenuBarSegment(string Text, (double Red, double Green, double Blue)? Color);

/// <summary>
/// The widgets as entries of their own in the menu bar of macOS (NSStatusItem): a template icon (the menu bar colours it), the text in parts with
/// their colours, the tooltip. A click (left or right) on an entry is reported with the place of the pointer (points, origin at the bottom left of
/// the main screen). Everything runs on the main thread (Avalonia's UI thread on macOS). New entries go to the left of the existing ones: the
/// caller adds them from the last to the first.
/// </summary>
[SupportedOSPlatform("macos")]
public static unsafe class MacStatusItems
{
    private const string LibObjC = "/usr/lib/libobjc.A.dylib";
    private const double VariableLength = -1;
    private const nint ImageLeft = 2;
    private const nint ImageOnly = 1;
    private const nint NoImage = 0;
    private const nint LeftAndRightMouseUp = (1 << 2) | (1 << 4);
    private const nuint RightMouseUp = 4;

    private static readonly Dictionary<Guid, IntPtr> Items = [];
    private static readonly Dictionary<IntPtr, Guid> Buttons = [];
    private static IntPtr _target;

    /// <summary>An entry was clicked: the widget, a right click (or Ctrl), the pointer (points, bottom-left origin).</summary>
    public static event Action<Guid, bool, double, double>? Clicked;

    public static IReadOnlyCollection<Guid> Shown => Items.Keys;

    /// <summary>Creates or changes the entry of a widget.</summary>
    public static void Set(Guid id, byte[]? templateIconPng, IReadOnlyList<MenuBarSegment> segments, string tooltip, double fontSize)
    {
        using var pool = ObjC.Pool();
        ObjC.LoadFramework("AppKit");
        var item = ItemOf(id);
        SetContent(item, templateIconPng, segments, tooltip, fontSize);
    }

    /// <summary>
    /// The entry of a widget as a picture (a curve, bars, rings, a switch): the widget drawn by the app in the colours of the menu bar (PNG at twice
    /// the size), shown as it is – no template, no title.
    /// </summary>
    public static void SetImage(Guid id, byte[] png, double width, double height, string tooltip)
    {
        using var pool = ObjC.Pool();
        ObjC.LoadFramework("AppKit");
        var item = ItemOf(id);
        var button = ObjC.Send(item, ObjC.Selector("button"));
        var image = ObjC.Send(ObjC.Send(ObjC.Class("NSImage"), ObjC.Selector("alloc")), ObjC.Selector("initWithData:"), ObjC.Data(png));
        SendSize(image, ObjC.Selector("setSize:"), new Size(width, height));
        ObjC.SendVoidWithBool(image, ObjC.Selector("setTemplate:"), false);
        ObjC.SendVoid(button, ObjC.Selector("setImage:"), image);
        ObjC.SendVoidWithInteger(button, ObjC.Selector("setImagePosition:"), ImageOnly);
        ObjC.SendVoid(button, ObjC.Selector("setTitle:"), ObjC.String(""));
        ObjC.SendVoid(button, ObjC.Selector("setToolTip:"), ObjC.String(tooltip));
        ObjC.Send(image, ObjC.Selector("release"));
    }

    /// <summary>
    /// Whether the menu bar draws the entry of a widget dark (its button's effective appearance: dark mode, or a dark wallpaper behind a
    /// translucent menu bar) – null when there is no entry yet.
    /// </summary>
    public static bool? IsDark(Guid id)
    {
        if (!Items.TryGetValue(id, out var item))
        {
            return null;
        }

        using var pool = ObjC.Pool();
        var button = ObjC.Send(item, ObjC.Selector("button"));
        var appearance = ObjC.Send(button, ObjC.Selector("effectiveAppearance"));
        var name = appearance == IntPtr.Zero ? null : ObjC.ToManagedString(ObjC.Send(appearance, ObjC.Selector("name")));
        return name?.Contains("Dark", StringComparison.Ordinal);
    }

    /// <summary>Makes the entry of a widget when it is not there yet.</summary>
    public static void Ensure(Guid id)
    {
        using var pool = ObjC.Pool();
        ObjC.LoadFramework("AppKit");
        _ = ItemOf(id);
    }

    private static IntPtr ItemOf(Guid id)
    {
        if (!Items.TryGetValue(id, out var item))
        {
            var statusBar = ObjC.Send(ObjC.Class("NSStatusBar"), ObjC.Selector("systemStatusBar"));
            item = SendDouble(statusBar, ObjC.Selector("statusItemWithLength:"), VariableLength);
            ObjC.Send(item, ObjC.Selector("retain"));
            Items[id] = item;
            var newButton = ObjC.Send(item, ObjC.Selector("button"));
            Buttons[newButton] = id;
            ObjC.SendVoid(newButton, ObjC.Selector("setTarget:"), Target());
            ObjC.SendVoid(newButton, ObjC.Selector("setAction:"), ObjC.Selector("thixBarClicked:"));
            ObjC.SendWithInteger(newButton, ObjC.Selector("sendActionOn:"), LeftAndRightMouseUp);
        }

        return item;
    }

    private static void SetContent(IntPtr item, byte[]? templateIconPng, IReadOnlyList<MenuBarSegment> segments, string tooltip, double fontSize)
    {
        var button = ObjC.Send(item, ObjC.Selector("button"));
        if (templateIconPng is { Length: > 0 })
        {
            var image = ObjC.Send(ObjC.Send(ObjC.Class("NSImage"), ObjC.Selector("alloc")), ObjC.Selector("initWithData:"), ObjC.Data(templateIconPng));
            SendSize(image, ObjC.Selector("setSize:"), new Size(16, 16));
            ObjC.SendVoidWithBool(image, ObjC.Selector("setTemplate:"), true);
            ObjC.SendVoid(button, ObjC.Selector("setImage:"), image);
            ObjC.SendVoidWithInteger(button, ObjC.Selector("setImagePosition:"), ImageLeft);
            ObjC.Send(image, ObjC.Selector("release"));
        }
        else
        {
            ObjC.SendVoid(button, ObjC.Selector("setImage:"), IntPtr.Zero);
            // an entry that was a picture before (image only) shows its title again
            ObjC.SendVoidWithInteger(button, ObjC.Selector("setImagePosition:"), NoImage);
        }

        ObjC.SendVoid(button, ObjC.Selector("setAttributedTitle:"), Title(segments, templateIconPng is { Length: > 0 }, fontSize));
        ObjC.SendVoid(button, ObjC.Selector("setToolTip:"), ObjC.String(tooltip));
    }

    public static void Remove(Guid id)
    {
        if (!Items.Remove(id, out var item))
        {
            return;
        }

        using var pool = ObjC.Pool();
        var button = ObjC.Send(item, ObjC.Selector("button"));
        Buttons.Remove(button);
        var statusBar = ObjC.Send(ObjC.Class("NSStatusBar"), ObjC.Selector("systemStatusBar"));
        ObjC.SendVoid(statusBar, ObjC.Selector("removeStatusItem:"), item);
        ObjC.Send(item, ObjC.Selector("release"));
    }

    public static void RemoveAll()
    {
        foreach (var id in Items.Keys.ToList())
        {
            Remove(id);
        }
    }

    /// <summary>The title: the parts with a space between them, in the menu bar's font with even digits.</summary>
    private static IntPtr Title(IReadOnlyList<MenuBarSegment> segments, bool hasIcon, double fontSize)
    {
        var title = ObjC.Send(ObjC.Send(ObjC.Class("NSMutableAttributedString"), ObjC.Selector("alloc")), ObjC.Selector("init"));
        ObjC.Send(title, ObjC.Selector("autorelease"));
        var font = SendDoubleDouble(ObjC.Class("NSFont"), ObjC.Selector("monospacedDigitSystemFontOfSize:weight:"), fontSize, 0);
        var first = true;
        foreach (var segment in segments.Where(segment => segment.Text.Length > 0))
        {
            var text = (first && hasIcon ? " " : first ? "" : "  ") + segment.Text;
            first = false;
            var color = segment.Color is { } rgb
                ? SendColor(ObjC.Class("NSColor"), ObjC.Selector("colorWithSRGBRed:green:blue:alpha:"), rgb.Red, rgb.Green, rgb.Blue, 1)
                : ObjC.Send(ObjC.Class("NSColor"), ObjC.Selector("labelColor"));
            var attributes = ObjC.Send(ObjC.Class("NSMutableDictionary"), ObjC.Selector("dictionary"));
            ObjC.SendVoidTwo(attributes, ObjC.Selector("setObject:forKey:"), color, ObjC.String("NSColor"));
            ObjC.SendVoidTwo(attributes, ObjC.Selector("setObject:forKey:"), font, ObjC.String("NSFont"));
            var part = ObjC.Send(ObjC.Send(ObjC.Class("NSAttributedString"), ObjC.Selector("alloc")), ObjC.Selector("initWithString:attributes:"), ObjC.String(text), attributes);
            ObjC.SendVoid(title, ObjC.Selector("appendAttributedString:"), part);
            ObjC.Send(part, ObjC.Selector("release"));
        }

        return title;
    }

    /// <summary>The object every entry sends its clicks to: a class of ThixBar's own with one method, made once.</summary>
    private static IntPtr Target()
    {
        if (_target != IntPtr.Zero)
        {
            return _target;
        }

        var type = ObjC.Class("ThixBarStatusTarget");
        if (type == IntPtr.Zero)
        {
            type = objc_allocateClassPair(ObjC.Class("NSObject"), "ThixBarStatusTarget", 0);
            delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> handler = &OnClicked;
            class_addMethod(type, ObjC.Selector("thixBarClicked:"), (IntPtr)handler, "v@:@");
            objc_registerClassPair(type);
        }

        _target = ObjC.Send(ObjC.Send(type, ObjC.Selector("alloc")), ObjC.Selector("init"));
        return _target;
    }

    [UnmanagedCallersOnly]
    private static void OnClicked(IntPtr self, IntPtr selector, IntPtr sender)
    {
        try
        {
            if (!Buttons.TryGetValue(sender, out var id))
            {
                return;
            }

            var application = ObjC.Send(ObjC.Class("NSApplication"), ObjC.Selector("sharedApplication"));
            var current = ObjC.Send(application, ObjC.Selector("currentEvent"));
            var isRight = current != IntPtr.Zero && ObjC.SendUnsigned(current, ObjC.Selector("type")) == RightMouseUp;
            if (current != IntPtr.Zero && (ObjC.SendUnsigned(current, ObjC.Selector("modifierFlags")) & (1 << 18)) != 0)
            {
                isRight = true; // Ctrl-click
            }

            var location = SendPoint(ObjC.Class("NSEvent"), ObjC.Selector("mouseLocation"));
            Clicked?.Invoke(id, isRight, location.X, location.Y);
        }
        catch (Exception exception)
        {
            // never let an exception cross into Objective-C
            Infrastructure.Log.Error("Menu bar click failed", exception);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Size(double width, double height)
    {
        public double Width = width;
        public double Height = height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public double X;
        public double Y;
    }

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendDouble(IntPtr receiver, IntPtr selector, double value);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendDoubleDouble(IntPtr receiver, IntPtr selector, double first, double second);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendColor(IntPtr receiver, IntPtr selector, double red, double green, double blue, double alpha);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendSize(IntPtr receiver, IntPtr selector, Size size);

    [DllImport(LibObjC, EntryPoint = "objc_msgSend")]
    private static extern Point SendPoint(IntPtr receiver, IntPtr selector);

    [DllImport(LibObjC, EntryPoint = "objc_allocateClassPair")]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, string name, nint extraBytes);

    [DllImport(LibObjC, EntryPoint = "class_addMethod")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addMethod(IntPtr type, IntPtr selector, IntPtr implementation, string types);

    [DllImport(LibObjC, EntryPoint = "objc_registerClassPair")]
    private static extern void objc_registerClassPair(IntPtr type);
}
