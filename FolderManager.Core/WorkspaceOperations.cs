using FolderManager.Data;
using FolderManager.Data.Entities;
using Microsoft.VisualBasic.FileIO;

namespace FolderManager.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// Renames a native item, category, or link. A link rename changes only its label.
    /// </summary>
    public WorkspaceItem Rename(WorkspaceItem item, string name)
    {
        name = NativePaths.ValidateName(name);
        if (item.Name == name)
        {
            return item;
        }

        if (!item.IsLink && item.Path is { } path)
        {
            string parent = Path.GetDirectoryName(path) ?? throw new IOException("A drive root cannot be renamed.");
            string destination = Path.Combine(parent, name);
            MoveNative(item, destination);
            return item with { Name = name, Path = destination };
        }

        using var metadata = store.Open(write: true);
        var location = CategoryParent(metadata, item.Id!) ??
            throw new IOException("The item no longer exists.");
        EnsureName(metadata, location, name, item.Id);
        metadata.Rename(item.Id!, item.Name, name, Now());
        metadata.Commit();
        return Find(item.Id)!;
    }

    /// <summary>
    /// Copies or moves an item into the destination pane without overwriting existing content.
    /// </summary>
    public WorkspaceItem Transfer(WorkspaceItem item, Location destination, bool move)
    {
        if (!Exists(destination))
        {
            throw new IOException("The destination no longer exists.");
        }

        if (!item.IsLink && item.Path is { } source)
        {
            if (!(item.IsFile ? File.Exists(source) : Directory.Exists(source)))
            {
                throw new IOException($"The source no longer exists: {source}");
            }

            if (destination.Path is not { } folder)
            {
                if (move)
                {
                    throw new IOException("A category does not physically hold files. Copy to add a link instead.");
                }

                return CreateLink(destination, item);
            }

            if (NativePaths.Within(folder, source))
            {
                throw new IOException("Choose a destination outside the selected item.");
            }

            using var read = store.Open();
            string name = TransferName(read, destination, item, move);
            string target = Path.Combine(folder, name);
            if (move)
            {
                MoveNative(item, target);
                return item with { Name = name, Path = target };
            }

            NativeFiles.Copy(source, target, item.IsFile);
            return item with { Id = null, Name = name, Path = target, Pin = 0, Usage = 0 };
        }

        using var metadata = store.Open(write: true);
        var stored = (item.Id is { } sourceId ? metadata.Find(sourceId) : null) ??
            throw new IOException("The source item no longer exists.");
        item = ToWorkspaceItem(stored);
        for (Location? parent = destination; parent?.CategoryId is { } category;
             parent = CategoryParent(metadata, category))
        {
            if (parent.CategoryId == item.Id)
            {
                throw new IOException("Choose a destination outside the selected category.");
            }
        }

        string copyName = TransferName(metadata, destination, item, move);
        string id = item.Id!;
        if (move)
        {
            metadata.Move(id, destination.Address, Now());
        }
        else
        {
            id = CopyVirtual(metadata, item, destination, copyName);
        }

        metadata.Commit();
        return Find(id)!;
    }

    /// <summary>
    /// Recycles native entries or removes virtual entries. Removing a link preserves its target's usage.
    /// </summary>
    public void Remove(WorkspaceItem item)
    {
        if (!item.IsLink && item.Path is { } path)
        {
            if (Path.GetDirectoryName(path) is null)
            {
                throw new IOException("A drive root cannot be deleted.");
            }

            if (item.IsFile)
            {
                FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            else
            {
                FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
        }

        using var metadata = store.Open(write: true);
        if (!item.IsLink && item.Path is { } native)
        {
            // Keep metadata available for files restored from the Recycle Bin.
            metadata.MarkNativeTreeMissing(native, NativePaths.Prefix(native), Now());
            PromoteNativeBranch(metadata, native);
        }
        else
        {
            RemoveTree(metadata, item.Id!);
        }

        metadata.Commit();
    }

    private void MoveNative(WorkspaceItem item, string destination)
    {
        string source = item.Path!;
        if (source == destination)
        {
            return;
        }

        using var metadata = store.Open(write: true);
        if (!source.Equals(destination, StringComparison.OrdinalIgnoreCase))
        {
            var location = new Location(Path.GetDirectoryName(destination));
            EnsureName(metadata, location, NativePaths.Name(destination));
        }

        RebaseMetadata(metadata, source, destination);
        NativeFiles.Move(source, destination, item.IsFile);
        try
        {
            if (!string.Equals(Path.GetDirectoryName(source), Path.GetDirectoryName(destination),
                    StringComparison.OrdinalIgnoreCase))
            {
                PromoteNativeBranch(metadata, source);
                PromoteNativeBranch(metadata, destination);
            }

            metadata.Commit();
        }
        catch
        {
            NativeFiles.Move(destination, source, item.IsFile);
            throw;
        }
    }

    private static void RebaseMetadata(MetadataSession metadata, string source, string destination)
    {
        if (metadata.FindPath(source) is { } item)
        {
            metadata.Rename(item.Id, item.Name, NativePaths.Name(destination), Now());
        }

        metadata.RebasePaths(source, destination, NativePaths.Prefix(source), NativePaths.Prefix(destination));
    }

    private static string TransferName(MetadataSession metadata, Location destination, WorkspaceItem item,
        bool move)
    {
        if (NameAvailable(metadata, destination, item.Name))
        {
            return item.Name;
        }

        if (move)
        {
            throw new IOException("The destination already has an item with that name.");
        }

        string extension = item.IsFile ? Path.GetExtension(item.Name) : "";
        string stem = item.Name[..(item.Name.Length - extension.Length)];
        for (int index = 1; ; index++)
        {
            string suffix = index == 1 ? " — Copy" : $" — Copy ({index})";
            string name = stem[..Math.Min(stem.Length, Math.Max(1, 255 - suffix.Length - extension.Length))] +
                suffix + extension;
            if (NameAvailable(metadata, destination, name))
            {
                return name;
            }
        }
    }

    private static string CopyVirtual(MetadataSession metadata, WorkspaceItem item, Location destination,
        string name)
    {
        string id = NewId();
        metadata.Insert(new ItemRecord
        {
            Id = id, Kind = (int)item.Kind, Name = name, Parent = destination.Address,
            Target = item.TargetId, Modified = Now()
        });
        if (item.Kind == ItemKind.Category)
        {
            var children = metadata.Children(new Location(null, item.Id).Address).Select(ToWorkspaceItem);
            foreach (var child in children)
            {
                CopyVirtual(metadata, child, new Location(null, id), child.Name);
            }
        }

        return id;
    }

    private static void RemoveTree(MetadataSession metadata, string id)
    {
        if (metadata.Find(id)?.Item is { } root)
        {
            metadata.DeleteItems(WalkHierarchy(metadata, [root], row =>
                row.Path is { } path ? [new Location(null, row.Id).Address, path] :
                    [new Location(null, row.Id).Address]));
        }
    }

    private static HashSet<string> WalkHierarchy(MetadataSession metadata, IEnumerable<ItemRecord> roots,
        Func<ItemRecord, IEnumerable<string>> childAddresses)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var current = roots.Where(row => ids.Add(row.Id)).ToList();
        while (current.Count > 0)
        {
            current = metadata.EntriesIn(current.SelectMany(childAddresses))
                .Where(row => ids.Add(row.Id)).ToList();
        }

        return ids;
    }
}
