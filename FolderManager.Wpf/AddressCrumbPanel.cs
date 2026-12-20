using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace FolderManager.Wpf;

/// <summary>
/// Packs a trailing run of breadcrumb buttons into the space available in an address bar.
/// </summary>
internal sealed class AddressCrumbPanel : Panel
{
    private const double ArrowWidth = 16;

    private readonly Canvas viewport = new() { ClipToBounds = true };
    private readonly Button earlier = CreateArrow("‹", "Show earlier path items");
    private readonly Button later = CreateArrow("›", "Show later path items");
    private int? browseStart;
    private double? browseOffset;
    private int firstVisibleIndex;
    private int endVisibleIndex;
    private double offset;
    private double maxOffset;
    private double viewportWidth;
    private double arrowWidth;

    /// <summary>
    /// Creates the breadcrumb viewport and its overflow controls.
    /// </summary>
    public AddressCrumbPanel()
    {
        earlier.Click += (_, _) => BrowseEarlier();
        later.Click += (_, _) => BrowseLater();
        Children.Add(earlier);
        Children.Add(viewport);
        Children.Add(later);
    }

    /// <summary>
    /// Holds the breadcrumb buttons in path order, separate from the overflow controls.
    /// </summary>
    internal UIElementCollection Breadcrumbs => viewport.Children;

    /// <summary>
    /// Restores the default view of the destination and its nearest ancestors.
    /// </summary>
    internal void ResetBrowsePosition()
    {
        browseStart = null;
        browseOffset = null;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        viewport.Measure(availableSize);
        var naturalWidths = new double[Breadcrumbs.Count];
        for (int index = 0; index < naturalWidths.Length; index++)
        {
            naturalWidths[index] = Breadcrumbs[index].DesiredSize.Width;
        }

        var (suffixStart, trailWidth) = FitTrail(naturalWidths, availableSize.Width);
        bool overflows = suffixStart > 0 || trailWidth > availableSize.Width;
        arrowWidth = overflows ? Math.Min(ArrowWidth, availableSize.Width / 2) : 0;
        viewportWidth = availableSize.Width - 2 * arrowWidth;
        endVisibleIndex = naturalWidths.Length;

        if (overflows)
        {
            (suffixStart, trailWidth) = FitTrail(naturalWidths, viewportWidth);
            if (browseStart is int start)
            {
                suffixStart = Math.Min(start, suffixStart);
                endVisibleIndex = suffixStart + 1;
                trailWidth = naturalWidths[suffixStart];
                while (endVisibleIndex < naturalWidths.Length &&
                       trailWidth + naturalWidths[endVisibleIndex] <= viewportWidth)
                {
                    trailWidth += naturalWidths[endVisibleIndex++];
                }
            }
        }
        else
        {
            browseStart = null;
            browseOffset = null;
        }

        firstVisibleIndex = suffixStart;
        maxOffset = Math.Max(0, trailWidth - viewportWidth);
        offset = Math.Min(browseOffset ?? maxOffset, maxOffset);
        earlier.Visibility = later.Visibility = overflows ? Visibility.Visible : Visibility.Collapsed;

        // Keep the chevrons clickable at the ends so clicks do not open the address editor.
        earlier.Measure(new Size(arrowWidth, availableSize.Height));
        later.Measure(new Size(arrowWidth, availableSize.Height));

        double desiredHeight = 0;
        for (int index = 0; index < naturalWidths.Length; index++)
        {
            var crumb = Breadcrumbs[index];
            bool visible = index >= firstVisibleIndex && index < endVisibleIndex;

            // Hidden items keep their natural widths for browsing and resizing.
            crumb.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            if (visible)
            {
                desiredHeight = Math.Max(desiredHeight, crumb.DesiredSize.Height);
            }
        }

        desiredHeight = Math.Max(desiredHeight, earlier.DesiredSize.Height);
        return new Size(2 * arrowWidth + Math.Min(trailWidth, viewportWidth), desiredHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = -offset;
        for (int index = firstVisibleIndex; index < endVisibleIndex; index++)
        {
            var crumb = Breadcrumbs[index];
            Canvas.SetLeft(crumb, left);
            left += crumb.DesiredSize.Width;
        }

        double width = Math.Max(0, finalSize.Width - 2 * arrowWidth);
        earlier.Arrange(new Rect(0, 0, arrowWidth, finalSize.Height));
        viewport.Arrange(new Rect(arrowWidth, 0, width, finalSize.Height));
        later.Arrange(new Rect(arrowWidth + width, 0, arrowWidth, finalSize.Height));
        return finalSize;
    }

    private void BrowseEarlier()
    {
        if (firstVisibleIndex > 0)
        {
            browseStart = firstVisibleIndex - 1;
            browseOffset = null;
        }
        else if (offset > 0)
        {
            browseStart = firstVisibleIndex;
            browseOffset = Math.Max(0, offset - Math.Max(1, viewportWidth));
        }
        else
        {
            return;
        }

        InvalidateMeasure();
    }

    private void BrowseLater()
    {
        if (offset < maxOffset)
        {
            browseStart = firstVisibleIndex;
            browseOffset = Math.Min(maxOffset, offset + Math.Max(1, viewportWidth));
        }
        else if (endVisibleIndex < Breadcrumbs.Count)
        {
            browseStart = firstVisibleIndex + 1;
            browseOffset = 0;
        }
        else
        {
            return;
        }

        InvalidateMeasure();
    }

    private static Button CreateArrow(string glyph, string description)
    {
        var button = new Button
        {
            Content = glyph,
            ToolTip = description,
            Height = 24,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        button.SetResourceReference(Control.BorderBrushProperty, "AddressChevronBorder");
        AutomationProperties.SetName(button, description);
        return button;
    }

    /// <summary>
    /// Keeps the longest suffix that fits, always including the current crumb when the trail is nonempty.
    /// Visible crumbs keep their natural widths, even when the destination alone exceeds the available width.
    /// </summary>
    /// <param name="naturalWidths">Measured button widths in trail order, including separators and padding.</param>
    /// <param name="availableWidth">The width available for the trail, in device-independent pixels.</param>
    internal static (int FirstVisibleIndex, double VisibleTrailWidth) FitTrail(
        ReadOnlySpan<double> naturalWidths, double availableWidth)
    {
        if (naturalWidths.IsEmpty)
        {
            return (0, 0);
        }

        int firstVisibleIndex = naturalWidths.Length - 1;
        double visibleTrailWidth = naturalWidths[firstVisibleIndex];
        while (firstVisibleIndex > 0)
        {
            double ancestorWidth = naturalWidths[firstVisibleIndex - 1];
            if (visibleTrailWidth + ancestorWidth > availableWidth)
            {
                break;
            }

            visibleTrailWidth += ancestorWidth;
            firstVisibleIndex--;
        }

        return (firstVisibleIndex, visibleTrailWidth);
    }
}
