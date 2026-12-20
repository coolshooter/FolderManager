using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Provides an editable text window and a read-only paged viewport for large logs.
/// </summary>
public partial class EditorWindow : Window
{
    private readonly string path;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private readonly DispatcherTimer seek = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly SemaphoreSlim syntaxGate = new(1);
    private readonly CSharpColoring classifier = new();
    private TextDocument? document;
    private SyntaxLayer? syntax;
    private string baseline = "";
    private bool loading = true;
    private bool saving;
    private long page;
    private long requestedPage;
    private int request;
    private int visualVersion;
    private string? countedText;
    private IReadOnlyDictionary<SyntaxStyle, string> colors;
    private readonly Action<IReadOnlyDictionary<SyntaxStyle, string>>? saveColors;

    /// <summary>
    /// Opens an editor for the specified filesystem text document.
    /// </summary>
    public EditorWindow(Window owner, string path, IReadOnlyDictionary<SyntaxStyle, string>? colors = null,
        Action<IReadOnlyDictionary<SyntaxStyle, string>>? saveColors = null)
    {
        this.path = path;
        this.colors = colors ?? AppSettings.DefaultSyntaxColors();
        this.saveColors = saveColors;
        InitializeComponent();
        Owner = owner;
        Heading.Text = Path.GetFileName(path);
        FilePath.Text = path;
        FilePath.ToolTip = path;
        Title = $"{Heading.Text} — Text Editor";
        Loaded += async (_, _) => await Handle(Load);
        refresh.Tick += async (_, _) => { refresh.Stop(); await Handle(UpdateDetails); };
        seek.Tick += async (_, _) => { seek.Stop(); await Handle(() => ReadPage((long)Pages.Value)); };
    }

    /// <summary>
    /// Confirms discarding unsaved changes, and cancels pending read and coloring requests.
    /// </summary>
    protected override void OnClosing(CancelEventArgs args)
    {
        if (saving || (!loading && document?.IsPaged == false && Editor.Text != baseline && MessageBox.Show(this,
            "Discard unsaved changes?", "Text Editor", MessageBoxButton.YesNo, MessageBoxImage.Warning,
            MessageBoxResult.No) != MessageBoxResult.Yes))
        {
            args.Cancel = true;
            return;
        }

        refresh.Stop();
        seek.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        base.OnClosing(args);
    }

    private async Task Load()
    {
        var token = lifetime.Token;
        document = await Task.Run(() => TextDocument.OpenAsync(path, token), token);
        token.ThrowIfCancellationRequested();
        if (document.IsPaged)
        {
            Pages.Maximum = document.PageCount - 1;
            PageBar.Visibility = Visibility.Visible;
            await ReadPage(0);
        }
        else
        {
            var opened = document;
            baseline = await Task.Run(() => opened.ReadEditableAsync(token), token);
            token.ThrowIfCancellationRequested();
            Editor.Text = baseline;
            Editor.IsReadOnly = false;
            SaveButton.IsEnabled = true;
            loading = false;
            EditorStatus.Text = "Ready";
            if (Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase))
            {
                Highlight.Visibility = Palette.Visibility = Visibility.Visible;
                Highlight.IsChecked = true;
                syntax = new(Editor) { IsHitTestVisible = false, Palette = BrushesFor(colors) };
                AdornerLayer.GetAdornerLayer(Editor).Add(syntax);
            }
        }

