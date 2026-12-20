using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private async Task GoToAddress(PaneState pane, string address, IReadOnlyList<AddressCrumb> trail,
        bool preserveRoute)
    {
        string text = address.Trim().Trim('"').Replace('/', '\\');
        var (crumb, remainder) = AddressCrumb.MatchTrail(text, trail);
        if (preserveRoute && (crumb is null || remainder.Length > 0))
        {
            var otherTrail = (pane == left ? right : left).RouteCrumbs;
            var (otherCrumb, otherRemainder) = AddressCrumb.MatchTrail(text, otherTrail);
            if (otherCrumb is not null && (crumb is null || otherRemainder.Length < remainder.Length))
            {
                (crumb, remainder) = (otherCrumb, otherRemainder);
            }
        }

        if (crumb is not null && remainder.Length == 0)
        {
            await GoToCrumb(pane, crumb);
            return;
        }

        if (crumb is null && text.Equals("Home", StringComparison.OrdinalIgnoreCase))
        {
            await GoTo(pane, Location.Home);
            return;
        }

        Location? start = crumb?.Location;
        if (start is null && text.StartsWith("Home\\", StringComparison.OrdinalIgnoreCase))
        {
            start = Location.Home;
            remainder = text["Home\\".Length..];
        }

        if (start is null && Path.IsPathFullyQualified(text) && Path.GetPathRoot(text) is { } root &&
            !text.StartsWith(@"\\?\", StringComparison.Ordinal) &&
            !text.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            start = Location.Parse(root);
            remainder = text[root.Length..];
        }

        var initial = pane.History.Current;
        var prefix = start is null ? null : crumb?.Visit ?? new NavigationHistory.Visit(start, null, false, []);
        var resolved = prefix is null ? null : await Task.Run(() => workspace.ResolveChildRoute(prefix, remainder));
        if (ReferenceEquals(initial, pane.History.Current))
        {
            await GoTo(pane, resolved?.Location ?? ParseAddress(pane, address),
                revisit: preserveRoute ? resolved : null);
        }
    }

    private async Task GoTo(PaneState pane, Location location, bool opening = false, bool linked = false,
        bool bypass = false, WorkspaceItem? interaction = null, NavigationHistory.Visit? revisit = null,
         bool useDestinationRoute = false, bool allowFile = true)
    {
        if (busy)
        {
            return;
        }

        var initial = pane.History.Current;
        var (exists, file, destination, skipped, destinationRoute) = await Task.Run(() =>
        {
            bool exists = workspace.Exists(location);
            var (destination, skipped) = exists && bypass ? workspace.PreferredBranch(location) : (location, []);
            var directRoute = exists && useDestinationRoute
                ? workspace.GetDestinationRoute(location) with { Location = destination, Skipped = skipped }
                : null;
             bool file = allowFile && !exists && location.Path is { } path && File.Exists(path);
            return (exists, file, destination, skipped, directRoute);
        });
        if (!ReferenceEquals(initial, pane.History.Current) || busy)
        {
            return;
        }

        if (!exists)
        {
            if (file && location.Path is { } path)
            {
                await OpenFile(new(null, NativePaths.Name(path), ItemKind.File, path));
                return;
            }

            throw new IOException($"Location not found: {location.Address}");
        }

        Activate(pane);
        if ((revisit ?? destinationRoute) is { } route)
        {
            pane.History.Revisit(route);
        }
        else
        {
            var origin = opening && !pane.Location.SameAs(destination) ? pane.History.Current : null;
            pane.History.Push(destination, origin, linked, skipped, opening ? interaction?.Name : null);
        }

        var visit = pane.History.Current;
        await Arrive(pane);
        if (!location.IsHome)
        {
            await Run(() => RecordUse(() => interaction ?? workspace.LocationItem(location)));
        }

        if (ReferenceEquals(visit, pane.History.Current))
        {
            await CheckSyncAsync();
        }
    }

    private async Task GoToCrumb(PaneState pane, AddressCrumb crumb)
    {
        bool current = crumb.Visit is { } visit ? visit.Equals(pane.History.Current) :
            crumb.Location.SameAs(pane.Location);
        if (current)
        {
            pane.View.FocusList();
            return;
        }

        await GoTo(pane, crumb.Location, revisit: crumb.Visit);
    }

    private async Task Arrive(PaneState pane)
    {
        var visit = pane.History.Current;
        pane.Expanded.Clear();
        pane.SelectionRelations = [];
        var cleared = settings.DualPane ? relations : null;
        relations = relations == pane || settings.DualPane ? null : relations;
        pane.Navigating = true;
        pane.Entries = [];
        pane.LocationRelations = [];
        pane.Categories = [];
        pane.Crumbs = GetLocationCrumbs(pane.Location);
        pane.RouteCrumbs = GetRouteCrumbs(visit);
        Render(pane, reset: true);
        pane.View.SetLoading(true);
        Activate(pane);
        UpdateChrome();
        var load = Reload(pane, reset: true);
        if (cleared is not null && cleared != pane)
        {
            Render(cleared);
        }

        await load;
        if (ReferenceEquals(visit, pane.History.Current) && active == pane)
        {
            pane.View.FocusList();
            Status.Text = pane.Location.Address;
        }

    }

    private async Task StepHistory(PaneState pane, int delta)
    {
        if (CanStepHistory(pane, delta))
        {
            pane.History.Step(delta);
            await Arrive(pane);
        }
    }

    private bool CanStepHistory(PaneState pane, int delta) => ready && !busy && !pane.Navigating &&
        pane != relations && (delta < 0 ? pane.History.CanBack : pane.History.CanForward);

    private async Task GoUp(PaneState pane, bool containing)
    {
        if (CanGoUp(pane, containing))
        {
            var trail = containing ? pane.Crumbs : pane.RouteCrumbs;
            await GoToCrumb(pane, trail[^2]);
        }
    }

    private bool CanGoUp(PaneState pane, bool containing) => ready && !busy && !pane.Navigating &&
        pane != relations && (containing ? pane.Crumbs : pane.RouteCrumbs).Count > 1;

    private async Task ReloadAll(IReadOnlySet<string>? selection = null, PaneState? selectedPane = null)
    {
        await Task.WhenAll(Reload(left, select: selectedPane == left ? selection : null),
            Reload(right, select: selectedPane == right ? selection : null));
        if (relations is not null)
        {
            Render(relations);
        }

        UpdateChrome();
    }

    private async Task Reload(PaneState pane, bool reset = false, IReadOnlySet<string>? select = null)
    {
        var token = pane.StartLoading();
        var visit = pane.History.Current;
        var location = visit.Location;
        var selection = reset ? null : pane.View.Selection.FirstOrDefault();
        try
        {
            var result = await Task.Run(() =>
            {
                var parent = workspace.Parent(location);
                while (!workspace.Exists(location) && parent is not null)
                {
                    location = parent;
                    parent = workspace.Parent(location);
                }

                if (!workspace.Exists(location))
                {
                    location = HomeDestination;
                }

                NavigationHistory.Visit route = visit.Location.SameAs(location)
                    ? visit : new(location, null, false, []);
                return (Crumbs: GetLocationCrumbs(location), RouteCrumbs: GetRouteCrumbs(route),
                    Entries: workspace.GetItems(location, token),
                    Related: workspace.Related(workspace.LocationItem(location)),
                    Categories: workspace.ContainingCategories(location), Selected: workspace.Related(selection));
            }, token);
            token.ThrowIfCancellationRequested();
            if (!pane.Location.SameAs(location))
            {
                pane.History.Push(location);
            }

            pane.Crumbs = result.Crumbs;
            pane.RouteCrumbs = result.RouteCrumbs;
            pane.Entries = result.Entries;
            pane.LocationRelations = result.Related;
            pane.SelectionRelations = result.Selected;
            pane.Categories = result.Categories;
            Render(pane, reset, select);
            if (select is not null)
            {
                pane.ScheduleRelations(() => RefreshRelations(pane));
            }

            UpdateChrome();
            pane.WatchFolder(async () =>
            {
                if (!busy)
                {
                    bool hadFocus = pane.View.IsKeyboardFocusWithin;
                    await Run(() => Reload(pane));
                    if (hadFocus && pane == active && Keyboard.FocusedElement is null)
                    {
                        pane.View.FocusList();
                    }

                    await CheckSyncAsync();
                }
            });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (!token.IsCancellationRequested && pane.Navigating)
            {
                pane.Navigating = false;
                pane.View.SetLoading(false);
                UpdateChrome();
            }
        }
    }

    private IReadOnlyList<AddressCrumb> GetLocationCrumbs(Location location)
    {
        if (location.Path is null)
        {
            return [];
        }

        var crumbs = new Stack<AddressCrumb>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (Location? step = location; step is not null && seen.Add(step.Address); step = workspace.Parent(step))
        {
            crumbs.Push(new(workspace.Name(step), step));
        }

        return crumbs.ToArray();
    }

    private IReadOnlyList<AddressCrumb> GetRouteCrumbs(NavigationHistory.Visit visit)
    {
        var steps = visit.GetRouteSteps(workspace.Name);
        var root = steps[0].Visit;
        var crumbs = new List<AddressCrumb>();
        if (root.Location.Path is not null && root.OpenedLabel is null)
        {
            var physical = GetLocationCrumbs(root.Location);
            crumbs.AddRange(physical.Take(physical.Count - 1));
            crumbs.Add(physical[^1] with { Visit = root });
        }
        else
        {
            crumbs.Add(new(steps[0].Label, root.Location, root));
        }

        crumbs.AddRange(steps.Skip(1)
            .Select(step => new AddressCrumb(step.Label, step.Visit.Location, step.Visit)));
        return crumbs;
    }

    private void Render(PaneState pane, bool reset = false, IReadOnlySet<string>? select = null)
    {
        bool dedicated = pane == relations;
        var source = dedicated && settings.DualPane ? active : pane;
        var rows = new List<PaneRow>();
        string count;
        if (dedicated)
        {
            string name = source.Crumbs.LastOrDefault()?.Label ?? workspace.Name(source.Location);
            rows.Add(new(name, "Relations", IsHint: true));
            count = settings.DualPane ? $"Follows the {source.Side.ToLowerInvariant()} pane" : "Relationships";
        }
        else
        {
            bool home = pane.Location.IsHome;
            var list = ItemList.Build(pane.Entries, pane.Sort, "", settings, home);
            if (pane.History.Current.Skipped.Count > 0)
            {
                rows.Add(new("Show skipped levels", "Chevron", Action: "Skipped", IsSection: true));
            }

            double peakUsage = pane.Entries.Where(item => !item.Missing && settings.CanShowItem(item, home))
                .Select(item => item.Usage).DefaultIfEmpty().Max();
            rows.AddRange(PaneRow.CreateItemRows(list.Items, peakUsage, pane.Location,
                settings.ShowRelativeLinkPaths));

            if (list.Items.Count == 0)
            {
                string hint = "This location is empty.";
                if (home)
                {
                    hint = settings.HideHomeAutomaticLinks || settings.HomeAutomaticLinkLimit == 0
                        ? "Create a category from New." :
                        "Create a category from New, or visit places to add shortcuts here.";
                }

                rows.Add(new(hint, "", IsHint: true));
            }

            count = $"{list.Total} {(list.Total == 1 ? "item" : "items")}";
        }

        if (dedicated)
        {
            rows.AddRange(GetRelatedRows(pane, source, dedicated: true));
        }

        pane.View.Render(pane.Side, pane.Location.Address, pane.RouteCrumbs, pane.Crumbs, pane.Sort,
            rows, count, dedicated, settings.ShowNavigationRouteBar, settings.ShowLocationAddressBar,
            reset, select);
        pane.View.RenderRelatedRows(dedicated ? [] : GetRelatedRows(pane, source, dedicated: false), reset);
    }

    private IReadOnlyList<PaneRow> GetRelatedRows(PaneState pane, PaneState source, bool dedicated)
    {
        var rows = new List<PaneRow>();
        if (!source.Location.IsHome)
        {
            Group("location", "Related to this location", source.LocationRelations,
                source.Location.CategoryId is { } id
                    ? new WorkspaceItem(id, "", ItemKind.Category, null)
                    : new WorkspaceItem(null, source.Crumbs.LastOrDefault()?.Label ?? "", ItemKind.Folder,
                        source.Location.Path));
        }

        Group("selection", "Related to selection", source.SelectionRelations, source.View.Selection.FirstOrDefault());
        if (!source.Location.IsHome)
        {
            Group("categories", "Containing categories", source.Categories);
        }

        return rows;

        void Group(string key, string title, IReadOnlyList<WorkspaceItem> items, WorkspaceItem? subject = null)
        {
            var visible = items.Where(item => settings.CanShowItem(item, source.Location.IsHome)).ToArray();
            if (visible.Length == 0)
            {
                return;
            }

            bool expanded = pane.Expanded.Contains((dedicated ? "relations:" : "") + key) != dedicated;
            rows.Add(new($"{title}  ·  {visible.Length}", expanded ? "Down" : "Chevron",
                Action: key, IsSection: true));
            if (expanded)
            {
                rows.AddRange(ItemList.OrderItems(visible, pane.Sort)
                    .Select(item => PaneRow.For(item, related: true) with { RelationSubject = subject }));
            }
        }
    }

    private async Task RefreshRelations(PaneState pane) => await Run(async () =>
    {
        var selected = pane.View.Selection.FirstOrDefault();
        var related = await Task.Run(() => workspace.Related(selected));
        if (selected?.Key != pane.View.Selection.FirstOrDefault()?.Key)
        {
            return;
        }

        pane.SelectionRelations = related;
        if (pane == relations)
        {
            Render(pane);
        }
        else
        {
            pane.View.RenderRelatedRows(GetRelatedRows(pane, pane, dedicated: false));
        }

        if (relations is not null && relations != pane && pane == active)
        {
            Render(relations);
        }
    });

    private async Task OpenRow(PaneState pane, PaneRow row)
    {
        if (busy)
        {
            return;
        }

        switch (row.Action)
        {
            case "Files": relations = null; Render(pane); UpdateChrome(); return;
            case "Skipped":
                ShowSkipped(pane, pane.View);
                return;
            case { } section:
                string key = (pane == relations ? "relations:" : "") + section;
                if (!pane.Expanded.Add(key)) pane.Expanded.Remove(key);
                if (pane == relations)
                {
                    Render(pane);
                }
                else
                {
                    pane.View.RenderRelatedRows(GetRelatedRows(pane, pane, dedicated: false), focusSection: section);
                }

                return;
        }

        if (row.Item is not { } item)
        {
            return;
        }

        if (item.Missing)
        {
            await ShowRecovery();
        }
        else if (item.IsFile)
        {
            await OpenFile(item);
        }
        else
        {
            await GoTo(pane, item.Destination(), opening: true, linked: item.IsLink || row.Related, bypass: !row.Related,
                interaction: item);
        }
    }

    private async Task OpenFile(WorkspaceItem item)
    {
        Process.Start(new ProcessStartInfo(item.Path!) { UseShellExecute = true })?.Dispose();
        if (settings.DualPane && relations is { } pane)
        {
            relations = null;
            Render(pane);
            UpdateChrome();
        }

        await RecordUse(() => item);
    }

    private async Task RecordUse(Func<WorkspaceItem?> item)
    {
        await Task.Run(() => workspace.RecordUse(item()));
        await ReloadAll();
    }
}
