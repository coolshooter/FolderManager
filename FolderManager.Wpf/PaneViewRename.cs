using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class PaneView
{
    private readonly DispatcherTimer renameDelay = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime)
    };

    private string? renameClickItemKey;
    private PaneRow? renameRow;
    private FrameworkElement? renameLabel;
    private TextBox? renameEditor;

    internal event Action<PaneView, WorkspaceItem, string>? InlineRenameRequested;

    /// <summary>
    /// Checks whether the window can rename the pane's current selection.
    /// </summary>
    internal Func<bool>? CanRenameSelection { get; set; }

    /// <summary>
    /// Indicates whether the name field is open and should receive typing instead of pane commands.
    /// </summary>
    internal bool IsEditingName => renameEditor?.IsVisible == true;

    private static bool CanRenameRow(PaneRow row) => row is { Related: false, Item: { } item } &&
        (item.IsLink || !item.Missing && !NativePaths.IsRoot(item.Path));

    private bool IsOverRenameControl() => renameEditor?.IsMouseOver == true;

    private void ListMouseMove(object sender, MouseEventArgs args)
    {
        if (!renameDelay.IsEnabled && renameClickItemKey is { } itemKey &&
            !IsRenameRow(RowAt(args.OriginalSource), itemKey))
        {
            CancelPendingRename();
        }

        RightMove(sender, args);
        if (!args.Handled)
        {
            StartCopyDrag(args);
        }
    }

    private bool IsOnlySelectedRow(PaneRow row) =>
        Items.SelectedItems.Count == 1 && ReferenceEquals(Items.SelectedItem, row);

    private static bool IsRenameRow(PaneRow? row, string itemKey) =>
        row is { Related: false, Item: { } item } && item.Key == itemKey;

    private void RenameDelayElapsed(object? sender, EventArgs args)
    {
        var itemKey = renameClickItemKey;
        CancelPendingRename();
        if (itemKey is not null && Items.SelectedItem is PaneRow row && IsRenameRow(row, itemKey) &&
            Window.GetWindow(this)?.IsActive == true && Mouse.LeftButton == MouseButtonState.Released &&
            Keyboard.Modifiers == ModifierKeys.None && TryBeginInlineRename(row))
        {
            firstClickedItem = null;
        }
    }

    private bool TryBeginInlineRename(PaneRow row)
    {
        if (!CanRenameRow(row) || !IsOnlySelectedRow(row) || CanRenameSelection?.Invoke() != true ||
            Items.ItemContainerGenerator.ContainerFromItem(row) is not ListBoxItem container ||
            Ui.Descendant<ContentPresenter>(container) is not { ContentTemplate: { } template } presenter ||
            template.FindName("NameDisplay", presenter) is not FrameworkElement label ||
            template.FindName("RenameEditor", presenter) is not TextBox editor)
        {
            return false;
        }

        renameRow = row;
        renameLabel = label;
        renameEditor = editor;
        editor.Text = row.Name;
        editor.Visibility = Visibility.Visible;
        if (editor.Focus())
        {
            label.Visibility = Visibility.Collapsed;
            editor.SelectAll();
            return true;
        }

        HideInlineRename();
        return false;
    }

    private void InlineRenameKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key is not (Key.Enter or Key.Escape) || sender is not TextBox editor ||
            renameRow?.Item is not { } item)
        {
            return;
        }

        args.Handled = true;
        string? name = null;
        if (args.Key == Key.Enter && CanRenameSelection?.Invoke() == true)
        {
            try
            {
                name = NativePaths.ValidateName(editor.Text);
            }
            catch (ArgumentException error)
            {
                editor.ToolTip = new ToolTip { Content = error.Message, PlacementTarget = editor, IsOpen = true };
                AutomationProperties.SetHelpText(editor, error.Message);
                return;
            }
        }

        HideInlineRename();
        FocusList();
        if (name is not null && name != item.Name)
        {
            InlineRenameRequested?.Invoke(this, item, name);
        }
    }

    private void InlineRenameLostFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (ReferenceEquals(sender, renameEditor))
        {
            HideInlineRename();
        }
    }

    private void ClearInlineRename()
    {
        CancelPendingRename();
        HideInlineRename();
    }

    private void CancelPendingRename()
    {
        renameDelay.Stop();
        renameClickItemKey = null;
    }

    private void HideInlineRename()
    {
        var editor = renameEditor;
        renameRow = null;
        renameEditor = null;
        if (renameLabel is { } label)
        {
            label.Visibility = Visibility.Visible;
            renameLabel = null;
        }

        if (editor is not null)
        {
            if (editor.ToolTip is ToolTip error)
            {
                error.IsOpen = false;
                editor.ClearValue(ToolTipProperty);
                editor.ClearValue(AutomationProperties.HelpTextProperty);
            }

            editor.Visibility = Visibility.Collapsed;
        }
    }
}
