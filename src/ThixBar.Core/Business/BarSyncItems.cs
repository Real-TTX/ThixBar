using MatCloud.Contract;
using ThixBar.Core.Infrastructure;
using ThixBar.Core.Models;

namespace ThixBar.Core.Business;

/// <summary>
/// ThixBar's items in the general sync of MatCloud (app "bar"): the data sources (collection "connections") and the widgets ("widgets";
/// see <see cref="EntityKinds.Collection"/>), key = the GUID of the row, data = the record as JSON – the same JSON the store keeps. The last writer
/// wins by UpdatedAt (MatCloud's rule). No secret is in an item: tokens, passwords, API keys and secret headers stay on each device, and so does what this computer trusts or hides.
/// </summary>
internal static class BarSyncItems
{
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
        if (local is { } known && known.Updated >= item.UpdatedAt)
        {
            return;
        }

        if (item.IsDeleted || item.Data is null)
        {
            if (local is { IsDeleted: false })
            {
                BarStore.Delete(kind, id, AppClock.Stamp(), keepTombstone: false);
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
