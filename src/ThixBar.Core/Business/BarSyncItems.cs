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
        var fromLegacy = item.Collection == EntityKinds.LegacyWidgets;
        var incoming = item.IsDeleted || item.Data is null ? null : BarStore.Deserialize(kind, item.Data);
        var localWidget = kind == EntityKind.Widget && local is { IsDeleted: false } ? BarStore.Find<Widget>(id) : null;

        // a widget of today replaces a copy of 0.1 here even when that copy is newer (a 0.1 write this computer took before it knew "widgets2")
        var todayOverLegacy = localWidget is { Legacy: true } && incoming is Widget { Legacy: false };
        if (local is { } known && known.Updated >= item.UpdatedAt && !todayOverLegacy)
        {
            return;
        }

        if ((fromLegacy || incoming is Widget { Legacy: true }) && incoming is not null && localWidget is { Legacy: false })
        {
            // a copy of 0.1 (from "widgets", or passed on unchanged) cannot carry values or controls: the widget of today here stays
            if (!fromLegacy)
            {
                // "widgets2" keeps that newer copy and would refuse this widget's older stamp again and again: stamped just after it (not "now":
                // a later change or deletion made elsewhere still wins), it goes up
                BarStore.Save(localWidget with { UpdateDate = item.UpdatedAt.AddMilliseconds(1) });
            }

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

        if (incoming is not { } entity || entity.Id != id)
        {
            Log.Warning($"Sync: item {item.Collection}/{item.Key} could not be read");
            return;
        }

        BarStore.Save(entity with { UpdateDate = item.UpdatedAt }, SyncState.Synced);
        DataEvents.Raise(kind, id, isRemote: true);
    }
}
