using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using MatDesktop;
using ThixBar.Controls;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Dialogs;

/// <summary>What the picker chooses: one entity, several (a sum), a room.</summary>
internal enum EntityPickerMode
{
    One,
    Several,
    Room,
}

/// <summary>
/// The picker of the entities and rooms of a Home Assistant (the value form opens it with "Auswählen …"): a search (name, id, room – words in any
/// order), chips by kind with their counts, a room to keep to, the list grouped by room ("Ohne Raum" last) with each entity's live state, "Neu
/// laden". The keys: arrows move, Enter takes, Esc closes; a double click takes. For a sum each row has a box to tick; for a room the rooms are
/// cards with what is in them. When the rooms cannot be read (the template API is for administrators) a muted line says so and the picker
/// works without them. The data comes from the business layer (<see cref="HomeAssistantEntities"/>).
/// </summary>
internal sealed class EntityPickerDialog : MatWindow
{
    private static readonly EntityType[] Types = Enum.GetValues<EntityType>();

    private readonly Guid _connectionId;
    private readonly EntityPickerMode _mode;
    private readonly List<string> _checked = [];
    private readonly TextBox _search;
    private readonly ComboBox _room = new() { MinWidth = 190 };
    private readonly Button _reload = PageLayout.Button("refresh", T("Neu laden", "Reload"));
    private readonly WrapPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
    private readonly Dictionary<EntityType, ToggleButton> _typeChips = [];
    private readonly ToggleButton _allChip;
    private readonly TextBlock _note = new() { FontSize = MatTokens.Type.FsSm, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), IsVisible = false };
    private readonly ListBox _list;
    private readonly TextBlock _count = new() { FontSize = MatTokens.Type.FsSm, Margin = new Thickness(0, 10, 0, 12) };
    private readonly Button _take;
    private HomeAssistantCatalog _catalog;
    private EntityType? _type;
    private bool _refreshing;

    public EntityPickerDialog(Guid connectionId, HomeAssistantCatalog catalog, EntityPickerMode mode, IEnumerable<string> chosen)
    {
        _connectionId = connectionId;
        _catalog = catalog;
        _mode = mode;
        Title = mode switch
        {
            EntityPickerMode.Room => T("Raum auswählen", "Choose a room"),
            EntityPickerMode.Several => T("Entitäten auswählen", "Choose entities"),
            _ => T("Entität auswählen", "Choose an entity"),
        };
        Width = 780;
        Height = 640;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        this.Use(BackgroundProperty, "Mat.Surface");
        _note.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        _count.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        if (mode == EntityPickerMode.Several)
        {
            _checked.AddRange(chosen.Where(id => id.Trim().Length > 0).Select(id => id.Trim()).Distinct(StringComparer.Ordinal));
        }

        var initial = chosen.FirstOrDefault()?.Trim() ?? "";

        _search = new TextBox
        {
            Watermark = mode == EntityPickerMode.Room ? T("Raum suchen – Name oder was darin ist", "Search rooms – name or what is in it") : T("Suchen – Name, ID oder Raum", "Search – name, ID or room"),
            Theme = Ui.Theme("MatSearchBox"),
        };
        AutomationProperties.SetName(_search, T("Suchen", "Search"));
        _search.TextChanged += (_, _) => Refresh();
        AutomationProperties.SetName(_room, T("Raum", "Room"));
        ToolTip.SetTip(_room, T("Nur die Entitäten eines Raums", "Only the entities of a room"));
        _room.SelectionChanged += (_, _) => Refresh();
        _room.ItemTemplate = new FuncDataTemplate<RoomFilter>((filter, _) => new IconLabel { Icon = filter?.AreaId is null ? "grid-small" : "home", Text = filter?.Name ?? "" });
        _reload.Click += async (_, _) => await ReloadAsync();
        ToolTip.SetTip(_reload, T("Entitäten, Zustände und Räume neu aus Home Assistant lesen", "Read entities, states and rooms from Home Assistant again"));

        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 0, 0, 10) };
        top.Children.Add(_search);
        Grid.SetColumn(_room, 1);
        top.Children.Add(_room);
        Grid.SetColumn(_reload, 2);
        top.Children.Add(_reload);

        _allChip = Chip("grid-small", T("Alle", "All"), null);
        _chips.Children.Add(_allChip);
        foreach (var type in Types)
        {
            var chip = Chip(Texts.EntityTypeIcon(type), Texts.EntityTypeName(type), type);
            _typeChips[type] = chip;
            _chips.Children.Add(chip);
        }

        _chips.IsVisible = mode != EntityPickerMode.Room;
        _room.IsVisible = mode != EntityPickerMode.Room;

        _list = new ListBox
        {
            Theme = Ui.Theme("MatList"),
            SelectionMode = SelectionMode.Single,
            ItemContainerTheme = Ui.Theme(mode == EntityPickerMode.Room ? "MatCardRow" : "MatChoiceRow"),
            ItemTemplate = new FuncDataTemplate<object>((item, _) => item is null ? new Panel() : Build(item), supportsRecycling: false),
        };
        AutomationProperties.SetName(_list, mode == EntityPickerMode.Room ? T("Räume", "Rooms") : T("Entitäten", "Entities"));
        _list.ContainerPrepared += (_, e) => PrepareContainer(e.Container, e.Index >= 0 && e.Index < _list.ItemCount ? _list.Items[e.Index] : e.Container.DataContext);
        _list.SelectionChanged += (_, _) => OnSelectionChanged();
        _list.DoubleTapped += (_, e) =>
        {
            if (ItemOf(e.Source) is EntityItem or RoomItem)
            {
                Take();
            }
        };
        _list.Tapped += (_, e) =>
        {
            if (_mode == EntityPickerMode.Several && ItemOf(e.Source) is EntityItem item)
            {
                Toggle(item.Entity.EntityId);
            }
        };

        _take = PageLayout.Primary("check", T("Übernehmen", "Apply"));
        _take.Click += (_, _) => Take();
        var cancel = PageLayout.Button("x", T("Abbrechen", "Cancel"));
        cancel.Click += (_, _) => Close();

        var head = new TextBlock { Text = Title, FontSize = MatTokens.Type.FsLg, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 12) };
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto,Auto"), Margin = new Thickness(24, 20, 24, 20) };
        foreach (var (control, row) in new (Control, int)[] { (head, 0), (top, 1), (_chips, 2), (_note, 3), (_list, 4), (_count, 5), (new ActionBar { Children = { _take, cancel } }, 6) })
        {
            Grid.SetRow(control, row);
            layout.Children.Add(control);
        }

        Content = layout;
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Opened += (_, _) => _search.Focus();
        LoadRooms();
        Refresh(select: initial);
    }

    /// <summary>What was taken (entity ids, or the name of the room); null when the picker was closed without.</summary>
    public IReadOnlyList<string>? Result { get; private set; }

    public TextBox SearchBox => _search;

    public ComboBox RoomBox => _room;

    public Button ReloadButton => _reload;

    public Button TakeButton => _take;

    /// <summary>The chip of a kind (null: "Alle").</summary>
    public ToggleButton TypeChip(EntityType? type) => type is { } kind ? _typeChips[kind] : _allChip;

    /// <summary>The line that says why there are no rooms (empty when there are).</summary>
    public string Note => _note.IsVisible ? _note.Text ?? "" : "";

    /// <summary>The entities shown, in their order (tests).</summary>
    public IReadOnlyList<EntityChoice> Shown => _list.Items.OfType<EntityItem>().Select(item => item.Entity).ToList();

    /// <summary>The rooms shown (room mode).</summary>
    public IReadOnlyList<RoomChoice> ShownRooms => _list.Items.OfType<RoomItem>().Select(item => item.Room).ToList();

    /// <summary>The names of the groups shown ("Wohnzimmer", "Ohne Raum").</summary>
    public IReadOnlyList<string> Groups => _list.Items.OfType<HeaderItem>().Select(item => item.Name).ToList();

    /// <summary>The entity or room the keys are on.</summary>
    public string Current => _list.SelectedItem switch
    {
        EntityItem item => item.Entity.EntityId,
        RoomItem room => room.Room.Name,
        _ => "",
    };

    /// <summary>The entities ticked (a sum).</summary>
    public IReadOnlyList<string> Checked => _checked;

    /// <summary>Ticks or unticks an entity (a sum).</summary>
    public void Toggle(string entityId)
    {
        if (!_checked.Remove(entityId))
        {
            _checked.Add(entityId);
        }

        foreach (var box in this.GetVisualDescendants().OfType<CheckBox>().Where(box => box.Tag as string == entityId))
        {
            box.IsChecked = _checked.Contains(entityId);
        }

        ShowCount();
    }

    /// <summary>Takes the current entity or room (or the ticked ones) and closes.</summary>
    public void Take()
    {
        Result = _mode switch
        {
            EntityPickerMode.Several when _checked.Count > 0 => _checked.ToList(),
            _ => Current.Length > 0 ? [Current] : null,
        };
        if (Result is not null)
        {
            Close();
        }
    }

    /// <summary>Shows the picker over its window and gives what was taken (null: closed without).</summary>
    public async Task<IReadOnlyList<string>?> PickAsync(Window? owner)
    {
        if (owner is { IsVisible: true })
        {
            await ShowDialog(owner);
            return Result;
        }

        var closed = new TaskCompletionSource();
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Closed += (_, _) => closed.TrySetResult();
        Show();
        await closed.Task;
        return Result;
    }

    private ToggleButton Chip(string icon, string text, EntityType? type)
    {
        var count = new TextBlock { FontSize = MatTokens.Type.FsXs, VerticalAlignment = VerticalAlignment.Center }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
        var chip = new ToggleButton
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { new MatIcon { Icon = icon, Size = 14, VerticalAlignment = VerticalAlignment.Center }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, count },
            },
            Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Tag = count,
            IsChecked = type is null,
        }.Themed("MatRibbon.GalleryEntry");
        chip.Use(TemplatedControl.CornerRadiusProperty, "Mat.RadiusPill");
        AutomationProperties.SetName(chip, text);
        chip.Click += (_, _) =>
        {
            _type = type;
            Refresh();
        };
        return chip;
    }

    /// <summary>The rooms to keep to: every room, each room, "Ohne Raum" – hidden when the rooms are unknown.</summary>
    private void LoadRooms()
    {
        var filters = new List<RoomFilter> { new(null, T("Alle Räume", "All rooms")) };
        filters.AddRange(_catalog.Rooms.Select(room => new RoomFilter(room.Id, room.Name)));
        if (_catalog.Rooms.Count > 0 && _catalog.Entities.Any(entity => entity.AreaId.Length == 0))
        {
            filters.Add(new RoomFilter("", T("Ohne Raum", "No room")));
        }

        var current = (_room.SelectedItem as RoomFilter)?.AreaId;
        _refreshing = true;
        _room.ItemsSource = filters;
        _room.SelectedItem = filters.FirstOrDefault(filter => filter.AreaId == current) ?? filters[0];
        _refreshing = false;
        _room.IsEnabled = _catalog.Rooms.Count > 0;
        _note.Text = _catalog.RoomsProblem;
        _note.IsVisible = _catalog.RoomsProblem.Length > 0;
    }

    /// <summary>Shows the list again: the search, the kind and the room; the counts of the chips follow the search and the room.</summary>
    private void Refresh(string? select = null)
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        var keep = select ?? Current;
        var items = new List<object>();
        if (_mode == EntityPickerMode.Room)
        {
            items.AddRange(_catalog.Rooms.Where(room => HomeAssistantEntities.Matches(room, _search.Text)).Select(room => new RoomItem(room)));
        }
        else
        {
            var areaId = (_room.SelectedItem as RoomFilter)?.AreaId;
            var found = HomeAssistantEntities.Filter(_catalog.Entities, _search.Text, null, areaId);
            var counts = HomeAssistantEntities.KindCounts(found);
            ((TextBlock)_allChip.Tag!).Text = Ui.FormatCount(found.Count);
            _allChip.IsChecked = _type is null;
            foreach (var (type, chip) in _typeChips)
            {
                ((TextBlock)chip.Tag!).Text = Ui.FormatCount(counts[type]);
                chip.IsChecked = _type == type;
                chip.IsVisible = counts[type] > 0 || _type == type;
            }

            var shown = _type is { } kind ? found.Where(entity => HomeAssistantEntities.KindOf(entity.Domain) == kind) : found;
            var groups = HomeAssistantEntities.Group(shown);
            foreach (var group in groups)
            {
                // without rooms there is only "Ohne Raum": no header needed
                if (groups.Count > 1 || group.AreaId.Length > 0)
                {
                    items.Add(new HeaderItem(group.Name, group.Entities.Count));
                }

                items.AddRange(group.Entities.Select(entity => new EntityItem(entity)));
            }
        }

        _list.ItemsSource = items;
        var chosen = items.FirstOrDefault(item => item is EntityItem entity && entity.Entity.EntityId == keep || item is RoomItem room && room.Room.Name == keep)
                     ?? items.FirstOrDefault(item => item is EntityItem or RoomItem);
        _list.SelectedItem = chosen;
        if (chosen is not null)
        {
            _list.ScrollIntoView(chosen);
        }

        _refreshing = false;
        ShowCount();
    }

    private void ShowCount()
    {
        var shown = _list.Items.Cast<object>().Count(item => item is EntityItem or RoomItem);
        _count.Text = _mode switch
        {
            EntityPickerMode.Room => F("{0} von {1}", "{0} of {1}", Texts.Count(shown, "Raum", "room", "Räume", "rooms"), _catalog.Rooms.Count),
            EntityPickerMode.Several => F("{0} von {1} · {2} gewählt", "{0} of {1} · {2} chosen",
                shown, Texts.Count(_catalog.Entities.Count, "Entität", "entity", "Entitäten", "entities"), _checked.Count),
            _ => F("{0} von {1} · ↑ ↓ wählen, Enter übernimmt, Esc schließt", "{0} of {1} · ↑ ↓ choose, Enter applies, Esc closes",
                shown, Texts.Count(_catalog.Entities.Count, "Entität", "entity", "Entitäten", "entities")),
        };
        _take.IsEnabled = _mode == EntityPickerMode.Several ? _checked.Count > 0 || Current.Length > 0 : Current.Length > 0;
    }

    private async Task ReloadAsync()
    {
        _reload.IsEnabled = false;
        try
        {
            _catalog = await HomeAssistantEntities.CatalogAsync(_connectionId, reload: true);
            LoadRooms();
            Refresh();
        }
        catch (BusinessException exception)
        {
            _note.Text = F("Neu laden ging nicht: {0}", "Could not reload: {0}", exception.Message);
            _note.IsVisible = true;
        }
        finally
        {
            _reload.IsEnabled = true;
        }
    }

    /// <summary>A header is no choice (keys and the pointer pass it); the rows are.</summary>
    private void OnSelectionChanged()
    {
        if (_list.SelectedItem is HeaderItem)
        {
            _list.SelectedItem = null;
        }

        if (!_refreshing)
        {
            ShowCount();
        }
    }

    private static void PrepareContainer(Control container, object? item)
    {
        var header = item is HeaderItem;
        container.IsHitTestVisible = !header;
        container.Focusable = !header;
        if (header)
        {
            container.MinHeight = 0;
            ((ListBoxItem)container).Padding = new Thickness(4, 10, 4, 2);
        }
        else
        {
            container.ClearValue(MinHeightProperty);
            container.ClearValue(TemplatedControl.PaddingProperty);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_room.IsDropDownOpen || e.Source is Visual source && source.FindAncestorOfType<ComboBox>(includeSelf: true) is not null)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Enter:
                Take();
                e.Handled = true;
                break;
            case Key.Down or Key.Up:
                Move(e.Key == Key.Down ? 1 : -1);
                e.Handled = true;
                break;
            case Key.Space when _mode == EntityPickerMode.Several && e.Source is not TextBox && _list.SelectedItem is EntityItem item:
                Toggle(item.Entity.EntityId);
                e.Handled = true;
                break;
        }
    }

    /// <summary>The next or previous entity or room (headers are passed).</summary>
    private void Move(int step)
    {
        var items = _list.Items.Cast<object>().ToList();
        var index = _list.SelectedItem is { } selected ? items.IndexOf(selected) : -1;
        for (var next = index + step; next >= 0 && next < items.Count; next += step)
        {
            if (items[next] is EntityItem or RoomItem)
            {
                _list.SelectedItem = items[next];
                _list.ScrollIntoView(items[next]);
                return;
            }
        }
    }

    private Control Build(object item)
    {
        switch (item)
        {
            case HeaderItem header:
                return new TextBlock
                {
                    Text = $"{header.Name} · {header.Count}",
                    FontSize = MatTokens.Type.FsSm,
                    FontWeight = FontWeight.SemiBold,
                }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
            case RoomItem room:
                return EntityViews.RoomRow(room.Room);
            case EntityItem { Entity: var entity } when _mode == EntityPickerMode.Several:
                var box = new CheckBox { IsChecked = _checked.Contains(entity.EntityId), Tag = entity.EntityId, IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0 };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 4, Margin = new Thickness(0, 6) };
                row.Children.Add(box);
                var line = EntityViews.Row(entity, showRoom: false);
                Grid.SetColumn(line, 1);
                row.Children.Add(line);
                return row;
            case EntityItem { Entity: var one }:
                var single = EntityViews.Row(one, showRoom: false);
                single.Margin = new Thickness(0, 6);
                return single;
            default:
                return new Panel();
        }
    }

    private object? ItemOf(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is ListBoxItem container)
            {
                return container.DataContext;
            }
        }

        return null;
    }

    private sealed record HeaderItem(string Name, int Count);

    private sealed record EntityItem(EntityChoice Entity);

    private sealed record RoomItem(RoomChoice Room);

    /// <summary>A room to keep to (null: every room, "": those in none).</summary>
    private sealed record RoomFilter(string? AreaId, string Name)
    {
        public override string ToString() => Name;
    }
}
