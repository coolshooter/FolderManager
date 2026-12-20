using System.Text;
using FolderManager.Data.Entities;
using FolderManager.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static FolderManager.Data.WorkspaceContext;

namespace FolderManager.Data;

/// <summary>
/// Queries workspace metadata and groups related writes into a single transaction.
/// </summary>
internal sealed class MetadataSession : IDisposable
{
    private const int QueryBatchSize = 500;

    private readonly WorkspaceContext context;
    private readonly IDbContextTransaction? transaction;
    private IQueryable<ItemRecord> Items => context.Items.AsNoTracking();

    /// <summary>
    /// Creates a read session or begins a serialized SQLite write transaction.
    /// </summary>
    internal MetadataSession(WorkspaceContext context, bool write)
    {
        this.context = context;
        try
        {
            transaction = write ? context.Database.BeginTransaction() : null;
        }
        catch
        {
            context.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Gets a persisted item and any shortcut target.
    /// </summary>
    internal StoredItem? Find(string id) => ResolvedItems().SingleOrDefault(row => row.Item.Id == id);

    /// <summary>
    /// Gets the metadata row owning a native path.
    /// </summary>
    internal ItemRecord? FindPath(string path) => Items.SingleOrDefault(item => item.Path == path);

    /// <summary>
    /// Gets direct children of the given workspace address.
    /// </summary>
    internal List<StoredItem> Children(string address) =>
        ResolvedItems().Where(row => row.Item.Parent == address).ToList();

    /// <summary>
    /// Reads all tracked native items.
    /// </summary>
    internal List<StoredItem> NativeItems() => ResolvedItems().Where(row => row.Item.Path != null).ToList();

    /// <summary>
    /// Reads missing records in native path order.
    /// </summary>
    internal List<StoredItem> MissingItems() => ResolvedItems().Where(row => row.Item.Missing != null)
        .OrderBy(row => row.Item.Path).ToList();

    /// <summary>
    /// Reads items of the requested kinds with a present item or target.
    /// </summary>
    internal List<StoredItem> AvailableItems(params int[] kinds) => ResolvedItems()
        .Where(row => kinds.Contains(row.Item.Kind) && (row.Target!.Missing ?? row.Item.Missing) == null)
        .ToList();

    /// <summary>
    /// Reads the items related to the given record.
    /// </summary>
    internal List<StoredItem> Related(string id)
    {
        var related = context.Relations.Where(row => row.A == id).Select(row => row.B)
            .Union(context.Relations.Where(row => row.B == id).Select(row => row.A));
        return ResolvedItems().Where(row => related.Contains(row.Item.Id))
            .OrderBy(row => EF.Functions.Collate(row.Item.Name, CaseInsensitiveCollation)).ToList();
    }

    /// <summary>
    /// Reads categories that directly contain an item or a shortcut to it.
    /// </summary>
    internal List<StoredItem> ContainingCategories(string id, int categoryKind)
    {
        var parents = Items.Where(item => item.Id == id || item.Target == id).Select(item => item.Parent);
        return ResolvedItems()
            .Where(row => row.Item.Kind == categoryKind &&
                parents.Contains(WorkspaceAddress.CategoryPrefix + row.Item.Id))
            .OrderBy(row => EF.Functions.Collate(row.Item.Name, CaseInsensitiveCollation)).ToList();
    }

    /// <summary>
    /// Reads a category hierarchy as workspace addresses and their direct parents.
    /// </summary>
    internal IReadOnlyDictionary<string, string?> CategoryParents(int categoryKind) => Items
        .Where(item => item.Kind == categoryKind).Select(item => new { item.Id, item.Parent })
        .ToDictionary(item => WorkspaceAddress.CategoryPrefix + item.Id, item => item.Parent,
            StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Checks for an existing virtual label, allowing the caller to specify exclusions.
    /// </summary>
    internal bool HasVirtualName(string parent, string name, string? except, bool ignoreUnpinnedAutomatic) =>
        Items.Any(item => item.Parent == parent && item.Path == null &&
            EF.Functions.Collate(item.Name, CaseInsensitiveCollation) == name && item.Id != except &&
            !(ignoreUnpinnedAutomatic && item.Automatic && item.Pin == 0));

    /// <summary>
    /// Inserts an item within the current transaction.
    /// </summary>
    internal void Insert(ItemRecord item)
    {
        context.Items.Add(item);
        Save();
    }

    /// <summary>
    /// Updates the observed name of a native item and clears its missing marker.
    /// </summary>
    internal void MarkSeen(string id, string name) => Items.Where(item => item.Id == id)
        .ExecuteUpdate(update => update.SetProperty(item => item.Name, name)
            .SetProperty(item => item.Missing, (long?)null));

    /// <summary>
    /// Sets the fingerprint recorded for the item.
    /// </summary>
    internal void SetFingerprint(string id, string fingerprint) => Items.Where(item => item.Id == id)
        .ExecuteUpdate(update => update.SetProperty(item => item.Fingerprint, fingerprint));

    /// <summary>
    /// Sets or clears a missing marker without overwriting an existing missing date.
    /// </summary>
    internal void SetMissing(string id, long? time) => Items
        .Where(item => item.Id == id && (time == null ? item.Missing != null : item.Missing == null))
        .ExecuteUpdate(update => update.SetProperty(item => item.Missing, time));

    /// <summary>
    /// Updates the saved location of a virtual item.
    /// </summary>
    internal void Move(string id, string parent, long time) => Items.Where(item => item.Id == id)
        .ExecuteUpdate(update => update.SetProperty(item => item.Parent, parent)
            .SetProperty(item => item.Modified, time));

    /// <summary>
    /// Updates an item's label and the labels of shortcuts that still match it.
    /// </summary>
    internal void Rename(string id, string previous, string name, long time) => Items
        .Where(item => item.Id == id || (item.Target == id && item.Name == previous))
        .ExecuteUpdate(update => update.SetProperty(item => item.Name, name)
            .SetProperty(item => item.Modified, time));

    /// <summary>
    /// Updates the pin level of an item.
    /// </summary>
    internal void SetPin(string id, int pin) => Items.Where(item => item.Id == id)
        .ExecuteUpdate(update => update.SetProperty(item => item.Pin, pin));

    /// <summary>
    /// Stores or removes a relationship between two ordered endpoints.
    /// </summary>
    internal void SetRelation(string first, string second, bool related)
    {
        var rows = context.Relations.Where(row => row.A == first && row.B == second);
        if (!related)
        {
            rows.ExecuteDelete();
        }
        else if (!rows.Any())
        {
            context.Relations.Add(new RelationRecord { A = first, B = second });
            Save();
        }
    }

    /// <summary>
    /// Checks for a shortcut to the given target under a specific parent.
    /// </summary>
    internal bool HasShortcut(string parent, string target) =>
        Items.Any(item => item.Parent == parent && item.Target == target);

    /// <summary>
    /// Updates the path of an item and the affected paths and parents below it.
    /// </summary>
    internal void RebasePaths(string source, string destination, string sourcePrefix,
        string destinationPrefix)
    {
        string? parent = Path.GetDirectoryName(destination);
        int length = SqliteTextLength(sourcePrefix);
        Items.Where(item => item.Path == source).ExecuteUpdate(update => update
            .SetProperty(item => item.Path, destination)
            .SetProperty(item => item.Parent, parent)
            .SetProperty(item => item.Missing, (long?)null));

        Items.Where(item => item.Path != null && item.Path != destination &&
            EF.Functions.Collate(item.Path.Substring(0, length), CaseInsensitiveCollation) == sourcePrefix)
            .ExecuteUpdate(update => update.SetProperty(item => item.Path,
                item => destinationPrefix + item.Path!.Substring(length)));

        Items.Where(item => item.Parent == source || item.Parent != null &&
            EF.Functions.Collate(item.Parent.Substring(0, length), CaseInsensitiveCollation) == sourcePrefix)
            .ExecuteUpdate(update => update.SetProperty(item => item.Parent,
                item => item.Parent == source ? destination :
                    destinationPrefix + item.Parent!.Substring(length)));
    }

    /// <summary>
    /// Marks a native path and its tracked descendants missing.
    /// </summary>
    internal void MarkNativeTreeMissing(string path, string prefix, long time)
    {
        int length = SqliteTextLength(prefix);
        Items.Where(item => item.Missing == null && (item.Path == path || item.Path != null &&
            EF.Functions.Collate(item.Path.Substring(0, length), CaseInsensitiveCollation) == prefix))
            .ExecuteUpdate(update => update.SetProperty(item => item.Missing, time));
    }

    /// <summary>
    /// Reads native descendants and virtual entries stored at or below a path.
    /// </summary>
    internal List<ItemRecord> EntriesBelowPath(string path, string prefix)
    {
        int length = SqliteTextLength(prefix);
        return Items.Where(item => item.Parent == path || item.Parent != null &&
            EF.Functions.Collate(item.Parent.Substring(0, length), CaseInsensitiveCollation) == prefix ||
            item.Path != null && EF.Functions.Collate(item.Path.Substring(0, length), CaseInsensitiveCollation) == prefix)
            .ToList();
    }

    /// <summary>
    /// Reads rows with any of the supplied parent addresses.
    /// </summary>
    internal IEnumerable<ItemRecord> EntriesIn(IEnumerable<string> addresses)
    {
        foreach (var batch in addresses.Chunk(QueryBatchSize))
        {
            foreach (var row in Items.Where(item => item.Parent != null && batch.Contains(item.Parent)))
            {
                yield return row;
            }
        }
    }

    /// <summary>
    /// Deletes the supplied items and lets the database cascade to references and totals.
    /// </summary>
    internal void DeleteItems(IEnumerable<string> ids)
    {
        foreach (var batch in ids.Chunk(QueryBatchSize))
        {
            Items.Where(item => batch.Contains(item.Id)).ExecuteDelete();
        }
    }

    /// <summary>
    /// Reads missing item IDs that exceed the age cutoff or the newest-record allowance.
    /// </summary>
    internal HashSet<string> ExpiredItems(long cutoff, int limit)
    {
        var missing = Items.Where(item => item.Missing != null);
        var overLimit = missing.OrderByDescending(item => item.Missing).ThenBy(item => item.Id)
            .Skip(limit).Select(item => item.Id);
        return missing.Where(item => item.Missing < cutoff || overLimit.Contains(item.Id))
            .Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Advances a workspace marker if no other write session has already advanced it.
    /// </summary>
    internal bool AdvanceState(string key, long value)
    {
        var rows = context.State.AsNoTracking().Where(state => state.Key == key);
        var previous = rows.Select(state => (long?)state.Value).SingleOrDefault();
        if (previous >= value)
        {
            return false;
        }

        if (previous is null)
        {
            context.State.Add(new WorkspaceState { Key = key, Value = value });
            Save();
        }
        else
        {
            rows.ExecuteUpdate(update => update.SetProperty(state => state.Value, value));
        }

        return true;
    }

    /// <summary>
    /// Streams daily usage facts for tracked items that are not marked missing.
    /// </summary>
    internal IEnumerable<DailyUsage> CurrentUsage(int firstDay) =>
        from total in context.Usage.AsNoTracking()
        join row in ResolvedItems() on total.Id equals row.Item.Id
        where total.Day >= firstDay && row.Item.Missing == null
        select new DailyUsage(row.Item.Id, row.Item.Path, row.Item.Parent, total.Day, total.Weight)
        {
            TargetPath = row.Target == null ? null : row.Target.Path
        };

    /// <summary>
    /// Streams daily usage for non-missing native paths, optionally scoped to a folder's descendants.
    /// </summary>
    /// <param name="prefix">Full folder path with a trailing separator, or null for all native paths.</param>
    /// <param name="firstDay">Earliest UTC day number to include.</param>
    internal IEnumerable<DailyUsage> NativeDescendantUsage(string? prefix, int firstDay)
    {
        var native = Items.Where(item => item.Missing == null && item.Path != null);
        if (prefix is not null)
        {
            int length = SqliteTextLength(prefix);
            native = native.Where(item => EF.Functions.Collate(item.Path!.Substring(0, length),
                CaseInsensitiveCollation) == prefix);
        }

        return ReadUsage(native, firstDay);
    }

    /// <summary>
    /// Accumulates a daily usage total within the session's write transaction.
    /// </summary>
    internal void AddUsage(string id, int day, double weight)
    {
        int updated = context.Usage.Where(row => row.Id == id && row.Day == day)
            .ExecuteUpdate(update => update.SetProperty(row => row.Weight, row => row.Weight + weight));
        if (updated == 0 && Items.Any(item => item.Id == id))
        {
            context.Usage.Add(new UsageRecord { Id = id, Day = day, Weight = weight });
            Save();
        }
    }

    /// <summary>
    /// Deletes daily totals for the supplied item IDs.
    /// </summary>
    internal void ClearUsage(IEnumerable<string> ids)
    {
        foreach (var batch in ids.Chunk(QueryBatchSize))
        {
            context.Usage.Where(row => batch.Contains(row.Id)).ExecuteDelete();
        }
    }

    /// <summary>
    /// Deletes daily totals older than the supplied cutoff.
    /// </summary>
    internal void PruneUsage(int firstDay) => context.Usage.Where(row => row.Day < firstDay).ExecuteDelete();

    /// <summary>
    /// Commits the session's writes.
    /// </summary>
    internal void Commit() => transaction!.Commit();

    /// <summary>
    /// Closes the session, rolling back an uncommitted write.
    /// </summary>
    public void Dispose()
    {
        transaction?.Dispose();
        context.Dispose();
    }

    private IQueryable<StoredItem> ResolvedItems() => Items.LeftJoin(Items, item => item.Target,
        target => target.Id, (item, target) => new StoredItem { Item = item, Target = target });

    private IQueryable<DailyUsage> ReadUsage(IQueryable<ItemRecord> items, int firstDay) =>
        from total in context.Usage.AsNoTracking()
        join item in items on total.Id equals item.Id
        where total.Day >= firstDay
        select new DailyUsage(item.Id, item.Path, item.Parent, total.Day, total.Weight);

    // SQLite substr counts Unicode code points; .NET string.Length counts UTF-16 code units.
    private static int SqliteTextLength(string text) => text.EnumerateRunes().Count();

    private void Save()
    {
        try
        {
            context.SaveChanges();
            context.ChangeTracker.Clear();
        }
        catch (DbUpdateException error)
        {
            throw new IOException("Could not save workspace metadata.", error);
        }
    }
}
