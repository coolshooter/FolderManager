using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace FolderManager.Wpf;

/// <summary>
/// Creates shared WPF command controls and compact pop-up menus.
/// </summary>
internal static class Ui
{
    /// <summary>
    /// Finds a named theme brush.
    /// </summary>
    internal static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    /// <summary>
    /// Creates a button using the named style and an accessible tooltip.
    /// </summary>
    internal static Button Button(object content, string description, string? style = null)
    {
        var button = new Button { Content = content, ToolTip = description };
        AutomationProperties.SetName(button, description);
        if (style is not null)
        {
            button.Style = (Style)Application.Current.FindResource(style);
        }

        return button;
    }

    /// <summary>
    /// Creates an icon with optional trailing text.
    /// </summary>
    internal static FrameworkElement Label(string symbol, string? text = null, double size = 18, bool trim = false)
    {
        bool isLink = symbol is "FolderLink" or "CategoryLink" or "FileLink";
        var glyph = new Glyph
        {
            Symbol = symbol, Width = isLink ? Math.Ceiling(size * 1.6) : size, Height = size,
            ClipToBounds = isLink
        };
        if (text is null)
        {
            return glyph;
        }

        var panel = new DockPanel();
        panel.Children.Add(glyph);
        panel.Children.Add(new TextBlock
        {
            Text = text, Margin = new(isLink ? 8 : 6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None
        });
        return panel;
    }

    /// <summary>
    /// Creates a menu item that executes the supplied action.
    /// </summary>
    internal static MenuItem Entry(string label, Action run, string? shortcut = null, bool enabled = true)
    {
        var item = new MenuItem { Header = label, InputGestureText = shortcut ?? "", IsEnabled = enabled };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>
    /// Displays a menu under its anchor or at the current pointer position.
    /// </summary>
    internal static void Menu(FrameworkElement anchor, IReadOnlyList<MenuItem> entries, bool atPointer = false)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = anchor, Placement = atPointer ? PlacementMode.MousePoint : PlacementMode.Bottom,
            ItemsSource = entries, MinWidth = 160
        };
        menu.IsOpen = true;
    }

    /// <summary>
    /// Finds the first visual descendant of the requested type.
    /// </summary>
    internal static T? Descendant<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T found)
            {
                return found;
            }

            if (Descendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
