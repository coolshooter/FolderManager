using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace FolderManager.Wpf;

/// <summary>
/// Displays a keyboard-accessible trail and lets the user enter a destination address.
/// </summary>
public partial class AddressBar : UserControl
{
    private IReadOnlyList<AddressCrumb> path = [];
    private string address = "";

    internal event Action<AddressCrumb>? CrumbSelected;
    internal event Action<string, IReadOnlyList<AddressCrumb>>? AddressEntered;
    internal event Action? EditCanceled;

    /// <summary>
    /// Indicates whether the address editor is open.
    /// </summary>
    internal bool IsEditing => Editor.Visibility == Visibility.Visible;

    /// <summary>
    /// Initializes an empty address bar.
    /// </summary>
    public AddressBar()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Sets the visible caption, accessible names, and optional address-editing shortcut hint.
    /// </summary>
    internal void Describe(string caption, string label, string? editShortcut = null)
    {
        PathCaption.Text = caption;
        AutomationProperties.SetName(this, label);
        AutomationProperties.SetName(Editor, $"{label} destination address");
        string editHint = editShortcut is null ? "Click empty space to edit." :
            $"Click empty space or press {editShortcut} to edit.";
        PathCaption.ToolTip = $"{editHint} Right-click the bar for the full trail and edit command.";
    }

    /// <summary>
    /// Updates the visible trail and the destination used when editing the address.
    /// </summary>
    internal void SetPath(IReadOnlyList<AddressCrumb> crumbs, string destination, bool reset)
    {
        if (reset || address != destination)
        {
            EndEdit();
            Crumbs.ResetBrowsePosition();
        }

        address = destination;
        if (!path.SequenceEqual(crumbs))
        {
            path = crumbs;
            RenderCrumbs();
        }
    }

    /// <summary>
    /// Focuses the address editor and selects the current destination for replacement.
    /// </summary>
    internal void BeginEdit()
    {
        if (Editor.Visibility != Visibility.Visible)
        {
            Editor.Text = AddressCrumb.FormatTrail(path);
            Crumbs.Visibility = Visibility.Hidden;
            Editor.Visibility = Visibility.Visible;
        }

        Editor.Focus();
        Editor.SelectAll();
    }

    /// <summary>
    /// Discards an unsubmitted address and clears its selection.
    /// </summary>
    internal void CancelEdit() => EndEdit();

    private void RenderCrumbs()
    {
        Crumbs.ResetBrowsePosition();
        Crumbs.Breadcrumbs.Clear();
        for (int index = 0; index < path.Count; index++)
        {
            var crumb = path[index];
            bool last = index == path.Count - 1;
            var label = new TextBlock
            {
                Text = crumb.Label,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = last ? FontWeights.SemiBold : FontWeights.Normal
            };
            var content = new DockPanel();
            if (!last && !crumb.Label.EndsWith('\\'))
            {
                var separator = new TextBlock
                {
                    Text = "\\", Margin = new Thickness(3, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Foreground, Opacity = 0.6
                };
                DockPanel.SetDock(separator, Dock.Right);
                content.Children.Add(separator);
            }

            content.Children.Add(label);
            var button = Ui.Button(content, crumb.Label);
            button.Foreground = Foreground;
            button.ToolTip = $"{crumb.Label}\n{crumb.Location.Address}";
            button.Height = 24;
            button.Padding = new Thickness(2, 0, last ? 2 : 0, 0);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Click += (_, _) => CrumbSelected?.Invoke(crumb);

            Crumbs.Breadcrumbs.Add(button);
        }
    }

    private void ShowPathAtPointer(object sender, MouseButtonEventArgs args)
    {
        if (Editor.Visibility != Visibility.Visible && path.Count > 0)
        {
            args.Handled = true;
            ShowPathMenu(atPointer: true);
        }
    }

    private void HandlePathMenuKey(object sender, KeyEventArgs args)
    {
        if (Editor.Visibility != Visibility.Visible && path.Count > 0 &&
            (args.Key == Key.Apps || (args.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)))
        {
            args.Handled = true;
            ShowPathMenu(atPointer: false);
        }
    }

    private void ShowPathMenu(bool atPointer)
    {
        var entries = path.Select(crumb =>
        {
            var entry = Ui.Entry(crumb.Label, () => CrumbSelected?.Invoke(crumb));
            entry.Header = new TextBlock { Text = crumb.Label, TextTrimming = TextTrimming.CharacterEllipsis };
            entry.MaxWidth = 480;
            entry.ToolTip = crumb.Location.Address;
            AutomationProperties.SetName(entry, crumb.Label);
            return entry;
        }).Append(Ui.Entry("Edit address", () => Dispatcher.InvokeAsync(BeginEdit))).ToArray();
        Ui.Menu(this, entries, atPointer);
    }

    private void EditorLostFocus(object sender, KeyboardFocusChangedEventArgs args) => EndEdit();

    private void BackgroundClicked(object sender, MouseButtonEventArgs args)
    {
        if (Editor.Visibility != Visibility.Visible)
        {
            args.Handled = true;
            BeginEdit();
        }
    }

    private void EndEdit()
    {
        if (Editor.Visibility != Visibility.Visible)
        {
            return;
        }

        Editor.Select(Editor.SelectionStart, 0);
        Editor.Visibility = Visibility.Collapsed;
        Crumbs.Visibility = Visibility.Visible;
    }

    private void EditorKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key is Key.Enter or Key.Escape)
        {
            args.Handled = true;
            string text = Editor.Text;
            EndEdit();
            if (args.Key == Key.Enter && !string.IsNullOrWhiteSpace(text))
            {
                Crumbs.Breadcrumbs.OfType<Button>().LastOrDefault(button => button.IsVisible)?.Focus();
                AddressEntered?.Invoke(text, path);
            }
            else
            {
                EditCanceled?.Invoke();
            }
        }
    }
}
