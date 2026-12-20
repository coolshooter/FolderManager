using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private void BuildCommands()
    {
        Add(NavigationTools, "Back", null, "Back (Alt+Left)");
        Add(NavigationTools, "Forward", null, "Forward (Alt+Right)");
        Add(NavigationTools, "Home", null, "Home (Alt+Home)");
        Add(FileTools, "New", "New  ▾", "New folder, category, file or link", "PrimaryButton");
        Add(FileTools, "Rename", "Rename", "Rename (F2)");
        Add(FileTools, "Copy", "Copy to",
            "Copy to the other pane (F5)\nCopy to clipboard (Ctrl+C or Ctrl+Insert)");
        Add(FileTools, "Move", "Move to", "Move to the other pane (F6)\nCut to clipboard (Ctrl+X)");
        Add(FileTools, "Delete", null, "Delete (Del)");
        var layout = new StackPanel { Orientation = Orientation.Horizontal };
        LayoutTools.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(241, 244, 249)), BorderBrush = Ui.Brush("Line"),
            BorderThickness = new(1), CornerRadius = new(8), Padding = new(2), Margin = new(0, 0, 6, 0), Child = layout
        });
        Add(layout, "Single", null, "Single pane").Height = 27;
        Add(layout, "Dual", null, "Dual panes").Height = 27;
        Add(LayoutTools, "Relations", "Relations", "Show or hide relationships", "OutlineButton");
        KeyButton("Rename", "F2", "Rename");
        KeyButton("EditText", "F4", "Edit Text");
        KeyButton("NewFile", "Shift+F4", "New File");
        KeyButton("Copy", "F5", "Copy");
        KeyButton("Move", "F6", "Move");
        KeyButton("NewFolder", "F7", "New Folder");
        KeyButton("Switch", "F9", "Switch Panes");
    }

    private Button Add(Panel area, string command, string? text, string tooltip, string? style = null)
    {
        var button = MakeButton(command, Ui.Label(command, text), tooltip, style);
        button.Margin = new(1, 0, 1, 0);
        button.FontWeight = FontWeights.SemiBold;
        button.Padding = text is null ? new(5, 0, 5, 0) : new(8, 0, 8, 0);
        if (text is null)
        {
            button.Width = 32;
        }

        area.Children.Add(button);
        return button;
    }

    private void KeyButton(string command, string key, string label)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new Border
        {
            Style = (Style)FindResource("KeyBadge"), Child = new TextBlock { Text = key }, Margin = new(0, 0, 4, 0)
        });
        panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        var button = MakeButton(command, panel, $"{label} ({key})", "OutlineButton");
        button.Height = 26;
        button.FontSize = 11;
        button.Padding = new(2, 0, 2, 0);
        button.Margin = new(2, 0, 2, 0);
        FunctionKeys.Children.Add(button);
    }

    private Button MakeButton(string command, object content, string tooltip, string? style)
    {
        var button = Ui.Button(content, tooltip, style);
        button.Tag = command;
        button.Click += CommandClick;
        button.IsEnabled = false;
        if (!buttons.TryGetValue(command, out var group))
        {
            group = [];
            buttons.Add(command, group);
        }

        group.Add(button);
        return button;
    }

    private void UpdateChrome()
    {
        if (!ready)
        {
            return;
        }

        foreach (var (command, controls) in buttons)
        {
            foreach (var control in controls)
            {
                control.IsEnabled = CanRun(command);
                if (command is "Single" or "Dual" or "Relations")
                {
                    bool selected = command switch
                    {
                        "Single" => !settings.DualPane, "Dual" => settings.DualPane, _ => relations is not null
                    };
                    control.Background = selected ? Ui.Brush("AccentLight") :
                        command == "Relations" ? Brushes.White : Brushes.Transparent;
                    control.Foreground = Ui.Brush(selected ? "Accent" : "Ink");
                }
            }
        }

        foreach (var (button, address) in placeButtons)
        {
            bool selected = active.Location.Address.Equals(address, StringComparison.OrdinalIgnoreCase);
            button.Background = selected ? Ui.Brush("AccentLight") : Brushes.Transparent;
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }

        left.View.SetActive(active == left);
        right.View.SetActive(active == right);
        left.View.SetUpAvailability(CanGoUp(left, containing: false), CanGoUp(left, containing: true));
        right.View.SetUpAvailability(CanGoUp(right, containing: false), CanGoUp(right, containing: true));
        left.View.SetHistoryAvailability(left != relations, CanStepHistory(left, -1), CanStepHistory(left, 1));
        right.View.SetHistoryAvailability(right != relations, CanStepHistory(right, -1), CanStepHistory(right, 1));
        bool showMatchLocation = settings.DualPane && relations is null;
        left.View.SetMatchLocationAvailability(showMatchLocation, CanMatchLocation(left, right));
        right.View.SetMatchLocationAvailability(showMatchLocation, CanMatchLocation(right, left));
    }

    private bool CanRun(string command)
    {
        if (!ready || busy)
        {
            return false;
        }

        var selection = active.View.Selection;
        return command switch
        {
            "Back" => CanStepHistory(active, -1),
            "Forward" => CanStepHistory(active, 1),
            "Up" => CanGoUp(active, containing: false),
            "Parent" => CanGoUp(active, containing: true),
            "Address" => active.View.HasExpandedAddressBar,
            "Rename" => active != relations && !active.Navigating && selection.Count == 1,
            "Delete" => active != relations && !active.Navigating && selection.Count > 0,
            "Copy" or "Move" => CanTransferBetween(active, Other) && selection.Count > 0,
            "ClipboardCopy" or "ClipboardCut" => active != relations && !active.Navigating && selection.Count > 0,
            "ClipboardPaste" => active != relations && !active.Navigating,
            "Switch" => settings.DualPane && relations is null,
            "EditText" => active != relations && !active.Navigating && selection.Count == 1 &&
                selection[0].IsFile && !selection[0].Missing,
            "NewFolder" or "NewFile" => !active.Location.IsHome,
            _ => true
        };
    }

    private bool CanTransferBetween(PaneState source, PaneState destination) =>
        ready && !busy && settings.DualPane && relations is null &&
        source != destination && !source.Navigating && !destination.Navigating;

    private bool CanMatchLocation(PaneState pane, PaneState opposite) =>
        ready && !busy && settings.DualPane && relations is null && !pane.Navigating && !opposite.Navigating &&
        !pane.Location.SameAs(opposite.Location);

    private async void CommandClick(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: string command } anchor)
        {
            await Run(() => ExecuteCommand(command, anchor));
        }
    }

    private async void OnKeyDown(object sender, KeyEventArgs args)
    {
        if (active.View.IsEditingName && Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        string? command = (key, Keyboard.Modifiers) switch
        {
            (Key.Left, ModifierKeys.Alt) => "Back",
            (Key.Right, ModifierKeys.Alt) => "Forward",
            (Key.Up, ModifierKeys.Alt) => "Up",
            (Key.Up, ModifierKeys.Alt | ModifierKeys.Control) => "Parent",
            (Key.Home, ModifierKeys.Alt) => "Home",
            (Key.L, ModifierKeys.Control) => "Address",
            (Key.F2, ModifierKeys.None) => "Rename",
            (Key.F4, ModifierKeys.None) => "EditText",
            (Key.F4, ModifierKeys.Shift) => "NewFile",
            (Key.F5, ModifierKeys.None) => "Copy",
            (Key.F6, ModifierKeys.None) => "Move",
            (Key.F7, ModifierKeys.None) => "NewFolder",
            (Key.F9, ModifierKeys.None) => "Switch",
            (Key.C or Key.Insert, ModifierKeys.Control) when Keyboard.FocusedElement is not TextBox =>
                "ClipboardCopy",
            (Key.X, ModifierKeys.Control) when Keyboard.FocusedElement is not TextBox => "ClipboardCut",
            (Key.V, ModifierKeys.Control) or (Key.Insert, ModifierKeys.Shift)
                when Keyboard.FocusedElement is not TextBox => "ClipboardPaste",
            (Key.R, ModifierKeys.Control) => "Refresh",
            (Key.Delete, ModifierKeys.None) when Keyboard.FocusedElement is not TextBox => "Delete",
            _ => null
        };
        if (command is not null && CanRun(command))
        {
            args.Handled = true;
            await Run(() => ExecuteCommand(command, this));
        }
    }

    private async Task ExecuteCommand(string command, FrameworkElement anchor)
    {
        if (!CanRun(command))
        {
            return;
        }

        switch (command)
        {
            case "Back": await StepHistory(active, -1); break;
            case "Forward": await StepHistory(active, 1); break;
            case "Up": await GoUp(active, containing: false); break;
            case "Parent": await GoUp(active, containing: true); break;
            case "Home": await GoTo(active, HomeDestination); break;
            case "Address": if (active == relations) ToggleRelations(active); active.View.BeginAddress(); break;
            case "Switch": Activate(Other); active.View.FocusList(); break;
            case "Single":
            case "Dual":
                relations = null;
                settings.DualPane = command == "Dual";
                ApplyLayout();
                Render(left);
                Render(right);
                SaveState();
                active.View.FocusList();
                break;
            case "Relations": ToggleRelations(settings.DualPane ? Other : active); break;
            case "New": Ui.Menu(anchor, NewEntries()); break;
            case "NewFolder": await Create(ItemKind.Folder); break;
            case "NewFile": await Create(ItemKind.File); break;
            case "NewCategory": await Create(ItemKind.Category); break;
            case "Rename": await Rename(active.View.Selection[0]); break;
            case "Copy": await Transfer(move: false); break;
            case "Move": await Transfer(move: true); break;
            case "ClipboardCopy": StageSelection(move: false); break;
            case "ClipboardCut": StageSelection(move: true); break;
            case "ClipboardPaste": await PasteSelection(); break;
            case "Delete": await DeleteSelection(); break;
            case "EditText": await StartEditor(active.View.Selection[0]); break;
            case "Recovery": await ShowRecovery(); break;
            case "Settings": await ShowSettings(); break;
            case "Refresh": await ReloadAll(); await CheckSyncAsync(); break;
        }
    }

    private MenuItem[] NewEntries() =>
    [
        Ui.Entry("New Folder", () => Invoke("NewFolder"), "F7", CanRun("NewFolder")),
        Ui.Entry("New Category", () => Invoke("NewCategory")),
        Ui.Entry("New File", () => Invoke("NewFile"), "Shift+F4", CanRun("NewFile")),
        Ui.Entry("New Link from path…", async () => await Run(CreateLinkFromPath)),
        Ui.Entry("Link selection in the other pane…", async () => await Run(LinkSelection),
            enabled: CanRun("Copy") && active.View.Selection.Count == 1)
    ];

    private async void Invoke(string command) => await Run(() => ExecuteCommand(command, this));

    private void ToggleRelations(PaneState target)
    {
        if (relations == target)
        {
            relations = null;
        }
        else
        {
            if (settings.DualPane && target == active)
            {
                Activate(Other);
            }

            relations = target;
        }

        Render(left);
        Render(right);
        UpdateChrome();
    }
}
