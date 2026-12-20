using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Displays a navigation pane and reports user gestures to the workspace window.
/// </summary>
public partial class PaneView : UserControl
{
    private int rightAnchor = -1;
    private bool backgroundRightDown;
    private PaneRow? relatedRightDown;
    private Point rightOrigin;
    private (string Key, bool Related, string? SubjectKey)? firstClickedItem;
    private bool dragging;
    private bool rendering;
    private bool showingRelations;
    private bool isActive;
    private bool? defaultRouteBarExpanded;
    private bool? defaultLocationBarExpanded;
    private bool routeBarExpanded;
    private bool locationBarExpanded;

    internal event Action<PaneView>? SelectionUpdated;
    internal event Action<PaneView, PaneRow>? RowOpened;
     internal event Action<string, IReadOnlyList<AddressCrumb>, bool>? AddressEntered;
    internal event Action<PaneView, AddressCrumb>? CrumbSelected;
    internal event Action<bool>? UpRequested;
    internal event Action? BackRequested;
    internal event Action? ForwardRequested;
    internal event Action? MatchLocationRequested;
    internal event Action<PaneView, FrameworkElement>? MenuRequested;
    internal event Action<PaneView, SortMode>? SortRequested;
    internal event Action<PaneView, PaneRow>? ItemMenuRequested;
    internal event Action<PaneView>? BackgroundMenuRequested;

    internal IReadOnlyList<WorkspaceItem> Selection => Items.SelectedItems.OfType<PaneRow>()
        .Where(row => !row.Related && row.Item is not null).Select(row => row.Item!).ToArray();

    /// <summary>
    /// Captures the displayed order of selectable workspace items before deleting a selection.
    /// </summary>
    internal string[] GetItemOrder() => GetItemRows().Select(row => GetSelectionKey(row.Item!)).ToArray();

