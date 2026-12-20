using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class PaneView
{
    private sealed record CopyDrag(PaneView Source, IReadOnlyList<WorkspaceItem> Items)
    {
        public (PaneView Pane, WorkspaceItem? Category)? Destination { get; set; }
    }

    [ThreadStatic]
    private static CopyDrag? activeCopyDrag;

    private (PaneRow Row, Point Origin, bool PreserveSelection)? copyDragStart;

    internal Func<bool>? CanStartCopyDrag { get; set; }
    internal Func<PaneView, bool>? CanAcceptCopyDrag { get; set; }
    internal Func<Location?>? GetFileDropLocation { get; set; }
    internal event Action<PaneView, IReadOnlyList<WorkspaceItem>, WorkspaceItem?>? CopyDropped;
    internal event Action<Location, string[]>? FilesDropped;

    private void TrackCopyDrag(MouseButtonEventArgs args, PaneRow row)
    {
        if (row.Related || args.ClickCount != 1 || args.RightButton != MouseButtonState.Released ||
            Keyboard.Modifiers != ModifierKeys.None || CanStartCopyDrag?.Invoke() != true)
        {
            return;
        }

        // WPF normally collapses a multi-selection on mouse-down. Defer it until a plain click completes.
        bool preserveSelection = Items.SelectedItems.Count > 1 && Items.SelectedItems.Contains(row);
        copyDragStart = (row, args.GetPosition(Items), preserveSelection);
        if (preserveSelection)
        {
            args.Handled = true;
        }
    }

    private void FinishCopyClick(PaneRow? row)
    {
        var start = copyDragStart;
        copyDragStart = null;
        if (start is { PreserveSelection: true } gesture && ReferenceEquals(row, gesture.Row))
        {
            Items.UnselectAll();
            Items.SelectedItem = row;
            (Items.ItemContainerGenerator.ContainerFromItem(row) as ListBoxItem)?.Focus();
        }
    }

    private void StartCopyDrag(MouseEventArgs args)
    {
        if (args.LeftButton != MouseButtonState.Pressed)
        {
            copyDragStart = null;
            return;
        }

        if (copyDragStart is not { } start || args.RightButton != MouseButtonState.Released)
        {
            return;
        }

        var point = args.GetPosition(Items);
        if (Math.Abs(point.X - start.Origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(point.Y - start.Origin.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        copyDragStart = null;
        var selection = Selection;
        if (CanStartCopyDrag?.Invoke() != true || !selection.Any(item => item.Key == start.Row.Item?.Key))
        {
            return;
        }

        firstClickedItem = null;
        ClearInlineRename();
        args.Handled = true;
        var drag = new CopyDrag(this, selection);
        var data = ItemTransferData.Create(selection);

        // Keep virtual-only drags nonempty without putting workspace objects on the Windows drag payload.
        data.SetData("FolderManager.CopyDrag", new MemoryStream([1]), autoConvert: false);
        DragDropEffects effect;
        activeCopyDrag = drag;
        try
        {
            effect = DragDrop.DoDragDrop(Items, data, DragDropEffects.Copy);
        }
        finally
        {
            activeCopyDrag = null;
        }

        if (effect == DragDropEffects.Copy && drag.Destination is { } destination)
        {
            CopyDropped?.Invoke(destination.Pane, drag.Items, destination.Category);
        }
    }

    private void CopyDragOver(object sender, DragEventArgs args) => UpdateCopyDrop(args, commit: false);

    private void CopyDrop(object sender, DragEventArgs args) => UpdateCopyDrop(args, commit: true);

    private void UpdateCopyDrop(DragEventArgs args, bool commit)
    {
        if (activeCopyDrag is { } drag && Window.GetWindow(drag.Source) == Window.GetWindow(this))
        {
            UpdatePaneCopyDrop(args, commit, drag);
        }
        else
        {
            UpdateFileDrop(args, commit);
        }
    }

    private void UpdatePaneCopyDrop(DragEventArgs args, bool commit, CopyDrag drag)
    {
        args.Handled = true;
        args.Effects = DragDropEffects.None;
        if ((args.AllowedEffects & DragDropEffects.Copy) == 0 ||
            drag.Source == this || CanAcceptCopyDrag?.Invoke(drag.Source) != true)
        {
            return;
        }

        var category = RowAt(args.OriginalSource) is
            { Related: false, Item: { Kind: ItemKind.Category or ItemKind.CategoryLink } item } ? item : null;
        if (category?.Missing == true)
        {
            return;
        }

        args.Effects = DragDropEffects.Copy;
        if (commit)
        {
            drag.Destination = (this, category);
        }
    }

    private void UpdateFileDrop(DragEventArgs args, bool commit)
    {
        try
        {
            if (!args.Data.GetDataPresent(DataFormats.FileDrop, autoConvert: false))
            {
                return;
            }

            args.Handled = true;
            args.Effects = DragDropEffects.None;
            if ((args.AllowedEffects & DragDropEffects.Copy) == 0 ||
                GetFileDropLocation?.Invoke() is not { } paneLocation ||
                GetFileDropTarget(RowAt(args.OriginalSource), paneLocation) is not { } target)
            {
                return;
            }

            if (!commit)
            {
                args.Effects = DragDropEffects.Copy;
                return;
            }

            var paths = ItemTransferData.ReadPaths(args.Data);
            if (paths.Length > 0)
            {
                args.Effects = DragDropEffects.Copy;
                FilesDropped?.Invoke(target, paths);
            }
        }
        catch (ExternalException)
        {
            args.Handled = true;
            args.Effects = DragDropEffects.None;
        }
    }

    /// <summary>
    /// Uses the folder or category under the pointer, or the pane for other rows and empty space.
    /// A missing folder or category target rejects the drop.
    /// </summary>
    internal static Location? GetFileDropTarget(PaneRow? row, Location paneLocation)
    {
        if (row is { Related: false, Item: { } item } &&
            item.Kind is ItemKind.Folder or ItemKind.FolderLink or ItemKind.Category or ItemKind.CategoryLink)
        {
            return item.Missing ? null : item.Destination();
        }

        return paneLocation;
    }
}
