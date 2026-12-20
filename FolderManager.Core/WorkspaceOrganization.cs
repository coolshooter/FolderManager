using FolderManager.Data;
using FolderManager.Data.Entities;

namespace FolderManager.Core;

public sealed partial class Workspace
{
    /// <summary>
    /// Builds a direct route through the destination's category parents, starting at Home or a folder.
    /// A filesystem destination starts at its full physical path.
    /// </summary>
    public NavigationHistory.Visit GetDestinationRoute(Location location)
    {
        if (location.CategoryId is null)
        {
            return new(location, null, false, []);
        }

        using var metadata = store.Open();
        var ancestors = new Stack<Location>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (Location? step = location; step is not null && seen.Add(step.Address);
             step = step.CategoryId is { } id ? CategoryParent(metadata, id) : null)
        {
            ancestors.Push(step);
        }

        var visit = new NavigationHistory.Visit(ancestors.Pop(), null, false, []);
        while (ancestors.TryPop(out var step))
        {
            visit = new(step, visit, false, []);
        }

        return visit;
    }

    /// <summary>
    /// Resolves backslash-separated child names from a known visit, retaining each label and link step.
    /// The last step may be a file, in which case its location has the file's physical path.
    /// </summary>
    /// <param name="start">The visit from which to resolve the remaining child names.</param>
    /// <param name="address">The child names after the starting visit, separated by backslashes.</param>
    public NavigationHistory.Visit ResolveChildRoute(NavigationHistory.Visit start, string address)
    {
        var visit = start;
        using var metadata = store.Open();
        foreach (string name in address.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var location = visit.Location;
            if (name == ".")
            {
                continue;
            }

            if (name == "..")
            {
                if (Parent(location) is { } parentLocation)
                {
                    visit = visit.Origin is { } origin && origin.Location.SameAs(parentLocation)
                        ? origin : new(parentLocation, null, false, []);
                }

                continue;
            }

            string? native = location.Path is { } parent ? Path.Combine(parent, name) : null;
            if (native is not null && (Directory.Exists(native) || File.Exists(native)))
            {
                visit = new(new Location(native), visit, false, [], name);
                continue;
            }

            var child = metadata.Children(location.Address).Select(ToWorkspaceItem)
                .Where(item => !item.Missing && (item.IsLink || item.Kind == ItemKind.Category) &&
                    item.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item.Automatic).FirstOrDefault();
            var destination = child switch
            {
                { IsFile: true, Path: { } file } => new Location(file),
                { IsFile: false } => child.Destination(),
                _ when native is not null => new Location(native),
                _ => throw new IOException($"Location not found: {name}")
            };
            visit = new(destination, visit, child?.IsLink == true, [], name);
        }

        return visit;
    }

    /// <summary>
    /// Creates a category, native folder, or text file. A file created inside a category is linked there.
    /// </summary>
    public WorkspaceItem Create(Location parent, string name, ItemKind kind)
    {
        name = NativePaths.ValidateName(name);
        if (kind == ItemKind.Category)
        {
            using var metadata = store.Open(write: true);
            EnsureName(metadata, parent, name);
            string id = NewId();
            metadata.Insert(new ItemRecord
            {
                Id = id, Kind = (int)kind, Name = name, Parent = parent.Address, Modified = Now()
            });
            metadata.Commit();
            return Find(id)!;
        }

        var native = parent.Path is null ? NativeContainer(parent) : parent;
        string path = Path.Combine(native.Path!, name);
        using (var metadata = store.Open(write: true))
        {
            EnsureName(metadata, native, name);
            if (!parent.SameAs(native))
            {
                EnsureName(metadata, parent, name);
            }

            if (kind == ItemKind.Folder)
            {
                NativeFiles.CreateDirectoryExclusive(path);
            }
            else
            {
                using var stream = File.Open(path, FileMode.CreateNew);
            }

            var item = new WorkspaceItem(null, name, kind, path);
            string? link = parent.Path is null ? InsertLink(metadata, parent, item, name) : null;
            metadata.Commit();
            return link is null ? item : Find(link)!;
        }
    }

