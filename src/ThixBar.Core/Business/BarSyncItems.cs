using MatCloud.Contract;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// ThixBar's items in the general sync of MatCloud (app "bar"): the data sources (collection "connections") and the widgets ("widgets2"; the
/// widgets of ThixBar 0.1 in "widgets" are still read and become values; see <see cref="EntityKinds.Collection"/>), key = the GUID of the row, data =
/// the record as JSON – the same JSON the store keeps. The last writer wins by UpdatedAt (MatCloud's rule). No secret is in an item: tokens,
/// passwords, API keys and secret headers stay on each device, and so does what this computer trusts or hides.
/// </summary>
internal static class BarSyncItems
{
    /// <summary>
    /// The items for a pending row: its item – and for a deleted widget also the tombstone in the collection of ThixBar 0.1, so a computer still
    /// on 0.1 drops it too. Empty when the row is gone meanwhile or too large for the cloud.
    /// </summary>
    public static IReadOnlyList<SyncItemDto> ToItems(PendingRow row)
    {
        if (ToItem(row) is not { } item)
        {
            return [];
        }

        return row is { IsDeleted: true, Kind: EntityKind.Widget }
            ? [item, item with { Collection = EntityKinds.LegacyWidgets }]
            : [item];
    }

    /// <summary>The item for a pending row (null when the row is gone meanwhile or too large for the cloud).</summary>
    public static SyncItemDto? ToItem(PendingRow row)
    {
        var collection = EntityKinds.Collection(row.Kind);
        var key = row.Id.ToString("D");
        if (row.IsDeleted)
        {
            return new SyncItemDto { Collection = collection, Key = key, UpdatedAt = row.ClientUpdateDate, IsDeleted = true };
        }

        var data = BarStore.ReadData(row.Kind, row.Id);
        if (data is null || data.Length > SyncContract.MaxDataLength)
        {
            return null;
        }

        return new SyncItemDto { Collection = collection, Key = key, Data = data, UpdatedAt = row.ClientUpdateDate };
    }

    /// <summary>Whether the stored widget was edited with values and controls (not only taken over from 0.1).</summary>
    private static bool IsOfToday(EntityKind kind, Guid id) => kind == EntityKind.Widget && BarStore.Find<Widget>(id) is { Legacy: false };

    /// <summary>What only this device knew of a row the cloud deleted.</summary>
    private static void ForgetDeviceData(EntityKind kind, Guid id)
    {
        if (kind == EntityKind.Connection)
        {
            ConnectionService.ForgetDeviceData(id);
        }
        else
        {
            WidgetService.ForgetDeviceData(id);
        }
    }

    public static int OrderOf(SyncItemDto item) => EntityKinds.FromCollection(item.Collection) is { } kind ? (int)kind : int.MaxValue;

    /// <summary>Applies an item of the cloud here (when it is newer than what this computer has).</summary>
    public static void Apply(SyncItemDto item)
    {
        if (EntityKinds.FromCollection(item.Collection) is not { } kind || !Guid.TryParse(item.Key, out var id))
        {
            return;
        }

        var local = BarStore.StateOf(kind, id);
        if (local is { } known && known.Updated >= item.UpdatedAt)
        {
            return;
        }

        var fromLegacy = item.Collection == EntityKinds.LegacyWidgets;
        if (fromLegacy && !item.IsDeleted && item.Data is not null && local is { IsDeleted: false } && IsOfToday(kind, id))
        {
            // a computer still on 0.1 wrote its old copy back (a move, an interval): it cannot carry values or controls – the widget here stays
            return;
        }

        if (item.IsDeleted || item.Data is null)
        {
            if (local is { IsDeleted: false })
            {
                // deleted on 0.1 (only in "widgets"): the tombstone goes on to "widgets2", else a copy there would come back one day
                BarStore.Delete(kind, id, fromLegacy ? item.UpdatedAt : AppClock.Stamp(), keepTombstone: fromLegacy);
                ForgetDeviceData(kind, id);

                DataEvents.Raise(kind, id, isRemote: true);
            }

            return;
        }

        if (BarStore.Deserialize(kind, item.Data) is not { } entity || entity.Id != id)
        {
            Log.Warning($"Sync: item {item.Collection}/{item.Key} could not be read");
            return;
        }

        BarStore.Save(entity with { UpdateDate = item.UpdatedAt }, SyncState.Synced);
        DataEvents.Raise(kind, id, isRemote: true);
    }
}