        Editor.Focus();
        UpdatePosition();
        ScheduleDetails();
    }

    private async Task ReadPage(long target, bool toEnd = false)
    {
        if (document?.IsPaged != true)
        {
            return;
        }

        long clamped = Math.Clamp(target, 0, document.PageCount - 1);
        if (!loading && clamped == requestedPage)
        {
            return;
        }

        int version = ++request;
        requestedPage = clamped;
        var token = lifetime.Token;
        string text = await Task.Run(() => document.ReadPageAsync(clamped, token), token);
        token.ThrowIfCancellationRequested();
        if (version != request)
        {
            return;
        }

        page = clamped;
        Editor.Text = text;
        Editor.CaretIndex = toEnd ? text.Length : 0;
        Editor.UpdateLayout();
        if (toEnd) Editor.ScrollToEnd(); else Editor.ScrollToHome();
        loading = false;
        Pages.Value = page;
        Previous.IsEnabled = page > 0;
        Next.IsEnabled = page + 1 < document.PageCount;
        EditorStatus.Text = $"Page {page + 1:N0} of {document.PageCount:N0} · Large-file mode: read-only; " +
            "editing, total word count, and syntax colors unavailable.";
        UpdatePosition();
    }

    private async Task Save()
    {
        if (loading || saving || document?.IsPaged != false)
        {
            return;
        }

        saving = true;
        SaveButton.IsEnabled = false;
        var text = Editor.Text;
        try
        {
            await document.SaveAsync(text, lifetime.Token);
            baseline = text;
            EditorStatus.Text = Editor.Text == text ? "Saved" : "Unsaved changes";
        }
        finally
        {
            saving = false;
            SaveButton.IsEnabled = true;
        }
    }

    private void EditorChanged(object sender, TextChangedEventArgs args)
    {
        if (!loading && document?.IsPaged == false)
        {
            EditorStatus.Text = Editor.Text == baseline ? "Ready" : "Unsaved changes";
            syntax?.Show([]);
            ScheduleDetails();
        }
    }

    private void UpdatePosition()
    {
        int index = Editor.CaretIndex;
        int line = Editor.GetLineIndexFromCharacterIndex(index);
        int start = line < 0 ? 0 : Editor.GetCharacterIndexFromLineIndex(line);
        Position.Text = $"{(document?.IsPaged == true ? "Page line" : "Ln")} {line + 1}, Col {index - start + 1}";
    }

    private void ScheduleDetails()
    {
        if (loading || document?.IsPaged != false) return;
        visualVersion++;
        refresh.Stop();
        refresh.Start();
    }

    private async Task UpdateDetails()
    {
        var token = lifetime.Token;
        int version = visualVersion;
        string text = Editor.Text;
        bool colored = syntax is not null && Highlight.IsChecked == true;
        int first = Editor.GetFirstVisibleLineIndex();
        int last = Editor.GetLastVisibleLineIndex();
        int topLeft = Editor.GetCharacterIndexFromPoint(new Point(Editor.Padding.Left, Editor.Padding.Top), true);
        int bottomRight = Editor.GetCharacterIndexFromPoint(new Point(Editor.ActualWidth - 12,
            Editor.ActualHeight - Editor.Padding.Bottom), true);
        // Bound the coloring work for giant unwrapped lines while retaining the parser's full context.
        int from = first < 0 ? 0 : Math.Max(0, Math.Min(topLeft, Editor.GetCharacterIndexFromLineIndex(first) +
            (Editor.TextWrapping == TextWrapping.NoWrap ? Math.Max(0, topLeft - Editor.GetCharacterIndexFromLineIndex(first)) : 0)));
        int to = last < 0 ? 0 : Math.Min(text.Length, Math.Max(from + 1, bottomRight + 1));
        if (Editor.TextWrapping != TextWrapping.NoWrap && last >= 0)
        {
            to = Math.Min(text.Length, Editor.GetCharacterIndexFromLineIndex(last) + Editor.GetLineLength(last));
        }

        if (!ReferenceEquals(countedText, text))
        {
            int words = await Task.Run(() => TextDocument.CountWords(text), token);
            if (!ReferenceEquals(text, Editor.Text)) return;
            countedText = text;
            Words.Text = $"{words:N0} words";
        }

        if (!colored || to <= from) return;
        await syntaxGate.WaitAsync(token);
        try
        {
            if (version != visualVersion) return;
            var runs = await Task.Run(() => classifier.Classify(text, from, to, token), token);
            if (version == visualVersion && !token.IsCancellationRequested) syntax?.Show(runs);
        }
        finally
        {
            syntaxGate.Release();
        }
    }

    private void WrapChanged(object sender, RoutedEventArgs args)
    {
        Editor.TextWrapping = Wrap.IsChecked == true ? TextWrapping.Wrap : TextWrapping.NoWrap;
        Editor.HorizontalScrollBarVisibility = Wrap.IsChecked == true ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ScheduleDetails();
    }

    private void HighlightChanged(object sender, RoutedEventArgs args)
    {
        syntax?.Show([]);
        ScheduleDetails();
    }

    private void PaletteClicked(object sender, RoutedEventArgs args)
    {
        var fields = new Dictionary<SyntaxStyle, ColorPickerButton>();
        var dialog = new PromptWindow(this, "C# syntax colors", "Save", () =>
        {
            var next = fields.ToDictionary(pair => pair.Key, pair => pair.Value.Hex);
            saveColors?.Invoke(next);
            colors = next;
            if (syntax is not null) syntax.Palette = BrushesFor(colors);
        });
        foreach (var (style, color) in colors)
        {
            fields.Add(style, dialog.ColorField(style.ToString(), color));
        }

        if (dialog.ShowDialog() == true) ScheduleDetails();
    }

    private static IReadOnlyDictionary<SyntaxStyle, Brush> BrushesFor(IReadOnlyDictionary<SyntaxStyle, string> palette) =>
        palette.ToDictionary(pair => pair.Key, pair => (Brush)new SolidColorBrush((Color)ColorConverter.ConvertFromString(pair.Value)));

    private async void SaveClicked(object sender, RoutedEventArgs args) => await Handle(Save);
    private async void NextClicked(object sender, RoutedEventArgs args) => await Handle(() => ReadPage(requestedPage + 1));
    private async void PreviousClicked(object sender, RoutedEventArgs args) => await Handle(() => ReadPage(requestedPage - 1, true));
    private void EditorResized(object sender, SizeChangedEventArgs args) => ScheduleDetails();
    private void OnScroll(object sender, ScrollChangedEventArgs args)
    {
        if (args.VerticalChange != 0 || args.HorizontalChange != 0)
        {
            syntax?.Show([]);
            ScheduleDetails();
        }
    }
    private void SelectionChanged(object sender, RoutedEventArgs args) { UpdatePosition(); syntax?.InvalidateVisual(); }

    private void PageChanged(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (!loading && (long)args.NewValue != page)
        {
            seek.Stop();
            seek.Start();
        }
    }

    private async void JumpClicked(object sender, RoutedEventArgs args)
    {
        var value = PromptWindow.Ask(this, "Go to page", $"Page number (1–{document!.PageCount:N0})", (page + 1).ToString(),
            "Pages are byte ranges; an especially long line can span pages.", "Go", text =>
            long.TryParse(text, out var number) && number >= 1 && number <= document.PageCount ? text :
                throw new ArgumentException("Enter a page within the document."));
        if (value is not null) await Handle(() => ReadPage(long.Parse(value) - 1));
    }

    private async void PageWheel(object sender, MouseWheelEventArgs args)
    {
        if (document?.IsPaged != true || Ui.Descendant<ScrollViewer>(Editor) is not { } scroller) return;
        if (args.Delta < 0 && scroller.VerticalOffset >= scroller.ScrollableHeight && page + 1 < document.PageCount)
        {
            args.Handled = true;
            await Handle(() => ReadPage(page + 1));
        }
        else if (args.Delta > 0 && scroller.VerticalOffset <= 0 && page > 0)
        {
            args.Handled = true;
            await Handle(() => ReadPage(page - 1, true));
        }
    }

    private async void EditorKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            args.Handled = true;
            await Handle(Save);
        }
        else if (args.Key == Key.Escape)
        {
            args.Handled = true;
            Close();
        }
        else if (document?.IsPaged == true && Keyboard.Modifiers == ModifierKeys.Control &&
            args.Key is Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            args.Handled = true;
            await Handle(() => args.Key switch
            {
                Key.Home => ReadPage(0), Key.End => ReadPage(document.PageCount - 1, true),
                Key.PageUp => ReadPage(requestedPage - 1, true), _ => ReadPage(requestedPage + 1)
            });
        }
    }

    private async Task Handle(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or NotSupportedException)
        {
            EditorStatus.Text = error.Message;
        }
    }
}
