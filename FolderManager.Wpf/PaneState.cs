using System.IO;
using System.Windows.Threading;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Stores navigation and presentation state for one pane.
/// </summary>
internal sealed class PaneState(PaneView view, string side, Location initial)
{
    private readonly DispatcherTimer relationsTimer = new() { Interval = TimeSpan.FromMilliseconds(85) };
    private EventHandler? tick;
    private CancellationTokenSource? loading;
    private FileSystemWatcher? watcher;
    private readonly DispatcherTimer changes = new() { Interval = TimeSpan.FromMilliseconds(270) };

    public PaneView View { get; } = view;
    public string Side { get; } = side;
    public NavigationHistory History { get; } = new(initial);
    public Location Location => History.Current.Location;
    public ItemSort Sort { get; set; }
    public bool Navigating { get; set; }
    public HashSet<string> Expanded { get; } = [];
    public IReadOnlyList<WorkspaceItem> Entries { get; set; } = [];
    public IReadOnlyList<WorkspaceItem> LocationRelations { get; set; } = [];
    public IReadOnlyList<WorkspaceItem> SelectionRelations { get; set; } = [];
    public IReadOnlyList<WorkspaceItem> Categories { get; set; } = [];
    public IReadOnlyList<AddressCrumb> Crumbs { get; set; } = [];
    public IReadOnlyList<AddressCrumb> RouteCrumbs { get; set; } = [];

    /// <summary>
    /// Cancels the last load and returns a token for its replacement.
    /// </summary>
    internal CancellationToken StartLoading()
    {
        StopLoading();
        loading = new();
        return loading.Token;
    }

    /// <summary>
    /// Cancels in-flight browsing and selection jobs.
    /// </summary>
    internal void StopLoading()
    {
        loading?.Cancel();
        loading?.Dispose();
        loading = null;
        relationsTimer.Stop();
    }

    /// <summary>
    /// Coalesces rapid selection changes before querying related items.
    /// </summary>
    internal void ScheduleRelations(Func<Task> action)
    {
        relationsTimer.Stop();
        relationsTimer.Tick -= tick;
        tick = async (_, _) =>
        {
            relationsTimer.Stop();
            await action();
        };
        relationsTimer.Tick += tick;
        relationsTimer.Start();
    }

    /// <summary>
    /// Refreshes the pane when the filesystem changes in its currently displayed folder.
    /// </summary>
    internal void WatchFolder(Func<Task> refresh)
    {
        if (Location.Path is { } current && watcher?.Path == current)
        {
            return;
        }

        StopWatching();
        if (Location.Path is not { } path)
        {
            return;
        }

        try
        {
            watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                    NotifyFilters.LastWrite | NotifyFilters.Attributes
            };
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Changed += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, _) => QueueRefresh();
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            StopWatching();
        }

        void Changed(object sender, FileSystemEventArgs args)
        {
            if (!string.Equals(args.Name, NativePaths.SidecarDirectory, StringComparison.OrdinalIgnoreCase))
            {
                QueueRefresh();
            }
        }

        void QueueRefresh() => View.Dispatcher.InvokeAsync(() =>
        {
            if (watcher?.Path == path)
            {
                changes.Stop();
                changes.Tick -= Refresh;
                changes.Tick += Refresh;
                changes.Start();
            }
        });

        async void Refresh(object? sender, EventArgs args)
        {
            changes.Stop();
            changes.Tick -= Refresh;
            await refresh();
        }
    }

    /// <summary>
    /// Releases the filesystem watcher and any queued refresh.
    /// </summary>
    internal void StopWatching()
    {
        watcher?.Dispose();
        watcher = null;
        changes.Stop();
    }
}
