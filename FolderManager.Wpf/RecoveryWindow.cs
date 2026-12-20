using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Displays missing records as a hierarchy and lets the user open the deepest available containing folder,
/// reconnect an item, or forget a hierarchy.
/// </summary>
internal sealed class RecoveryWindow : Window
{
    private readonly Workspace workspace;
    private readonly Action<string> openContainingFolder;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 0) };
    private readonly TreeView tree = new();
    private readonly StackPanel tools = new() { Orientation = Orientation.Horizontal };
    private readonly Button openContainingButton;
    private readonly Button searchButton;
    private readonly Button setPathButton;
    private readonly Button forgetSelectedButton;
    private readonly Button forgetAllButton;
    private readonly CancellationTokenSource closing = new();
    private bool closed;
    private IReadOnlyList<MissingItemNode> roots = [];
    private string? deepestAvailableFolder;

    /// <summary>
    /// Creates a recovery dialog for the workspace's missing filesystem records.
    /// </summary>
    /// <param name="owner">The parent window that owns this modal dialog.</param>
    /// <param name="workspace">The active workspace whose missing items are inspected and recovered.</param>
    /// <param name="openContainingFolder">Callback invoked with the deepest existing folder path to open in a new window.</param>
    internal RecoveryWindow(Window owner, Workspace workspace, Action<string> openContainingFolder)
    {
        this.workspace = workspace;
        this.openContainingFolder = openContainingFolder;
        Owner = owner;
        Title = "Recover moved or missing items";
        Width = 710;
        Height = 460;
        MinWidth = 580;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel { Margin = new(15) };
        var header = new TextBlock
        {
            Text = "Missing items", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new(0, 0, 0, 10)
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        DockPanel.SetDock(tools, Dock.Top);
        tools.Margin = new(0, 0, 0, 10);
        root.Children.Add(tools);

        searchButton = AddActionButton("Search nearby", Search, "PrimaryButton");
        searchButton.IsDefault = true;
        openContainingButton = AddActionButton("Open containing folder", OpenContainingFolder);
        setPathButton = AddActionButton("Set new path…", SetPath);
        forgetSelectedButton = AddActionButton("Forget selected", () => Forget(all: false));
        forgetAllButton = AddActionButton("Forget all", () => Forget(all: true));

        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);

        tree.ItemTemplate = CreateNodeTemplate();
        tree.SelectedItemChanged += (_, _) => UpdateSelectionState();
        root.Children.Add(tree);

        Content = root;
        Loaded += async (_, _) => await Run(() => Refresh(reconcile: true));
        Closed += (_, _) =>
        {
            closed = true;
            closing.Cancel();
            closing.Dispose();
        };
    }

    private Button AddActionButton(string label, Func<Task> action, string style = "OutlineButton")
    {
        var button = Ui.Button(label, label, style);
        button.Margin = new(0, 0, 6, 0);
        button.Click += async (_, _) => await Run(action);
        tools.Children.Add(button);
        return button;
    }

    private static HierarchicalDataTemplate CreateNodeTemplate()
    {
        var template = new HierarchicalDataTemplate(typeof(MissingItemNode))
        {
            ItemsSource = new Binding(nameof(MissingItemNode.Children))
        };

        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 2, 0, 2));
        row.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Item.Path"));

        var iconHost = new FrameworkElementFactory(typeof(Border));
        iconHost.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        iconHost.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 8, 0));
        iconHost.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        iconHost.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Item.TypeName"));

        var icon = new FrameworkElementFactory(typeof(Glyph));
        icon.SetValue(FrameworkElement.WidthProperty, 20d);
        icon.SetValue(FrameworkElement.HeightProperty, 20d);
        icon.SetValue(UIElement.ClipToBoundsProperty, true);
        icon.SetBinding(Glyph.SymbolProperty, new Binding("Item.Kind"));
        icon.SetBinding(Glyph.ItemProperty, new Binding(nameof(MissingItemNode.Item)));
        iconHost.AppendChild(icon);
        row.AppendChild(iconHost);

        var label = new FrameworkElementFactory(typeof(TextBlock));
        label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(MissingItemNode.DisplayLabel)));
        row.AppendChild(label);

        var nested = new FrameworkElementFactory(typeof(TextBlock));
        nested.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        nested.SetValue(TextBlock.ForegroundProperty, Ui.Brush("Muted"));
        nested.SetBinding(TextBlock.TextProperty, new Binding(nameof(MissingItemNode.NestedSummary)));
        row.AppendChild(nested);

        template.VisualTree = row;
        return template;
    }

    private MissingItemNode? SelectedNode => tree.SelectedItem as MissingItemNode;

    private Task OpenContainingFolder()
    {
        if (SelectedNode is null)
        {
            return Task.CompletedTask;
        }

        string? folder = NativePaths.FindDeepestExistingFolder(SelectedNode.Item.Path);
        if (folder is null)
        {
            status.Text = "No existing containing folder is currently available for the selected item.";
            UpdateSelectionState();
            return Task.CompletedTask;
        }

        openContainingFolder(folder);
        status.Text = $"Opened {folder} in a new window.";
        return Task.CompletedTask;
    }

    private async Task Search()
    {
        if (SelectedNode is not { Item: { IsFile: false } item })
        {
            return;
        }

        status.Text = "Checking nearby folders…";
        var token = closing.Token;
        var found = await Task.Run(() => workspace.Search(item, token), token);
        token.ThrowIfCancellationRequested();
        if (found is not { } candidate)
        {
            status.Text = "No match found within the search limit. Use Set new path to locate the item manually.";
            return;
        }

        if (!candidate.Identified && MessageBox.Show(this,
            $"This folder has similar contents. Is it the same folder?\n\n{candidate.Path}", "Confirm match",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }

        await Task.Run(() => workspace.Recover(item, candidate.Path));
        await Refresh();
    }

    private async Task SetPath()
    {
        if (SelectedNode is not { Item: var item })
        {
            return;
        }

        var path = PromptWindow.Ask(this, "Set new path", "Exact replacement path", "", $"Previous path: {item.Path}",
            "Reconnect", text => string.IsNullOrWhiteSpace(text) ? throw new ArgumentException("Enter a path.") : text);
        if (path is not null)
        {
            await Task.Run(() => workspace.Recover(item, path));
            await Refresh();
        }
    }

    private async Task Forget(bool all)
    {
        var items = all ? roots.Select(node => node.Item).ToArray() :
            SelectedNode is { Item: var item } ? [item] : [];
        if (items.Length == 0 || MessageBox.Show(this,
            "Forget the selected missing records and their stored organization? Files on disk are not changed.",
            "Forget missing metadata", MessageBoxButton.OKCancel, MessageBoxImage.Warning,
            MessageBoxResult.Cancel) != MessageBoxResult.OK)
        {
            return;
        }

        await Task.Run(() =>
        {
            foreach (var entry in items)
            {
                workspace.Forget(entry);
            }
        });
        await Refresh();
    }

    private async Task Refresh(bool reconcile = false)
    {
        roots = await Task.Run(() => workspace.MissingItemTree(reconcile));
        if (closed)
        {
            return;
        }

        if (roots.Count == 0)
        {
            Close();
            return;
        }

        tree.ItemsSource = roots;
        SelectFirstRoot();
        UpdateSelectionState();
        status.Text = "Select a top-level item or expand it to handle nested items individually. " +
            "Reconnecting a folder also reconnects its hierarchy.";
    }

    private void SelectFirstRoot()
    {
        if (roots.Count == 0)
        {
            return;
        }

        tree.UpdateLayout();
        if (tree.ItemContainerGenerator.ContainerFromItem(roots[0]) is TreeViewItem firstContainer)
        {
            firstContainer.IsSelected = true;
        }
    }

    private void UpdateSelectionState()
    {
        var selected = SelectedNode;
        deepestAvailableFolder = selected is null ? null : NativePaths.FindDeepestExistingFolder(selected.Item.Path);

        openContainingButton.IsEnabled = deepestAvailableFolder is not null;
        openContainingButton.ToolTip = deepestAvailableFolder is not null
            ? $"Open deepest available folder in a new window: {deepestAvailableFolder}"
            : "No existing containing folder is available for the selected item";
        searchButton.IsEnabled = selected is { Item.IsFile: false };
        setPathButton.IsEnabled = selected is not null;
        forgetSelectedButton.IsEnabled = selected is not null;
        forgetAllButton.IsEnabled = roots.Count > 0;
    }

    private async Task Run(Func<Task> action)
    {
        tools.IsEnabled = false;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error) when (error is System.IO.IOException or System.Data.Common.DbException or
            ArgumentException or UnauthorizedAccessException)
        {
            if (!closed)
            {
                status.Text = error.Message;
            }
        }
        finally
        {
            if (!closed)
            {
                tools.IsEnabled = true;
                UpdateSelectionState();
            }
        }
    }
}
