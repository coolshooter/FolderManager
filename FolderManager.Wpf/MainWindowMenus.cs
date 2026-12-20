using System.IO;
using System.Windows;
using System.Windows.Controls;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private void PaneMenu(PaneState pane, FrameworkElement anchor)
    {
        Ui.Menu(anchor, BuildPaneMenuEntries(pane, anchor, includeCreateCommands: false));
    }

    private void BackgroundMenu(PaneState pane)
    {
        if (busy || pane.Navigating || pane == relations)
        {
            return;
        }

        Activate(pane);
        var entries = BuildPaneMenuEntries(pane, pane.View, includeCreateCommands: true);
        if (pane.Location.Path is { } path &&
            ShellMenu.ShowFolderBackground(this, path,
                () => Ui.Menu(pane.View, entries, atPointer: true), () => Invoke("Refresh")))
        {
            return;
        }

        Ui.Menu(pane.View, entries, atPointer: true);
    }

    private MenuItem[] BuildPaneMenuEntries(PaneState pane, FrameworkElement anchor,
        bool includeCreateCommands)
    {
        var entries = new List<MenuItem>();
        if (includeCreateCommands)
        {
            entries.Add(Ui.Entry("New Folder", () => Invoke("NewFolder"), "F7", !pane.Location.IsHome));
            entries.Add(Ui.Entry("New Category", () => Invoke("NewCategory")));
            entries.Add(Ui.Entry("New File", () => Invoke("NewFile"), "Shift+F4", !pane.Location.IsHome));
            entries.Add(Ui.Entry("New Link from path…", async () => await Run(CreateLinkFromPath)));
        }

        entries.Add(Ui.Entry("Edit address", pane.View.BeginAddress, "Ctrl+L",
            pane != relations && pane.View.HasExpandedAddressBar));
        entries.Add(Ui.Entry("Paste", async () =>
        {
            Activate(pane);
            await Run(() => ExecuteCommand("ClipboardPaste", anchor));
        }, "Ctrl+V / Shift+Insert", pane != relations && !pane.Navigating && !busy));
        entries.Add(Ui.Entry("Refresh", () => Invoke("Refresh"), "Ctrl+R"));
        entries.Add(Ui.Entry(pane == relations ? "Back to files" : "Show relationships here",
            () => ToggleRelations(pane)));
        entries.Add(Ui.Entry("Show skipped levels", () => ShowSkipped(pane, anchor),
            enabled: pane.History.Current.Skipped.Count > 0));
        entries.Add(Ui.Entry("Add to Quick access…", () => AddQuickAccess(pane),
            enabled: !NativePaths.IsRoot(pane.Location.Path)));
        entries.Add(Ui.Entry("Use this location as Home", () =>
        {
            settings.Home = pane.Location.IsHome ? "" : pane.Location.Address;
            SaveState();
            BuildPlaces();
            UpdateChrome();
        }, enabled: !NativePaths.IsRoot(pane.Location.Path)));
        return entries.ToArray();
    }

    private void ShowSkipped(PaneState pane, FrameworkElement anchor) => Ui.Menu(anchor,
        pane.History.Current.Skipped.Select(location => Ui.Entry(workspace.Name(location),
            async () => await Run(() => GoTo(pane, location, opening: true)))).ToArray(), atPointer: true);

    private void ItemMenu(PaneState pane, PaneRow row)
    {
        if (busy || pane.Navigating || row.Item is not { } item)
        {
            return;
        }

        Activate(pane);
        var other = Other;
        var otherLocation = other.Location;
        var otherItem = settings.DualPane && other != relations && !other.Navigating
            ? other.View.Selection.FirstOrDefault() ?? (otherLocation.CategoryId is { } categoryId
                ? workspace.Find(categoryId) : workspace.LocationItem(otherLocation))
            : null;
        var management = new List<MenuItem>
        {
            Ui.Entry("Open", async () => await Run(() => OpenRow(pane, row))),
            Ui.Entry("Edit text", async () => await Run(() => StartEditor(item)), "F4", item.IsFile && !item.Missing),
            Ui.Entry(item.IsLink ? "Rename link" : "Rename", async () => await Run(() => Rename(item)), "F2"),
            Ui.Entry(item.Pin == 1 ? "Unpin" : "Pin", async () => await Run(() => Pin(1))),
            Ui.Entry(item.Pin == 2 ? "Remove double pin" : "Double pin", async () => await Run(() => Pin(2))),
            Ui.Entry("Reset usage", async () => await Run(() => ResetUsage(item)),
                enabled: !item.Missing && !NativePaths.IsRoot(item.Path)),
            Ui.Entry("Copy", () => Invoke("ClipboardCopy"), "Ctrl+C / Ctrl+Insert",
                !row.Related && CanRun("ClipboardCopy")),
            Ui.Entry("Cut", () => Invoke("ClipboardCut"), "Ctrl+X", !row.Related && CanRun("ClipboardCut")),
            Ui.Entry("Copy to other pane", () => Invoke("Copy"), "F5", CanRun("Copy")),
            Ui.Entry("Move to other pane", () => Invoke("Move"), "F6", CanRun("Move")),
            Ui.Entry("Link in other pane…", async () => await Run(() => CreateLink(other, item)),
                enabled: settings.DualPane && relations is null),
            BuildPopularCategoryMenu(item),
            Ui.Entry("Relate by address…", async () => await Run(() => RelateByAddress(item))),
            Ui.Entry($"Relate to {otherItem?.Name ?? "other pane"}", async () => await Run(() => Relate(true)),
                enabled: otherItem is not null),
            Ui.Entry($"Remove relation to {otherItem?.Name ?? "other pane"}", async () => await Run(() => Relate(false)),
                enabled: otherItem is not null),
            Ui.Entry(item.IsLink ? "Remove link…" : "Delete…", () => Invoke("Delete"), "Del",
                !row.Related && CanRun("Delete"))
        };
        if (item.IsLink)
        {
            management.Insert(3, Ui.Entry("Rename target…", async () => await Run(async () =>
            {
                if (workspace.Find(item.TargetId) is { } target) await Rename(target);
            }), enabled: !item.Missing));
            management.Insert(4, Ui.Entry("Go to target location", async () => await Run(async () =>
            {
                if (workspace.Find(item.TargetId) is not { } target) return;
                var destination = target.IsFile ? new Location(Path.GetDirectoryName(target.Path!)) :
                    workspace.Parent(target.Destination());
                if (destination is not null)
                {
                    await GoTo(pane, destination);
                    await Reveal(pane, [target]);
                }
            }), enabled: !item.Missing));
        }

        if (row.RelationSubject is { } subject)
        {
            management.Add(Ui.Entry("Remove this relationship", async () => await Run(async () =>
            {
                await Task.Run(() => workspace.SetRelation(subject, item, related: false));
                await ReloadAll();
            })));
        }

        if (item.Path is { } path && !item.Missing && !item.IsLink)
        {
            var nativeSelection = pane.View.Selection.Where(entry => !row.Related && !entry.IsLink && entry.Path is not null)
                .Where(entry => string.Equals(Path.GetDirectoryName(entry.Path), Path.GetDirectoryName(path),
                    StringComparison.OrdinalIgnoreCase))
                .Select(entry => entry.Path!).ToArray();
            if (ShellMenu.Show(this, nativeSelection.Length == 0 ? [path] : nativeSelection,
                () => Ui.Menu(pane.View, management, atPointer: true), () => Invoke("Refresh")))
            {
                return;
            }
        }

        if (item.Path is { } targetPath && !item.Missing)
        {
            management.Add(Ui.Entry("Windows context menu for target…", () =>
                ShellMenu.Show(this, [targetPath], () => Ui.Menu(pane.View, management, true), () => Invoke("Refresh"))));
        }

        Ui.Menu(pane.View, management, atPointer: true);

        async Task Pin(int level)
        {
            await Task.Run(() => workspace.SetPin(item, item.Pin == level ? 0 : level));
            await Reload(pane);
        }

        async Task Relate(bool add)
        {
            if (otherItem is null) return;
            await Task.Run(() => workspace.SetRelation(item, otherItem, add));
            await ReloadAll();
            Status.Text = add ? $"Related {item.Name} to {otherItem.Name}." : "Relationship removed.";
        }
    }

    private MenuItem BuildPopularCategoryMenu(WorkspaceItem item)
    {
        var menu = new MenuItem { Header = "Add to popular category", IsEnabled = !item.Missing };
        if (item.Missing)
        {
            return menu;
        }

        var categories = favorites.Where(entry => entry.Kind is ItemKind.Category or ItemKind.CategoryLink &&
            settings.CanShowItem(entry, entry.IsStoredOnHome)).Take(settings.QuickAccessCategoryLimit);
        foreach (var category in categories)
        {
            var destination = category.Destination();
            if (destination.CategoryId != (item.TargetId ?? item.Id))
            {
                menu.Items.Add(Ui.Entry(category.Name + "…", async () =>
                    await Run(() => CreateLink(destination, item))));
            }
        }

        if (!menu.HasItems)
        {
            menu.Items.Add(new MenuItem { Header = "No popular categories available", IsEnabled = false });
        }

        return menu;
    }

    private async Task ResetUsage(WorkspaceItem item)
    {
        if (busy)
        {
            return;
        }

        string scope = item.IsLink ? "This also clears usage for the link’s target." : "";
        if (!item.IsFile)
        {
            scope += "\nActivity from items inside the folder or category is cleared too.";
        }

        if (MessageBox.Show(this, $"Reset usage for {item.Name}?\n{scope}".TrimEnd(), "Reset usage",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }

        await WithBusy("Resetting usage…", async () =>
        {
            await Task.Run(() => workspace.ResetUsage(item));
            await ReloadAll();
        });
        await CheckSyncAsync();
        Status.Text = $"Reset usage for {item.Name}.";
    }

    private async Task RelateByAddress(WorkspaceItem item)
    {
        WorkspaceItem? target = null;
        var address = PromptWindow.Ask(this, "Add relationship", "File, folder, or category address", "",
            $"Create a two-way relationship with {item.Name}.", "Relate", text =>
            {
                var location = ParseAddress(active, text);
                target = location.Path is { } path && File.Exists(path)
                    ? new WorkspaceItem(null, NativePaths.Name(path), ItemKind.File, path)
                    : workspace.Exists(location) ? workspace.LocationItem(location) : null;
                return target is null ? throw new IOException("That item could not be found.") : location.Address;
            });
        if (address is not null && target is not null)
        {
            var related = target;
            await Task.Run(() => workspace.SetRelation(item, related, related: true));
            await ReloadAll();
            Status.Text = $"Related {item.Name} to {related.Name}.";
        }
    }
}
