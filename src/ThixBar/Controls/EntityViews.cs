using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixBar.Core.Business;
using ThixBar.Core.Models;

namespace ThixBar.Controls;

/// <summary>
/// An entity and a room of Home Assistant as the form and the picker show them – ONE code base for the field, the rows of the picker and the
/// chips of a sum: the icon of its domain (in the accent when it is on), the friendly name, the id in mono and muted, the state with its unit and
/// the room; a room with what is in it and how many entities.
/// </summary>
internal static class EntityViews
{
    /// <summary>An entity in a row: icon, name, id – state and room on the right.</summary>
    public static Control Row(EntityChoice entity, bool showRoom = true)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(Tile(HomeAssistantEntities.IconOf(entity.EntityId), HomeAssistantEntities.IsOn(entity)));
        var names = TwoLines(entity.Name, entity.EntityId, mono: true);
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var state = TwoLines(HomeAssistantEntities.StateText(entity), showRoom ? entity.Area : "", mono: false, alignRight: true);
        state.MaxWidth = 220;
        Grid.SetColumn(state, 2);
        row.Children.Add(state);
        AutomationProperties.SetName(row, entity.EntityId);
        return row;
    }

    /// <summary>A room in a row: icon, name, what is in it ("4 Lichter, 2 an · 21,5 °C") – how many entities on the right.</summary>
    public static Control RoomRow(RoomChoice room)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        row.Children.Add(Tile("home", room.Entities.Any(HomeAssistantEntities.IsOn)));
        var names = TwoLines(room.Name, HomeAssistantEntities.RoomSummary(room), mono: false);
        Grid.SetColumn(names, 1);
        row.Children.Add(names);
        var count = Muted(Texts.Count(room.Entities.Count, "Entität", "entity", "Entitäten", "entities"));
        count.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(count, 2);
        row.Children.Add(count);
        AutomationProperties.SetName(row, room.Name);
        return row;
    }

    /// <summary>A chosen entity of a sum as a chip with a button that takes it out.</summary>
    public static Control Chip(string entityId, EntityChoice? entity, Action remove)
    {
        var name = entity?.Name ?? entityId;
        var close = new Button
        {
            Content = new MatIcon { Icon = "x", Size = 12 },
            Padding = new Thickness(0),
            Width = 20,
            Height = 20,
            MinWidth = 0,
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
        }.Themed("MatButton.Icon");
        PageLayout.Named(close, F("{0} entfernen", "Remove {0}", name));
        ToolTip.SetTip(close, T("Entfernen", "Remove"));
        close.Click += (_, _) => remove();
        var text = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, FontSize = MatTokens.Type.FsSm, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(text, entity is null ? entityId : $"{entityId} · {HomeAssistantEntities.StateText(entity)}");
        var icon = new MatIcon { Icon = HomeAssistantEntities.IconOf(entityId), Size = 14, VerticalAlignment = VerticalAlignment.Center }
            .Use(MatIcon.ForegroundProperty, entity is not null && HomeAssistantEntities.IsOn(entity) ? "Mat.AccentText" : "Mat.TextMuted");
        var chip = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 3, 3, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { icon, text, close } },
        };
        chip.Use(Border.BackgroundProperty, "Mat.Surface").Use(Border.BorderBrushProperty, "Mat.Border").Use(Border.CornerRadiusProperty, "Mat.RadiusPill");
        AutomationProperties.SetName(chip, entityId);
        return chip;
    }

    /// <summary>The square behind the icon: the tint of the accent when the thing is on.</summary>
    private static Border Tile(string icon, bool on)
    {
        var tile = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new MatIcon { Icon = icon, Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                .Use(MatIcon.ForegroundProperty, on ? "Mat.AccentText" : "Mat.TextMuted"),
        };
        return tile.Use(Border.BackgroundProperty, on ? "Mat.AccentSoft" : "Mat.Surface3");
    }

    private static StackPanel TwoLines(string first, string second, bool mono, bool alignRight = false)
    {
        var alignment = alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        var top = new TextBlock { Text = first, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = alignment, FontWeight = alignRight ? FontWeight.Normal : FontWeight.Medium };
        var panel = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { top } };
        if (second.Length > 0)
        {
            var bottom = Muted(second);
            bottom.HorizontalAlignment = alignment;
            if (mono)
            {
                bottom.FontFamily = MatTheme.MonoFont();
            }

            panel.Children.Add(bottom);
        }

        return panel;
    }

    private static TextBlock Muted(string text) =>
        new TextBlock { Text = text, FontSize = MatTokens.Type.FsXs, TextTrimming = TextTrimming.CharacterEllipsis }.Use(TextBlock.ForegroundProperty, "Mat.TextMuted");
}
