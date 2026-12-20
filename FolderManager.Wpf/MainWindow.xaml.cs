using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FolderManager.Core;
using FolderManager.Data;
using FolderManager.Domain;

namespace FolderManager.Wpf;

/// <summary>
/// Coordinates the two panes and routes workspace commands.
/// </summary>
public partial class MainWindow : Window
{
    private readonly Dictionary<string, List<Button>> buttons = [];
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly string dataDirectory = Environment.GetEnvironmentVariable("FOLDERMANAGER_DATA_DIRECTORY") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FolderManager");
    private string SettingsFile => Path.Combine(dataDirectory, "settings.json");
    private AppSettings settings = new();
    private Workspace workspace = null!;
    private PaneState left = null!;
    private PaneState right = null!;
    private PaneState active = null!;
    private PaneState? relations;
    private PaneState Other => active == left ? right : left;
    private bool ready;
    private bool busy;
    private bool checking;
    private readonly bool persistStateOnClose;
    private readonly List<(Button Button, string Address)> placeButtons = [];
    private readonly HashSet<EditorWindow> editors = [];

    /// <summary>
    /// Creates the workspace window and initializes storage after the first paint.
    /// </summary>
    public MainWindow()
        : this(null)
    {
    }

    /// <summary>
    /// Creates the workspace with an optional absolute file or folder path and optional pane mode override.
    /// </summary>
    /// <param name="startupPath">An absolute file or folder path, or null to resume the saved session.</param>
    /// <param name="dualPaneOverride">
    /// Optional pane layout override for this window (<c>false</c> for single-pane mode, <c>true</c> for dual-pane mode),
    /// or <c>null</c> to use the saved preference. When set, closing the window does not overwrite saved session state.
    /// </param>
    internal MainWindow(string? startupPath, bool? dualPaneOverride = null)
    {
        persistStateOnClose = dualPaneOverride is null;
        InitializeComponent();
        BuildCommands();
        SizeChanged += (_, _) => SidebarColumn.Width = new(ActualWidth <= 900 ? 139 : ActualWidth <= 1050 ? 155 : 201);
        Loaded += async (_, _) => await InitializeAsync(startupPath, dualPaneOverride);
        refreshTimer.Tick += async (_, _) => await CheckSyncAsync();
    }

    /// <summary>
    /// Persists navigation state when closing the workspace.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (busy)
        {
            e.Cancel = true;
            return;
        }

        foreach (var editor in editors.ToArray())
        {
            editor.Close();
            if (editors.Contains(editor))
            {
                e.Cancel = true;
                return;
            }
        }

        refreshTimer.Stop();
        if (ready)
        {
            left.StopLoading();
            right.StopLoading();
            left.StopWatching();
            right.StopWatching();
            if (persistStateOnClose)
            {
                SaveState();
            }
        }

