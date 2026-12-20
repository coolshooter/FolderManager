using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Paints only visible C# spans over an ordinary, unformatted WPF text buffer.
/// </summary>
internal sealed class SyntaxLayer(TextBox editor) : Adorner(editor)
{
    private IReadOnlyList<SyntaxRun> runs = [];
    private static readonly Typeface Font = new("Consolas");

    /// <summary>
    /// Replaces the visible token spans and requests a new paint.
    /// </summary>
    internal void Show(IReadOnlyList<SyntaxRun> tokens)
    {
        runs = tokens;
        InvalidateVisual();
    }

    internal IReadOnlyDictionary<SyntaxStyle, Brush> Palette { get; set; } = new Dictionary<SyntaxStyle, Brush>();

    /// <summary>
    /// Draws colored text at the text box's character positions, preserving selection and caret display.
    /// </summary>
    protected override void OnRender(DrawingContext drawing)
    {
        if (runs.Count == 0 || Ui.Descendant<ScrollContentPresenter>(editor) is not { } viewport)
        {
            return;
        }

        var top = viewport.TranslatePoint(new Point(0, 0), editor);
        drawing.PushClip(new RectangleGeometry(new Rect(top, viewport.RenderSize)));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        string text = editor.Text;
        int firstLine = editor.GetFirstVisibleLineIndex();
        int lastLine = editor.GetLastVisibleLineIndex();
        int selectionStart = editor.SelectionStart;
        int selectionEnd = selectionStart + editor.SelectionLength;
        var lines = new List<(int Start, int End, Point Origin, double Advance, double Height)>();
        for (int line = Math.Max(0, firstLine); line <= lastLine; line++)
        {
            int start = editor.GetCharacterIndexFromLineIndex(line);
            int end = start + editor.GetLineLength(line);
            var origin = editor.GetRectFromCharacterIndex(start);
            double advance = 0;
            if (!origin.IsEmpty && end > start + 1 && IsAscii(start, end))
            {
                double step = editor.GetRectFromCharacterIndex(start + 1).X - origin.X;
                if (step > 0 && double.IsFinite(step)) advance = step;
            }

            if (editor.TextWrapping == TextWrapping.NoWrap)
            {
                double y = origin.Y + editor.FontSize / 2;
                int visibleStart = editor.GetCharacterIndexFromPoint(new Point(top.X, y), true);
                int visibleEnd = editor.GetCharacterIndexFromPoint(new Point(top.X + viewport.ActualWidth, y), true);
                if (visibleStart > start && visibleStart < end)
                {
                    if (advance > 0) origin.X += (visibleStart - start) * advance;
                    start = visibleStart;
                }

                if (visibleEnd >= start && visibleEnd < end) end = visibleEnd + 1;
            }

            lines.Add((start, end, origin.TopLeft, advance, origin.Height));
        }

        foreach (var run in runs)
        {
            if (!Palette.TryGetValue(run.Style, out var color))
            {
                continue;
            }

            foreach (var (lineStart, lineEnd, origin, advance, height) in lines)
            {
                int start = Math.Max(run.Start, lineStart);
                int end = Math.Min(Math.Min(text.Length, run.Start + run.Length), lineEnd);
                if (selectionStart != selectionEnd && start < selectionEnd && end > selectionStart)
                {
                    Paint(start, Math.Min(end, selectionStart));
                    Paint(Math.Max(start, selectionEnd), end);
                }
                else
                {
                    Paint(start, end);
                }

                void Paint(int start, int end)
                {
                    while (start < end)
                    {
                        while (start < end && char.IsWhiteSpace(text[start])) start++;
                        if (start == end) return;

                        int split = start;
                        while (split < end && text[split] is not ('\t' or '\r' or '\n')) split++;
                        if (advance > 0)
                        {
                            Draw(origin.X + (start - lineStart) * advance, origin.Y, (split - start) * advance, height);
                        }
                        else
                        {
                            var rect = editor.GetRectFromCharacterIndex(start);
                            var trailing = editor.GetRectFromCharacterIndex(split - 1, trailingEdge: true);
                            if (!rect.IsEmpty && trailing.X > rect.X && rect.Y == trailing.Y)
                            {
                                Draw(rect.X, rect.Y, trailing.X - rect.X, rect.Height);
                            }
                        }

                        start = split + 1;

                        void Draw(double x, double y, double width, double lineHeight)
                        {
                            var glyph = new FormattedText(text[start..split], CultureInfo.CurrentCulture,
                                FlowDirection.LeftToRight, Font, editor.FontSize, color, dpi);
                            drawing.DrawRectangle(Brushes.White, null, new Rect(x, y, width, lineHeight));
                            drawing.DrawText(glyph, new Point(x, y));
                        }
                    }
                }
            }
        }

        drawing.Pop();

        bool IsAscii(int start, int end)
        {
            for (int index = start; index < end && text[index] is not ('\r' or '\n'); index++)
            {
                if (text[index] is < ' ' or > '~') return false;
            }

            return true;
        }
    }
}
