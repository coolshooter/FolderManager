using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace FolderManager.Wpf;

/// <summary>
/// Renders single-line text that trims from the start with a leading <c>...</c> when space is limited,
/// keeping the trailing portion visible.
/// </summary>
public sealed class StartTrimmedText : FrameworkElement
{
    private const string Ellipsis = "...";

    /// <summary>
    /// Identifies the <see cref="Text"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(StartTrimmedText),
        new FrameworkPropertyMetadata("",
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Identifies the <see cref="Foreground"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(StartTrimmedText),
            new FrameworkPropertyMetadata(Brushes.Black,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Identifies the <see cref="FontSize"/> dependency property.
    /// </summary>
    public static readonly DependencyProperty FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner(typeof(StartTrimmedText),
            new FrameworkPropertyMetadata(12d,
                FrameworkPropertyMetadataOptions.Inherits |
                FrameworkPropertyMetadataOptions.AffectsMeasure |
                FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>
    /// Gets or sets the full text to display or start-trim when the available width is narrower.
    /// </summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>
    /// Gets or sets the brush used to paint the text.
    /// </summary>
    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>
    /// Gets or sets the font size in device-independent pixels.
    /// </summary>
    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    /// <summary>
    /// Trims leading characters and prefixes <c>...</c> until the trailing portion fits within
    /// <paramref name="availableWidth"/>.
    /// </summary>
    /// <param name="text">The full text to fit.</param>
    /// <param name="availableWidth">The maximum allowed width in device-independent pixels.</param>
    /// <param name="measureWidth">Measures the rendered width of a candidate string.</param>
    internal static string TruncateFromStart(string text, double availableWidth,
        Func<string, double> measureWidth)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measureWidth);

        if (text.Length == 0 || availableWidth <= 0 || double.IsNaN(availableWidth))
        {
            return "";
        }

        if (double.IsPositiveInfinity(availableWidth) || measureWidth(text) <= availableWidth)
        {
            return text;
        }

        if (measureWidth(Ellipsis) > availableWidth)
        {
            return "";
        }

        int low = 1;
        int high = text.Length;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            string candidate = Ellipsis + text[mid..];
            if (measureWidth(candidate) <= availableWidth)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }

        return low < text.Length ? Ellipsis + text[low..] : Ellipsis;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // The Name cell stretches this label. Requesting text width here lets WPF arrange the label
        // wider than its slot and clip it, so rendering never sees the width at which it should trim.
        return new Size(0, Text is { Length: > 0 } text ? Math.Ceiling(Format(text).Height) : 0);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        string visibleText = TruncateFromStart(Text ?? "", RenderSize.Width, MeasureTextWidth);
        if (visibleText.Length == 0)
        {
            return;
        }

        var formatted = Format(visibleText);
        double top = Math.Max(0, (ActualHeight - formatted.Height) / 2);
        drawingContext.DrawText(formatted, new Point(0, top));
    }

    private double MeasureTextWidth(string value) => Format(value).Width;

    private FormattedText Format(string value)
    {
        var typeface = new Typeface(
            TextElement.GetFontFamily(this),
            TextElement.GetFontStyle(this),
            TextElement.GetFontWeight(this),
            TextElement.GetFontStretch(this));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        return new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection, typeface, FontSize,
            Foreground, dpi);
    }
}