        base.OnClosing(e);
    }

    private async Task InitializeAsync(string? startupPath, bool? dualPaneOverride) => await Run(async () =>
    {
        (settings, workspace) = await Task.Run(() =>
        {
            Directory.CreateDirectory(dataDirectory);
            var loaded = AppSettings.Load(SettingsFile);
            if (dualPaneOverride is { } dualPane)
            {
                loaded.DualPane = dualPane;
            }

            string databasePath = Path.Combine(dataDirectory, MetadataStore.DefaultDatabaseFileName);
            var workspace = new Workspace(new MetadataStore(databasePath), loaded);
            workspace.UpgradePromotedLinks();
            return (loaded, workspace);
        });
        var home = HomeDestination;
        var (startupLocation, selectedPath) = GetStartupLocation(startupPath);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var savedLeft = ValidLocation(settings.LeftAddress);
        var savedRight = ValidLocation(settings.RightAddress);
        var leftOverride = settings.RightActive ? null : startupLocation;
        var rightOverride = settings.RightActive ? startupLocation : null;
        var rightFallback = settings.RightActive ? home : ValidLocation(documents) ?? home;
        left = new(LeftPane, "Left", leftOverride ?? savedLeft ?? home);
        right = new(RightPane, "Right", rightOverride ?? savedRight ?? rightFallback);
        if (leftOverride is null && savedLeft is not null)
        {
            left.History.RestoreInitialRoute(settings.LeftRoute);
        }

        if (rightOverride is null && savedRight is not null)
        {
            right.History.RestoreInitialRoute(settings.RightRoute);
        }

        active = settings.RightActive ? right : left;
        LeftColumn.Width = new(settings.LeftShare, GridUnitType.Star);
        RightColumn.Width = new(1 - settings.LeftShare, GridUnitType.Star);
        Glyph.SetPalette(settings);
        HookPane(left);
        HookPane(right);
        ready = true;
        BuildPlaces();
        ApplyLayout();
        await ReloadAll(selectedPath is null ? null : new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { selectedPath }, active);
        active.View.FocusList();
        const string shortcuts = "Pane header  Toggle address bars   ·   F9  Switch panes";
        Status.Text = startupPath is not null && startupLocation is null ? "The requested item could not be found." :
            shortcuts;
        refreshTimer.Start();
        await CheckSyncAsync();
    });

    private static (Location? Folder, string? SelectedPath) GetStartupLocation(string? path)
    {
        if (path is null || !Path.IsPathFullyQualified(path))
        {
            return (null, null);
        }

        if (Directory.Exists(path))
        {
            return (new Location(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))), null);
        }

        if (File.Exists(path))
        {
            string fullPath = Path.GetFullPath(path);
            return (new Location(Path.GetDirectoryName(fullPath)), fullPath);
        }

        return (null, null);
    }

    private Location HomeDestination => ValidLocation(settings.Home) is { } home && !NativePaths.IsRoot(home.Path)
        ? home : Location.Home;

    private Location? ValidLocation(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        try
        {
            var location = Location.Parse(address);
            return workspace.Exists(location) ? location : null;
        }
        catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private void HookPane(PaneState pane)
    {
        pane.View.PreviewGotKeyboardFocus += (_, _) => Activate(pane);
        pane.View.PreviewMouseDown += (_, _) => Activate(pane);
        pane.View.SelectionUpdated += _ =>
        {
            UpdateChrome();
            pane.ScheduleRelations(() => RefreshRelations(pane));
        };
        pane.View.RowOpened += async (_, row) => await Run(() => OpenRow(pane, row));
        pane.View.CanRenameSelection = () => pane == active && CanRun("Rename");
        pane.View.InlineRenameRequested += async (_, item, name) =>
            await Run(() => ApplyRename(pane, item, name));
        var opposite = pane == left ? right : left;
        pane.View.BackRequested += async () => await Run(() => StepHistory(pane, -1));
        pane.View.ForwardRequested += async () => await Run(() => StepHistory(pane, 1));
        pane.View.MatchLocationRequested += async () =>
        {
            if (CanMatchLocation(pane, opposite))
            {
                await Run(() => GoTo(pane, opposite.Location, useDestinationRoute: true, allowFile: false));
            }
        };
        pane.View.CanStartCopyDrag = () => ready && !busy && pane != relations && !pane.Navigating;
        pane.View.CanAcceptCopyDrag = source => source == opposite.View && CanTransferBetween(opposite, pane);
        pane.View.GetFileDropLocation = () => ready && !busy && pane != relations && !pane.Navigating
            ? pane.Location : null;
        pane.View.FilesDropped += async (target, paths) => await Run(async () =>
        {
            Activate(pane);
            var items = await ReadExternalItems(paths);
            await Transfer(pane, target, items, move: false, confirm: false);
        });
        pane.View.CopyDropped += async (destination, items, category) =>
        {
            if (destination == opposite.View && CanTransferBetween(pane, opposite))
            {
                await Run(() => Transfer(opposite, category?.Destination() ?? opposite.Location, items, move: false));
            }
        };
         pane.View.AddressEntered += async (address, trail, preserveRoute) =>
             await Run(() => GoToAddress(pane, address, trail, preserveRoute));
        pane.View.CrumbSelected += async (_, crumb) => await Run(() => GoToCrumb(pane, crumb));
        pane.View.UpRequested += async containing => await Run(() => GoUp(pane, containing));
        pane.View.MenuRequested += (_, anchor) => PaneMenu(pane, anchor);
        pane.View.SortRequested += (_, column) =>
        {
            string? selectedKey = pane.View.Selection.FirstOrDefault()?.Key;
            pane.Sort = pane.Sort.Select(column);
            Render(pane);
            UpdateChrome();

            if (selectedKey != pane.View.Selection.FirstOrDefault()?.Key)
            {
                pane.ScheduleRelations(() => RefreshRelations(pane));
            }
        };
        pane.View.ItemMenuRequested += async (_, row) => await Run(() =>
        {
            ItemMenu(pane, row);
            return Task.CompletedTask;
        });
        pane.View.BackgroundMenuRequested += async _ => await Run(() =>
        {
            BackgroundMenu(pane);
            return Task.CompletedTask;
        });
    }

    private Location ParseAddress(PaneState pane, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException(
                $"Enter a folder path, category address, or {WorkspaceAddress.Home}.");
        }

        var expanded = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
        bool virtualAddress =
            expanded.StartsWith(WorkspaceAddress.CategoryPrefix, StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals(Location.Home.Address, StringComparison.OrdinalIgnoreCase);
        return Location.Parse(pane.Location.Path is { } path && !Path.IsPathRooted(expanded) &&
            !virtualAddress ? Path.Combine(path, expanded) : expanded);
    }

    private void Activate(PaneState pane)
    {
        if (!ready || pane == active || pane == relations)
        {
            return;
        }

        active = pane;
        UpdateChrome();
    }

    private void ApplyLayout()
    {
        if (settings.DualPane)
        {
            LeftColumn.MinWidth = RightColumn.MinWidth = 172;
            LeftColumn.Width = new(settings.LeftShare, GridUnitType.Star);
            RightColumn.Width = new(1 - settings.LeftShare, GridUnitType.Star);
        }
        else
        {
            LeftColumn.MinWidth = RightColumn.MinWidth = 0;
            LeftColumn.Width = active == left ? new(1, GridUnitType.Star) : new(0);
            RightColumn.Width = active == right ? new(1, GridUnitType.Star) : new(0);
        }

        LeftPane.Visibility = settings.DualPane || active == left ? Visibility.Visible : Visibility.Collapsed;
        RightPane.Visibility = settings.DualPane || active == right ? Visibility.Visible : Visibility.Collapsed;
        Splitter.Visibility = settings.DualPane ? Visibility.Visible : Visibility.Collapsed;
        SplitterColumn.Width = new(settings.DualPane ? 14 : 0);
        UpdateChrome();
    }

    private void SplitterChanged(object sender, RoutedEventArgs args)
    {
        settings.LeftShare = LeftColumn.ActualWidth / (LeftColumn.ActualWidth + RightColumn.ActualWidth);
        SaveState();
    }

    private void SaveState()
    {
        settings.LeftAddress = left.Location.Address;
        settings.RightAddress = right.Location.Address;
        settings.LeftRoute = left.History.CaptureRoute();
        settings.RightRoute = right.History.CaptureRoute();
        settings.RightActive = active == right;
        try
        {
            settings.Save(SettingsFile);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"Could not save preferences: {error.Message}";
        }
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or System.Data.Common.DbException or Win32Exception or NotSupportedException or
            System.Runtime.InteropServices.ExternalException)
        {
            Status.Text = error.Message.ReplaceLineEndings(" ");
            Status.ToolTip = error.Message;
        }
    }

    private async Task CheckSyncAsync()
    {
        if (checking || busy)
        {
            return;
        }

        checking = true;
        try
        {
            await Run(async () =>
            {
                var (count, ranked) = await Task.Run(() =>
                {
                    workspace.Maintain();
                    return (workspace.TopLevelMissingCount(), workspace.QuickAccessFavorites());
                });
                if (!favorites.Select(FavoriteDisplay).SequenceEqual(ranked.Select(FavoriteDisplay)))
                {
                    favorites = ranked;
                    RenderFavorites();
                    UpdateChrome();
                }

                Sync.Content = Ui.Label(count == 0 ? "Check" : "Info",
                    count == 0 ? "In sync" : $"{count} missing · Out of sync", 15);
                Sync.FontSize = 11;
                Sync.Foreground = new System.Windows.Media.SolidColorBrush(count == 0
                    ? System.Windows.Media.Color.FromRgb(40, 121, 87) : System.Windows.Media.Color.FromRgb(148, 96, 22));
            });
        }
        finally
        {
            checking = false;
        }

        static (string Key, string Name, string? Address) FavoriteDisplay(WorkspaceItem item) =>
            (item.Key, item.Name, item.IsFile ? item.Path : item.Destination().Address);
    }
}
