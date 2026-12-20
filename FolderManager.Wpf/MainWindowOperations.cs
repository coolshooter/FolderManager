using System.IO;
using System.Windows;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private async Task ShowRecovery()
    {
        var dialog = new RecoveryWindow(this, workspace, OpenFolderInNewWindow);
        dialog.ShowDialog();
        await ReloadAll();
        await CheckSyncAsync();
    }

    private static void OpenFolderInNewWindow(string folderPath)
    {
        var window = new MainWindow(folderPath, dualPaneOverride: false);
        window.Show();
    }

    private async Task StartEditor(WorkspaceItem item)
    {
        if (item.Path is null)
        {
            return;
        }

        var editor = new EditorWindow(this, item.Path, settings.SyntaxColors, colors =>
        {
            var next = settings with { SyntaxColors = new(colors) };
            next.Save(SettingsFile);
            workspace.Settings = settings = next;
        });
        editors.Add(editor);
        editor.Closed += (_, _) => editors.Remove(editor);
        editor.Show();
        await RecordUse(() => item);
    }

    private async Task Create(ItemKind kind)
    {
        var pane = active;
        string? name = PromptWindow.Ask(this, $"New {kind.ToString().ToLowerInvariant()}", "Name",
            kind == ItemKind.File ? "untitled.txt" : "", $"Location: {pane.Location.Address}",
            "Create", NativePaths.ValidateName);
        if (name is null)
        {
            return;
        }

        var item = await Task.Run(() => workspace.Create(pane.Location, name, kind));
        await Reveal(pane, [item]);
        Status.Text = $"Created {item.Name}.";
        if (kind == ItemKind.File)
        {
            await StartEditor(item);
        }
    }

    private async Task Rename(WorkspaceItem item)
    {
        var pane = active;
        string? name = PromptWindow.Ask(this, item.IsLink ? "Rename link" : $"Rename {item.TypeName.ToLowerInvariant()}",
            "Name", item.Name, item.IsLink ? "Only the label changes. The target keeps its name." :
            $"Location: {pane.Location.Address}", "Rename", NativePaths.ValidateName);
        if (name is null)
        {
            return;
        }

        await ApplyRename(pane, item, name);
    }

    private async Task ApplyRename(PaneState pane, WorkspaceItem item, string name)
    {
        var updated = await Task.Run(() => workspace.Rename(item, name));
        ApplyRelocation(item, updated);
        await Reveal(pane, [updated]);
        Status.Text = $"Renamed to {name}.";
    }

    private Task Transfer(bool move) => Transfer(Other, Other.Location, active.View.Selection, move);

    private async Task Transfer(PaneState destination, Location target, IReadOnlyList<WorkspaceItem> items,
        bool move, bool confirm = true, Action<WorkspaceItem>? onTransferred = null)
    {
        string targetLabel = target.Path ?? workspace.Name(target);
        string verb = move ? "Move" : "Copy";
        string label = items.Count == 1 ? items[0].Name : $"{items.Count} items";
        string note = !move && target.Path is null && items.Any(item => !item.IsLink && item.Path is not null)
            ? "\nFiles and folders will be added as links."
            : items.Any(item => item.IsLink) ? "\nLink targets will stay where they are." : "";
        if (confirm && MessageBox.Show(this, $"{verb} {label} to:\n{targetLabel}{note}",
            $"{verb} to {destination.Side.ToLowerInvariant()} pane", MessageBoxButton.OKCancel,
            MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        var transferred = new List<WorkspaceItem>();
        await WithBusy($"{verb} in progress…", async () =>
        {
            try
            {
                foreach (var item in items)
                {
                    var updated = await Task.Run(() => workspace.Transfer(item, target, move));
                    transferred.Add(updated);
                    onTransferred?.Invoke(item);
                    if (move)
                    {
                        ApplyRelocation(item, updated);
                    }
                }
            }
            finally
            {
                if (destination.Location.SameAs(target))
                {
                    await Reveal(destination, transferred);
                }
                else
                {
                    await ReloadAll();
                }
            }

            Status.Text = $"{(move ? "Moved" : "Copied")} {label}.";
        });
    }

    private async Task DeleteSelection()
    {
        var source = active;
        var location = source.Location;
        var selected = source.View.Selection;
        var itemOrder = source.View.GetItemOrder();
        string label = selected.Count == 1 ? selected[0].Name : $"{selected.Count} items";
        string note = selected.All(item => item.IsLink)
            ? "Only the selected links will be deleted. Target items and their usage history will be kept."
            : "Windows will handle recycling filesystem items. Categories and links are removed from the workspace.";

        if (MessageBox.Show(this, $"Remove {label}?\n\n{note}", "Remove items", MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }

        await WithBusy("Removing items…", async () =>
        {
            try
            {
                foreach (var item in selected)
                {
                    var locations = new[] { left, right }.Where(pane => !item.IsLink &&
                        (item.Path is { } path && pane.Location.Path is { } current &&
                            NativePaths.Within(current, path) ||
                         item.Kind == ItemKind.Category && pane.Location.CategoryId is not null))
                        .Select(pane => (Pane: pane, Fallback: ExistingParentOutside(pane.Location, item))).ToArray();
                    await Task.Run(() => workspace.Remove(item));
                    foreach (var (pane, fallback) in locations.Where(pair => !workspace.Exists(pair.Pane.Location)))
                    {
                        pane.History.Push(fallback ?? HomeDestination);
                    }
                }
            }
            finally
            {
                await ReloadAll();
                if (source.Location.SameAs(location) && source.View.SelectAfterRemoval(itemOrder, selected) &&
                    source == active)
                {
                    source.View.FocusList();
                }
            }

            Status.Text = $"Removed {label}.";
        });
        await CheckSyncAsync();
    }

    private Location? ExistingParentOutside(Location location, WorkspaceItem item)
    {
        for (Location? current = location; current is not null; current = workspace.Parent(current))
        {
            if (item.Path is { } path && current.Path is { } address && !NativePaths.Within(address, path))
            {
                return current;
            }

            if (item.Kind == ItemKind.Category && current.CategoryId == item.Id)
            {
                return workspace.Parent(current);
            }
        }

        return null;
    }

    private async Task CreateLinkFromPath()
    {
        var pane = active;
        var location = PromptWindow.Ask(this, "New link from path", "Target path or category address", "",
            $"The link will appear in {pane.Location.Address}.", "Continue", text =>
            {
                var address = ParseAddress(pane, text);
                if (address.IsHome || !workspace.Exists(address) &&
                    (address.Path is null || !File.Exists(address.Path)))
                {
                    throw new IOException("The target does not exist.");
                }

                return address.Address;
            });
        if (location is null)
        {
            return;
        }

        var target = Location.Parse(location);
        var item = target.Path is { } path && File.Exists(path)
            ? new WorkspaceItem(null, NativePaths.Name(path), ItemKind.File, path) : workspace.LocationItem(target)!;
        await CreateLink(pane, item);
    }

    private async Task LinkSelection() => await CreateLink(Other, active.View.Selection[0]);

    private Task CreateLink(PaneState pane, WorkspaceItem item) => CreateLink(pane.Location, item, pane);

    private async Task CreateLink(Location destination, WorkspaceItem item, PaneState? pane = null)
    {
        if (busy)
        {
            return;
        }

        var target = item.TargetId is { } id ? workspace.Find(id) : item;
        if (target is null)
        {
            throw new IOException("The link target is missing.");
        }

        string? name = PromptWindow.Ask(this, "New link", "Label", target.Name,
            $"Destination: {destination.Path ?? workspace.Name(destination)}", "Create", NativePaths.ValidateName);
        if (name is null)
        {
            return;
        }

        var link = await Task.Run(() => workspace.CreateLink(destination, target, name));
        pane ??= !active.Navigating && active.Location.SameAs(destination) ? active :
            settings.DualPane && relations is null && !Other.Navigating && Other.Location.SameAs(destination)
                ? Other : null;
        if (pane?.Location.SameAs(destination) == true)
        {
            await Reveal(pane, [link]);
        }
        else
        {
            await ReloadAll();
        }

        Status.Text = $"Created link to {target.Name}.";
    }

    private async Task Reveal(PaneState pane, IReadOnlyList<WorkspaceItem> items)
    {
        await ReloadAll(items.SelectMany(item => !item.IsLink && item.Path is { } path
            ? new[] { item.Key, path } : [item.Key]).ToHashSet(StringComparer.OrdinalIgnoreCase), pane);
        active.View.FocusList();
    }

    private void ApplyRelocation(WorkspaceItem previous, WorkspaceItem next)
    {
        if (previous.IsLink || previous.Path is not { } oldPath || next.Path is not { } newPath)
        {
            return;
        }

        left.History.Relocate(oldPath, newPath);
        right.History.Relocate(oldPath, newPath);
        var home = string.IsNullOrWhiteSpace(settings.Home) ? Location.Home : Location.Parse(settings.Home);
        if (home.Path is { } path)
        {
            settings.Home = NativePaths.Rebase(path, oldPath, newPath);
        }

        foreach (var (name, address) in settings.QuickAccess.ToArray())
        {
            if (Location.Parse(address).Path is { } savedPath)
            {
                settings.QuickAccess[name] = NativePaths.Rebase(savedPath, oldPath, newPath);
            }
        }

        BuildPlaces();

        SaveState();
    }

    private async Task WithBusy(string message, Func<Task> action)
    {
        busy = true;
        Status.Text = message;
        UpdateChrome();
        try
        {
            await action();
        }
        finally
        {
            busy = false;
            UpdateChrome();
        }
    }

    private async Task ShowSettings()
    {
        var previous = settings;
        var dialog = new SettingsWindow(this, settings, text =>
        {
            var location = ParseAddress(active, text);
            if (NativePaths.IsRoot(location.Path))
            {
                throw new ArgumentException("Choose a folder inside the disk or a category for Home.");
            }

            if (!workspace.Exists(location))
            {
                throw new IOException("Home must be an existing folder or category.");
            }

            return location;
        }, next =>
        {
            next.Save(SettingsFile);
            workspace.Settings = settings = next;
        });
        if (dialog.ShowDialog() == true)
        {
            Glyph.SetPalette(settings);
            if (previous.FrequentItemUsagePercent != settings.FrequentItemUsagePercent ||
                previous.FrequentItemsPerFolderLimit != settings.FrequentItemsPerFolderLimit ||
                (previous.OtherAutomaticLinkLimit == 0 && settings.OtherAutomaticLinkLimit > 0))
            {
                await Task.Run(workspace.RefreshPromotedLinks);
                await ReloadAll();
            }

            BuildPlaces();
            Render(left);
            Render(right);
            UpdateChrome();
            await CheckSyncAsync();
            Status.Text = "Preferences saved.";
        }
    }
}
