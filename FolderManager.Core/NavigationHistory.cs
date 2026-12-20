namespace FolderManager.Core;

/// <summary>
/// Tracks browser history separately from the origin used for Go Up.
/// </summary>
public sealed class NavigationHistory(Location initial)
{
    private readonly List<Visit> visits = [new(initial, null, false, [])];
    private int index;

    public Visit Current => visits[index];
    public bool CanBack => index > 0;
    public bool CanForward => index + 1 < visits.Count;

    /// <summary>
    /// Captures only the current route, in order from its first visit to the current destination.
    /// </summary>
    public RouteStep[] CaptureRoute()
    {
        var route = new Stack<RouteStep>();
        for (Visit? visit = Current; visit is not null; visit = visit.Origin)
        {
            route.Push(new(visit.Location, visit.Linked, visit.Skipped, visit.OpenedLabel));
        }

        return route.ToArray();
    }

    /// <summary>
    /// Restores a saved route as the first history entry if it ends at the selected startup location.
    /// </summary>
    /// <param name="route">Saved steps ordered from the route origin to its destination.</param>
    public void RestoreInitialRoute(IReadOnlyList<RouteStep>? route)
    {
        if (visits.Count != 1 || route is not { Count: > 0 })
        {
            return;
        }

        Visit? visit = null;
        foreach (var step in route)
        {
            if (step?.Location is null || step.Skipped is null || step.Skipped.Any(location => location is null))
            {
                return;
            }

            visit = new(step.Location, visit, step.Linked, step.Skipped, step.OpenedLabel);
        }

        if (visit is not null && visit.Location.SameAs(Current.Location))
        {
            visits[0] = visit with { Location = Current.Location };
        }
    }

    /// <summary>
    /// Records a location change together with its optional opening origin.
    /// </summary>
    public void Push(Location location, Visit? origin = null, bool linked = false,
        IReadOnlyList<Location>? skipped = null, string? openedLabel = null)
    {
        skipped ??= [];
        if (location.SameAs(Current.Location) && ReferenceEquals(origin, Current.Origin) &&
            linked == Current.Linked && openedLabel == Current.OpenedLabel &&
            skipped.SequenceEqual(Current.Skipped))
        {
            return;
        }

        visits.RemoveRange(index + 1, visits.Count - index - 1);
        visits.Add(new(location, origin, linked, skipped, openedLabel));
        index++;
    }

    /// <summary>
    /// Moves backward or forward in browser history when possible.
    /// </summary>
    public void Step(int direction) => index = Math.Clamp(index + direction, 0, visits.Count - 1);

    /// <summary>
    /// Records arrival at the previous opening origin, preserving that visit's own origin.
    /// </summary>
    public void UpToOrigin()
    {
        if (Current.Origin is { } origin)
        {
            Revisit(origin);
        }
    }

    /// <summary>
    /// Returns to a route step as a new history entry, preserving how it was reached.
    /// </summary>
    public void Revisit(Visit visit) => Push(visit.Location, visit.Origin, visit.Linked, visit.Skipped,
        visit.OpenedLabel);

    /// <summary>
    /// Updates saved filesystem visits after the app moves a path.
    /// </summary>
    public void Relocate(string oldPath, string newPath)
    {
        var rewritten = new Dictionary<Visit, Visit>(ReferenceEqualityComparer.Instance);
        for (int entry = 0; entry < visits.Count; entry++)
        {
            visits[entry] = Rewrite(visits[entry]);
        }

        Visit Rewrite(Visit visit)
        {
            if (rewritten.TryGetValue(visit, out var result))
            {
                return result;
            }

            var location = visit.Location.Path is { } path
                ? new Location(NativePaths.Rebase(path, oldPath, newPath)) : visit.Location;
            result = visit with { Location = location, Origin = visit.Origin is { } origin ? Rewrite(origin) : null };
            rewritten.Add(visit, result);
            return result;
        }
    }

    /// <summary>
    /// One saved route step without references to other visits or the pane's history.
    /// </summary>
    public sealed record RouteStep(Location Location, bool Linked, IReadOnlyList<Location> Skipped,
        string? OpenedLabel);

    /// <summary>
    /// A location, how it was reached, and any category levels bypassed on entry.
    /// </summary>
    public sealed record Visit(Location Location, Visit? Origin, bool Linked, IReadOnlyList<Location> Skipped,
        string? OpenedLabel = null)
    {
        /// <summary>
        /// Formats the route actually taken, including link labels and explicitly opened levels.
        /// </summary>
        /// <param name="name">Resolves a location's display name when no opening label was recorded.</param>
        public string NavigationPath(Func<Location, string> name) =>
            string.Join(" › ", GetRouteSteps(name).Select(step => step.Label));

        /// <summary>
        /// Gets the steps from the starting location to this visit, with their original display labels.
        /// </summary>
        /// <param name="name">Resolves a location's display name when no opening label was recorded.</param>
        public IReadOnlyList<(string Label, Visit Visit)> GetRouteSteps(Func<Location, string> name)
        {
            var steps = new Stack<(string, Visit)>();
            for (Visit? visit = this; visit is not null; visit = visit.Origin)
            {
                var requested = visit.Skipped.FirstOrDefault() ?? visit.Location;
                string? rootPath = visit.Origin is null ? requested.Path : null;
                steps.Push((visit.OpenedLabel ?? rootPath ?? name(requested), visit));
            }

            return steps.ToArray();
        }
    }
}