    /// <summary>
    /// Selects and reveals the surviving neighbor of the deleted rows after the list is refreshed.
    /// </summary>
    internal bool SelectAfterRemoval(IReadOnlyList<string> previousOrder,
        IEnumerable<WorkspaceItem> removedSelection)
    {
        var rows = GetItemRows().ToArray();
        var currentOrder = rows.Select(row => GetSelectionKey(row.Item!)).ToArray();
        var selectedKeys = removedSelection.Select(GetSelectionKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextKey = GetNextItemKeyAfterRemoval(previousOrder, selectedKeys, currentOrder);
        int index = Array.FindIndex(currentOrder, key => StringComparer.OrdinalIgnoreCase.Equals(key, nextKey));
        if (index < 0)
        {
            return false;
        }

        Items.SelectedItem = rows[index];
        Items.ScrollIntoView(rows[index]);
        Items.UpdateLayout();
        return true;
    }

    /// <summary>
    /// From the first removed row, prefers a surviving item below it, then one above it.
    /// Returns no replacement if any selected item survived or the refreshed list is empty.
    /// </summary>
    internal static string? GetNextItemKeyAfterRemoval(IReadOnlyList<string> previousOrder,
        IReadOnlySet<string> selectedKeys, IReadOnlyList<string> currentOrder)
    {
        var currentKeys = currentOrder.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (currentKeys.Overlaps(selectedKeys))
        {
            return null;
        }

        int anchor = previousOrder.TakeWhile(key => !selectedKeys.Contains(key)).Count();
        if (anchor == previousOrder.Count)
        {
            return null;
        }

        return previousOrder.Skip(anchor + 1).FirstOrDefault(currentKeys.Contains) ??
            previousOrder.Take(anchor).Reverse().FirstOrDefault(currentKeys.Contains) ??
            currentOrder.FirstOrDefault();
    }

    private IEnumerable<PaneRow> GetItemRows() => Items.Items.OfType<PaneRow>()
        .Where(row => !row.Related && row.Item is not null);

    private static string GetSelectionKey(WorkspaceItem item) => item.IsLink ? item.Key : item.Path ?? item.Key;

    /// <summary>
    /// Initializes an empty pane.
    /// </summary>
    public PaneView()
    {
        InitializeComponent();
        RouteBar.Describe("Nav. route", "Navigation route");
        LocationBar.Describe("Location", "Current location", "Ctrl+L");
        foreach (var bar in new[] { RouteBar, LocationBar })
        {
            bar.CrumbSelected += crumb => CrumbSelected?.Invoke(this, crumb);
             bar.AddressEntered += (address, trail) => AddressEntered?.Invoke(address, trail, bar == RouteBar);
            bar.EditCanceled += () => FocusList();
        }

        SizeChanged += (_, _) => UpdateColumnLayout();
        renameDelay.Tick += RenameDelayElapsed;
        Unloaded += (_, _) => ClearInlineRename();
        IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!IsKeyboardFocusWithin && !rendering)
            {
                ClearInlineRename();
            }
        };
    }

    /// <summary>
    /// Updates the active indicator without disturbing the pane's selection.
    /// </summary>
    internal void SetActive(bool active)
    {
        if (!active)
        {
            firstClickedItem = null;
            ClearInlineRename();
        }

        Card.BorderBrush = Ui.Brush(active ? "Accent" : "Line");
        isActive = active;
        UpdateActiveBadge();
    }

    /// <summary>
    /// Enables each Up button when its breadcrumb trail has a preceding step.
    /// </summary>
    internal void SetUpAvailability(bool route, bool location)
    {
        RouteUp.IsEnabled = route;
        LocationUp.IsEnabled = location;
    }

    /// <summary>
    /// Prevents commands from using rows belonging to the preceding location.
    /// </summary>
    internal void SetLoading(bool loading)
    {
        Items.IsEnabled = !loading;
        RelatedItems.IsEnabled = !loading;
        if (loading)
        {
            copyDragStart = null;
            ClearInlineRename();
            firstClickedItem = null;
            EndRightGesture();
            SelectionCount.Text = "";
            Count.Text = "Loading…";
        }
    }

    /// <summary>
    /// Renders a list or relationships view, retaining matching selections and scroll position.
    /// </summary>
    internal void Render(string side, string address, IReadOnlyList<AddressCrumb> route,
        IReadOnlyList<AddressCrumb> location, ItemSort sort, IReadOnlyList<PaneRow> rows, string count,
        bool relations, bool showRouteBar, bool showLocationBar, bool reset,
        IReadOnlySet<string>? select = null)
    {
        rendering = true;
        HideInlineRename();
        if (reset)
        {
            copyDragStart = null;
            CancelPendingRename();
            firstClickedItem = null;
        }

        var keys = select ?? (!reset ? Selection.SelectMany(item => !item.IsLink && item.Path is { } path
                ? new[] { item.Key, path } : [item.Key])
            .ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>());
        var scroll = Ui.Descendant<ScrollViewer>(Items);
        double offset = reset ? 0 : scroll?.VerticalOffset ?? 0;
        Caption.Text = $"{side.ToUpperInvariant()} PANE";
        showingRelations = relations;
        if (defaultRouteBarExpanded != showRouteBar)
        {
            defaultRouteBarExpanded = routeBarExpanded = showRouteBar;
        }

        if (defaultLocationBarExpanded != showLocationBar)
        {
            defaultLocationBarExpanded = locationBarExpanded = showLocationBar;
        }

        UpdateAddressBarLayout();
        RelationshipsHeading.Visibility = relations ? Visibility.Visible : Visibility.Collapsed;
        RouteBar.SetPath(route, address, reset || RouteBarRow.Visibility == Visibility.Collapsed);
        LocationBar.SetPath(location, address, reset || LocationBarRow.Visibility == Visibility.Collapsed);
        BackToFiles.Visibility = relations ? Visibility.Visible : Visibility.Collapsed;
        UpButtons.Visibility = relations ? Visibility.Collapsed : Visibility.Visible;
        UpdateColumnLayout();
        foreach (var header in SortHeaders())
        {
            var column = (SortMode)header.Tag;
            bool active = sort.Mode == column;
            string direction = sort.Descending ? "descending" : "ascending";
            header.Content = active ? $"{column} {(sort.Descending ? "↓" : "↑")}" : column.ToString();
            header.Foreground = Ui.Brush(active ? "Accent" : "Muted");
            header.ToolTip = active ? $"{column}: {direction}. Click to reverse the sort."
                : $"Sort by {column} within item groups.";
            AutomationProperties.SetName(header, $"Sort by {column}");
            AutomationProperties.SetItemStatus(header, active ? direction : "");
        }
        EndRightGesture();
        Items.ItemsSource = new ObservableCollection<PaneRow>(rows);
        foreach (var row in rows.Where(row => !row.Related && row.Item is { } item &&
            (keys.Contains(item.Key) || !item.IsLink && item.Path is { } path && keys.Contains(path))))
        {
            Items.SelectedItems.Add(row);
        }

        scroll?.ScrollToVerticalOffset(offset);
        if (select is not null && Items.SelectedItem is { } selected)
        {
            Items.ScrollIntoView(selected);
        }

        Count.Text = count;
        UpdateCount();
        rendering = false;
    }

    private Button[] SortHeaders() => [NameHeader, UsageHeader, ModifiedHeader];

    private void UpdateColumnLayout()
    {
        UpdateActiveBadge();
        bool showDate = ActualWidth >= 320;
        DateColumn.Width = new GridLength(showDate ? 92 : 0);
        RelatedItems.MaxHeight = Math.Max(96, ActualHeight / 3);
        HeaderRow.Height = new GridLength(showingRelations ? 0 : 32);
        NameHeader.Visibility = UsageHeader.Visibility = HeaderVisibility(true);
        ModifiedHeader.Visibility = HeaderVisibility(showDate);

        Visibility HeaderVisibility(bool fits) => !showingRelations && fits
            ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Updates the pinned footer without replacing the main item list or its selection.
    /// </summary>
    internal void RenderRelatedRows(IReadOnlyList<PaneRow> rows, bool reset = false, string? focusSection = null)
    {
        if (!reset && RelatedItems.ItemsSource is IReadOnlyList<PaneRow> previous && previous.SequenceEqual(rows))
        {
            return;
        }

        relatedRightDown = null;
        var scroll = Ui.Descendant<ScrollViewer>(RelatedItems);
        double offset = reset ? 0 : scroll?.VerticalOffset ?? 0;
        RelatedItems.ItemsSource = rows;
        RelatedItems.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        scroll?.ScrollToVerticalOffset(offset);
        if (focusSection is not null && rows.FirstOrDefault(row => row.Action == focusSection) is { } header)
        {
            RelatedItems.ScrollIntoView(header);
            RelatedItems.UpdateLayout();
            (RelatedItems.ItemContainerGenerator.ContainerFromItem(header) as ListBoxItem)?.Focus();
        }
    }

    /// <summary>
    /// Focuses the file list and optionally its keyboard cursor.
    /// </summary>
    internal void FocusList(bool cursor = true)
    {
        Items.Focus();
        if (cursor && Items.Items.Count > 0)
        {
            var row = Items.SelectedItem ?? Items.Items.Cast<PaneRow>().FirstOrDefault(x => x.Item is not null)
                ?? Items.Items[0];
            if (Items.ItemContainerGenerator.ContainerFromItem(row) is ListBoxItem container)
            {
                container.Focus();
            }
        }
    }

    /// <summary>
    /// Indicates whether an address bar is expanded in the pane's file view.
    /// </summary>
    internal bool HasExpandedAddressBar => routeBarExpanded || locationBarExpanded;

    private void UpdateAddressBarLayout()
    {
        bool routeVisible = !showingRelations && routeBarExpanded;
        bool locationVisible = !showingRelations && locationBarExpanded;
        AddressBarButtons.Visibility = showingRelations ? Visibility.Collapsed : Visibility.Visible;
        RouteBarRow.Visibility = routeVisible ? Visibility.Visible : Visibility.Collapsed;
        LocationBarRow.Visibility = locationVisible ? Visibility.Visible : Visibility.Collapsed;
        RouteBarRow.Margin = new Thickness(0, 0, 0, routeVisible && locationVisible ? 4 : 0);
        DescribeAddressBarButton(ToggleRouteBar, ToggleRouteGlyph, "Nav. route", routeBarExpanded);
        DescribeAddressBarButton(ToggleLocationBar, ToggleLocationGlyph, "Location", locationBarExpanded);
    }

    private void UpdateActiveBadge() => ActiveBadge.Visibility = isActive && ActualWidth >= 332
        ? Visibility.Visible : Visibility.Collapsed;

    private static void DescribeAddressBarButton(Button button, Glyph glyph, string label, bool expanded)
    {
        glyph.Symbol = expanded ? "Collapse" : "Expand";
        string action = $"{(expanded ? "Collapse" : "Expand")} {label} bar";
        button.ToolTip = action;
        AutomationProperties.SetName(button, action);
    }

    private void ToggleAddressBarClicked(object sender, RoutedEventArgs args)
    {
        bool route = sender == ToggleRouteBar || sender == CollapseRouteBar;
        bool expanded = route ? routeBarExpanded : locationBarExpanded;
        if (expanded)
        {
            var row = route ? RouteBarRow : LocationBarRow;
            if (row.IsKeyboardFocusWithin)
            {
                (route ? ToggleRouteBar : ToggleLocationBar).Focus();
            }

            (route ? RouteBar : LocationBar).CancelEdit();
        }

        if (route)
        {
            routeBarExpanded = !expanded;
        }
        else
        {
            locationBarExpanded = !expanded;
        }

        UpdateAddressBarLayout();
    }

    /// <summary>
    /// Opens the Location editor when visible, or the Nav. route editor if only that bar is visible.
    /// </summary>
    internal void BeginAddress()
    {
        if (LocationBar.IsVisible)
        {
            LocationBar.BeginEdit();
        }
        else if (RouteBar.IsVisible)
        {
            RouteBar.BeginEdit();
        }
    }

    private void SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!rendering)
        {
            if (renameRow is not null && !ReferenceEquals(renameRow, Items.SelectedItem))
            {
                HideInlineRename();
            }

            UpdateCount();
            SelectionUpdated?.Invoke(this);
        }
    }

    private void UpdateCount() => SelectionCount.Text = Selection.Count is var count && count > 0
        ? $"{count} selected" : "";

    private void ListScrolled(object sender, ScrollChangedEventArgs args)
    {
        // The inline editor's scroll events also bubble here when the caret moves through a long name.
        if (args.OriginalSource is ScrollViewer viewer && ReferenceEquals(viewer.TemplatedParent, Items))
        {
            if (args.HorizontalChange != 0 || args.VerticalChange != 0)
            {
                ClearInlineRename();
            }

            ScrollGutter.Width = new(viewer.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 15 : 5);
        }
    }

    /// <summary>
    /// Updates visibility and availability of the pane's Back and Forward navigation buttons.
    /// </summary>
    internal void SetHistoryAvailability(bool visible, bool canBack, bool canForward)
    {
        BackButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        ForwardButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = canBack;
        ForwardButton.IsEnabled = canForward;
    }

    /// <summary>
    /// Updates visibility and availability of the button that navigates to the other pane's location.
    /// </summary>
    internal void SetMatchLocationAvailability(bool visible, bool enabled)
    {
        MatchLocationButton.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        MatchLocationButton.IsEnabled = enabled;
    }

    private void BackClicked(object sender, RoutedEventArgs args) => BackRequested?.Invoke();

    private void ForwardClicked(object sender, RoutedEventArgs args) => ForwardRequested?.Invoke();

    private void MatchLocationClicked(object sender, RoutedEventArgs args) => MatchLocationRequested?.Invoke();

    private void OptionsClicked(object sender, RoutedEventArgs args) => MenuRequested?.Invoke(this, Options);

    private void UpClicked(object sender, RoutedEventArgs args) => UpRequested?.Invoke(sender == LocationUp);

    private void PaneBackgroundClicked(object sender, MouseButtonEventArgs args)
    {
        copyDragStart = null;
        if (RowAt(args.OriginalSource) is not null)
        {
            return;
        }

        firstClickedItem = null;
        CancelPendingRename();
        if ((RouteBar.IsEditing || LocationBar.IsEditing || Keyboard.FocusedElement is TextBox) &&
            !RouteBar.IsMouseOver && !LocationBar.IsMouseOver)
        {
            RouteBar.CancelEdit();
            LocationBar.CancelEdit();
            FocusList(cursor: false);
        }
    }

    private void SortClicked(object sender, RoutedEventArgs args)
    {
        if (Items.IsEnabled && sender is Button { Tag: SortMode column })
        {
            SortRequested?.Invoke(this, column);
        }
    }

    private void BackToFilesClicked(object sender, RoutedEventArgs args) => Open(new("", "", Action: "Files"));

    private void ListKeyDown(object sender, KeyEventArgs args)
    {
        firstClickedItem = null;
        if (IsEditingName)
        {
            return;
        }

        ClearInlineRename();
        var row = RowAt(args.OriginalSource) ?? (sender as ListBox)?.SelectedItem as PaneRow;
        if (row is null)
        {
            return;
        }

        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (key == Key.Enter)
        {
            args.Handled = true;
            Open(row);
        }
        else if (key == Key.Apps || (key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift))
        {
            args.Handled = true;
            ItemMenuRequested?.Invoke(this, row);
        }
    }

    private void LeftDown(object sender, MouseButtonEventArgs args)
    {
        copyDragStart = null;
        if (IsOverRenameControl())
        {
            firstClickedItem = null;
            return;
        }

        ClearInlineRename();
        if (RowAt(args.OriginalSource) is not { Item: { } item } row)
        {
            firstClickedItem = null;
            return;
        }

        // Use the item identity so refreshing the pane between clicks doesn't break the gesture.
        var clickedItem = (item.Key, row.Related, row.RelationSubject?.Key);
        bool sameItem = firstClickedItem == clickedItem;
        firstClickedItem = args.ClickCount == 1 ? clickedItem : null;
        if (args.ClickCount == 2 && sameItem)
        {
            args.Handled = true;
            Open(row);
        }
        else if (args.ClickCount == 1 && sameItem && Keyboard.Modifiers == ModifierKeys.None &&
            CanRenameRow(row) && IsOnlySelectedRow(row))
        {
            renameClickItemKey = item.Key;
        }

        if (sender == Items)
        {
            TrackCopyDrag(args, row);
        }
    }

    private void LeftUp(object sender, MouseButtonEventArgs args)
    {
        var row = RowAt(args.OriginalSource);
        FinishCopyClick(row);
        if (renameClickItemKey is { } itemKey && IsRenameRow(row, itemKey) &&
            Keyboard.Modifiers == ModifierKeys.None)
        {
            // The repeat click can still be the first half of a double-click.
            renameDelay.Start();
        }
        else
        {
            CancelPendingRename();
        }

        if (row is { Action: not null })
        {
            Open(row);
        }
    }

    private void Open(PaneRow row)
    {
        if (!row.IsHint)
        {
            RowOpened?.Invoke(this, row);
        }
    }

    private void RightDown(object sender, MouseButtonEventArgs args)
    {
        firstClickedItem = null;
        backgroundRightDown = false;
        if (IsOverRenameControl())
        {
            return;
        }

        ClearInlineRename();
        var hitRow = RowAt(args.OriginalSource);
        if (hitRow is { Item: not null } row)
        {
            rightAnchor = Items.Items.IndexOf(row);
            rightOrigin = args.GetPosition(Items);
            dragging = false;
            args.Handled = true;
        }
        else if (!showingRelations && hitRow is null && !IsInsideScrollBar(args.OriginalSource) &&
            IsBelowItems(args.GetPosition(Items)))
        {
            rightAnchor = -1;
            backgroundRightDown = true;
            rightOrigin = args.GetPosition(Items);
            dragging = false;
            args.Handled = true;
        }
    }

    private void RightMove(object sender, MouseEventArgs args)
    {
        if (rightAnchor < 0 || args.RightButton != MouseButtonState.Pressed ||
            Math.Abs(args.GetPosition(Items).Y - rightOrigin.Y) < SystemParameters.MinimumVerticalDragDistance && !dragging)
        {
            return;
        }

        if (!dragging)
        {
            dragging = true;
            if (!Items.CaptureMouse())
            {
                EndRightGesture();
                return;
            }
        }

        var point = args.GetPosition(Items);
        if (point.Y < 12 || point.Y > Items.ActualHeight - 12)
        {
            var scroll = Ui.Descendant<ScrollViewer>(Items);
            scroll?.ScrollToVerticalOffset(scroll.VerticalOffset + (point.Y < 12 ? -20 : 20));
        }

        if (RowAt(Items.InputHitTest(new Point(Math.Clamp(point.X, 6, Math.Max(6, Items.ActualWidth - 20)),
            Math.Clamp(point.Y, 6, Math.Max(6, Items.ActualHeight - 6))))) is not { } row)
        {
            return;
        }

        // Capture can cancel the gesture, and a hit container may no longer belong to the list.
        int end = Items.Items.IndexOf(row);
        if (GetRightDragRange(rightAnchor, end, Items.Items.Count) is not { } range)
        {
            return;
        }

        Items.SelectedItems.Clear();
        for (int index = range.First; index <= range.Last; index++)
        {
            if (Items.Items[index] is PaneRow { Item: not null, Related: false } entry)
            {
                Items.SelectedItems.Add(entry);
            }
        }
    }

    /// <summary>
    /// Returns the inclusive drag range, or null if either endpoint is outside the current list.
    /// </summary>
    /// <param name="anchor">The pressed row index, or -1 if the gesture was canceled.</param>
    /// <param name="end">The hit row index, or -1 if the row is no longer in the list.</param>
    /// <param name="rowCount">The number of rows currently in the pane list.</param>
    internal static (int First, int Last)? GetRightDragRange(int anchor, int end, int rowCount)
    {
        if (anchor < 0 || anchor >= rowCount || end < 0 || end >= rowCount)
        {
            return null;
        }

        return (Math.Min(anchor, end), Math.Max(anchor, end));
    }

    /// <summary>
    /// Determines whether a right-button release in empty space below items should open the current
    /// location menu.
    /// </summary>
    /// <param name="startedOnBackground">Whether the right-button press started below the items.</param>
    /// <param name="dragging">Whether a right-drag selection gesture became active.</param>
    /// <param name="releasedOnBackground">Whether the right-button release stayed below the items.</param>
    /// <param name="origin">Pointer coordinates at button press.</param>
    /// <param name="release">Pointer coordinates at button release.</param>
    /// <param name="minHorizontalDrag">Horizontal drag threshold in pixels.</param>
    /// <param name="minVerticalDrag">Vertical drag threshold in pixels.</param>
    internal static bool ShouldOpenBackgroundMenu(bool startedOnBackground, bool dragging,
        bool releasedOnBackground, Point origin, Point release,
        double minHorizontalDrag, double minVerticalDrag) =>
        startedOnBackground && !dragging && releasedOnBackground &&
        Math.Abs(release.X - origin.X) < minHorizontalDrag &&
        Math.Abs(release.Y - origin.Y) < minVerticalDrag;

    private void RightUp(object sender, MouseButtonEventArgs args)
    {
        if (backgroundRightDown)
        {
            var point = args.GetPosition(Items);
            bool releasedOnBackground = !showingRelations && RowAt(args.OriginalSource) is null &&
                !IsInsideScrollBar(args.OriginalSource) && IsBelowItems(point);
            bool openBackgroundMenu = ShouldOpenBackgroundMenu(backgroundRightDown, dragging,
                releasedOnBackground, rightOrigin, point,
                SystemParameters.MinimumHorizontalDragDistance,
                SystemParameters.MinimumVerticalDragDistance);
            EndRightGesture();
            args.Handled = true;
            if (openBackgroundMenu)
            {
                var rows = Items.ItemsSource;
                Dispatcher.InvokeAsync(() =>
                {
                    if (Items.IsEnabled && ReferenceEquals(Items.ItemsSource, rows))
                    {
                        BackgroundMenuRequested?.Invoke(this);
                    }
                }, DispatcherPriority.Input);
            }

            return;
        }

        if (rightAnchor < 0)
        {
            return;
        }

        var row = (PaneRow)Items.Items[rightAnchor];
        bool openMenu = !dragging && ReferenceEquals(RowAt(args.OriginalSource), row);
        EndRightGesture();
        args.Handled = true;
        if (openMenu)
        {
            if (!row.Related && !Items.SelectedItems.Contains(row))
            {
                Items.SelectedItem = row;
            }

            var rows = Items.ItemsSource;

            // Let WPF finish the mouse-up before the popup takes focus and mouse capture.
            Dispatcher.InvokeAsync(() =>
            {
                if (Items.IsEnabled && ReferenceEquals(Items.ItemsSource, rows))
                {
                    ItemMenuRequested?.Invoke(this, row);
                }
            }, DispatcherPriority.Input);
        }
    }

    private void ListMouseLeave(object sender, MouseEventArgs args)
    {
        if (!renameDelay.IsEnabled)
        {
            CancelPendingRename();
        }

        if (!dragging)
        {
            rightAnchor = -1;
            backgroundRightDown = false;
        }
    }

    private void CaptureLost(object sender, MouseEventArgs args)
    {
        if (ReferenceEquals(args.OriginalSource, Items))
        {
            rightAnchor = -1;
            backgroundRightDown = false;
            dragging = false;
        }
    }

    private void EndRightGesture()
    {
        bool releaseCapture = dragging && Items.IsMouseCaptured;
        rightAnchor = -1;
        backgroundRightDown = false;
        dragging = false;
        if (releaseCapture)
        {
            Items.ReleaseMouseCapture();
        }
    }

    private bool IsBelowItems(Point point)
    {
        if (point.Y <= Items.Padding.Top || Items.ActualWidth <= 0)
        {
            return false;
        }

        bool hasNonHintRow = Items.Items.OfType<PaneRow>().Any(row => !row.IsHint);
        if (!hasNonHintRow)
        {
            return true;
        }

        double probeX = Math.Clamp(Items.ActualWidth / 2, 6, Math.Max(6, Items.ActualWidth - 20));
        return RowAt(Items.InputHitTest(new Point(probeX, point.Y))) is not { IsHint: false };
    }

    private static bool IsInsideScrollBar(object? source)
    {
        for (var current = source as DependencyObject; current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is ScrollBar)
            {
                return true;
            }
        }

        return false;
    }

    private void RelatedRightDown(object sender, MouseButtonEventArgs args)
    {
        firstClickedItem = null;
        ClearInlineRename();
        relatedRightDown = RowAt(args.OriginalSource) is { Item: not null } row ? row : null;
        args.Handled = relatedRightDown is not null;
    }

    private void RelatedRightUp(object sender, MouseButtonEventArgs args)
    {
        var row = relatedRightDown;
        relatedRightDown = null;
        if (row is not null && ReferenceEquals(row, RowAt(args.OriginalSource)))
        {
            args.Handled = true;
            var rows = RelatedItems.ItemsSource;
            Dispatcher.InvokeAsync(() =>
            {
                if (RelatedItems.IsEnabled && ReferenceEquals(rows, RelatedItems.ItemsSource))
                {
                    ItemMenuRequested?.Invoke(this, row);
                }
            }, DispatcherPriority.Input);
        }
    }

    private PaneRow? RowAt(object? source) => source is DependencyObject element &&
        (ItemsControl.ContainerFromElement(Items, element) ??
            ItemsControl.ContainerFromElement(RelatedItems, element)) is ListBoxItem container
            ? container.Content as PaneRow : null;
}