    /// <summary>
    /// Creates a separate link to a real item or to the target of an existing link.
    /// </summary>
    public WorkspaceItem CreateLink(Location parent, WorkspaceItem item, string? label = null)
    {
        var real = item.TargetId is { } id ? Find(id) ?? throw new IOException("The target is missing.") : item;
        using var metadata = store.Open(write: true);
        if (parent.CategoryId is { } categoryId && metadata.Find(categoryId)?.Item.Kind != (int)ItemKind.Category)
        {
            throw new IOException("The destination category no longer exists.");
        }

        string name = NativePaths.ValidateName(label ?? real.Name);
        if (real.Path is { } path && parent.Path is not null &&
            parent.SameAs(new Location(Path.GetDirectoryName(path))))
        {
            throw new IOException("The target is already a native item in this folder.");
        }

        EnsureName(metadata, parent, name);
        string linkId = InsertLink(metadata, parent, real, name);
        metadata.Commit();
        return Find(linkId)!;
    }

    /// <summary>
    /// Adds or removes a two-way semantic relationship between the selected entries.
    /// </summary>
    public void SetRelation(WorkspaceItem first, WorkspaceItem second, bool related)
    {
        using var metadata = store.Open(write: true);
        string a = TrackReference(metadata, first);
        string b = TrackReference(metadata, second);
        if (a == b)
        {
            throw new ArgumentException("Choose two different items.");
        }

        if (string.CompareOrdinal(a, b) > 0)
        {
            (a, b) = (b, a);
        }

        metadata.SetRelation(a, b, related);
        metadata.Commit();
    }

    /// <summary>
    /// Sets pin level zero (none), one (pinned), or two (double pinned).
    /// </summary>
    public void SetPin(WorkspaceItem item, int pin)
    {
        using var metadata = store.Open(write: true);
        string id = TrackReference(metadata, item);
        metadata.SetPin(id, Math.Clamp(pin, 0, 2));
        metadata.Commit();
    }

    private Location NativeContainer(Location location)
    {
        for (Location? parent = location; parent is not null; parent = Parent(parent))
        {
            if (parent.Path is not null)
            {
                return parent;
            }
        }

        throw new IOException("Open a filesystem folder to create a file or folder.");
    }

    private static ItemKind LinkKind(ItemKind kind) => kind switch
    {
        ItemKind.Folder => ItemKind.FolderLink,
        ItemKind.File => ItemKind.FileLink,
        _ => ItemKind.CategoryLink
    };

    private static string TrackReference(MetadataSession metadata, WorkspaceItem item) =>
        item.IsLink ? item.Id! : Track(metadata, item);

    private static string InsertLink(MetadataSession metadata, Location parent, WorkspaceItem real,
        string name) => InsertShortcut(metadata, parent.Address, real.Kind, name, Track(metadata, real));

    private static string InsertShortcut(MetadataSession metadata, string parent, ItemKind kind, string name,
        string target, bool automatic = false)
    {
        string linkId = NewId();
        metadata.Insert(new ItemRecord
        {
            Id = linkId, Kind = (int)LinkKind(kind), Name = name, Parent = parent,
            Target = target, Modified = Now(), Automatic = automatic
        });
        return linkId;
    }

    private static void EnsureName(MetadataSession metadata, Location parent, string name, string? except = null)
    {
        if (!NameAvailable(metadata, parent, name, except))
        {
            throw new IOException("This location already has an item with that name.");
        }
    }

    private static bool NameAvailable(MetadataSession metadata, Location parent, string name,
        string? except = null)
    {
        if (parent.Path is { } path &&
            (File.Exists(Path.Combine(path, name)) || Directory.Exists(Path.Combine(path, name))))
        {
            return false;
        }

        return !metadata.HasVirtualName(parent.Address, name, except, parent.IsHome);
    }
}
