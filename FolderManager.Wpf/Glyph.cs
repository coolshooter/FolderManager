using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Draws the application's vector icons and shell-associated file icons.
/// </summary>
public sealed class Glyph : Control
{
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol),
        typeof(string), typeof(Glyph),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ItemProperty = DependencyProperty.Register(nameof(Item),
        typeof(WorkspaceItem), typeof(Glyph),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemChanged));

    public static readonly DependencyProperty PreferVectorProperty = DependencyProperty.Register(
        nameof(PreferVector), typeof(bool), typeof(Glyph),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnItemChanged));

    private static readonly Dictionary<string, Geometry> Shapes = new Dictionary<string, string>
    {
        ["Back"] = "M12,5 L5,12 12,19 M5,12 H19",
        ["Forward"] = "M12,5 L19,12 12,19 M5,12 H19",
        ["Up"] = "M5,11 L12,4 19,11 M12,4 V20",
        ["Parent"] = "M4,10 L9,5 14,10 M9,5 V19 H20",
        ["Home"] = "M3,10 L12,3 21,10 V19 Q21,21 19,21 H5 Q3,21 3,19 Z M9,21 V14 H15 V21",
        ["Search"] = "M16.5,10.5 A6,6 0 1 1 4.5,10.5 A6,6 0 1 1 16.5,10.5 M15,15 L20,20",
        ["Settings"] = "M10,3 H14 L15,6 17,7 20,6 22,10 20,12 V14 L22,16 20,20 17,19 15,20 14,22 H10 L9,20 7,19 4,20 2,16 4,14 V12 L2,10 4,6 7,7 9,6 Z M15,12.5 A3,3 0 1 1 9,12.5 A3,3 0 1 1 15,12.5",
        ["New"] = "M12,5 V19 M5,12 H19",
        ["Rename"] = "M13,5 H5 Q3,5 3,7 V19 Q3,21 5,21 H17 Q19,21 19,19 V13 M10,14 L10.5,10 18,2.5 Q21,1 22,5.5 L14,14 Z",
        ["Copy"] = "M8,10 Q8,8 10,8 H18 Q20,8 20,10 V18 Q20,20 18,20 H10 Q8,20 8,18 Z M16,8 V6 Q16,4 14,4 H6 Q4,4 4,6 V14 Q4,16 6,16 H8",
        ["Move"] = "M20,14 V18 Q20,20 18,20 H6 Q4,20 4,18 V8 Q4,6 6,6 H10 L12,8 H14 M17,4 L21,8 17,12 M11,8 H21",
        ["Delete"] = "M4,6 H20 M9,6 V3 H15 V6 M18,6 L17,20 H7 L6,6 M10,10 V16 M14,10 V16",
        ["Single"] = "M5.5,5 H18.5 Q20.5,5 20.5,7 V17 Q20.5,19 18.5,19 H5.5 Q3.5,19 3.5,17 V7 Q3.5,5 5.5,5 Z",
        ["Dual"] = "M5.5,5 H18.5 Q20.5,5 20.5,7 V17 Q20.5,19 18.5,19 H5.5 Q3.5,19 3.5,17 V7 Q3.5,5 5.5,5 Z M12,5 V19",
        ["Relations"] = "M7.5,12 A2.5,2.5 0 1 1 2.5,12 A2.5,2.5 0 1 1 7.5,12 M20.5,5 A2.5,2.5 0 1 1 15.5,5 A2.5,2.5 0 1 1 20.5,5 M20.5,19 A2.5,2.5 0 1 1 15.5,19 A2.5,2.5 0 1 1 20.5,19 M7.3,11 L15.7,6 M7.3,13 L15.7,18",
        ["Chevron"] = "M9,6 L15,12 9,18",
        ["Down"] = "M6,9 L12,15 18,9",
        ["Expand"] = "M4,6 H20 M7,11 L12,17 17,11",
        ["Collapse"] = "M4,6 H20 M7,17 L12,11 17,17",
        ["Equal"] = "M5,9 H19 M5,15 H19",
        ["Projects"] = "M3,8 H21 V20 H3 Z M8,8 V4 H16 V8 M3,12 H21 M10,12 V14 H14 V12",
        ["Documents"] = "M7,3 H14 L19,8 V20 H5 V5 Q5,3 7,3 Z M14,3 V9 H19 M8,13 H16 M8,17 H14",
        ["Downloads"] = "M12,3 V15 M7,10 L12,15 17,10 M4,15 V20 H20 V15",
        ["Archive"] = "M3,4 H21 V9 H3 Z M5,9 V20 H19 V9 M10,13 H14",
        ["Drive"] = "M3,14 L6,5 H18 L21,14 V18 Q21,19 19,19 H5 Q3,19 3,17 Z M3,13 H21 M6,16 H7",
        ["More"] = "M5,12 H6 M11.5,12 H12.5 M18,12 H19",
        ["Sort"] = "M5,6 H18 M5,12 H14 M5,18 H10 M18,11 V20 M15,17 L18,20 21,17",
        ["Pin"] = "M15,3 L21,9 17,10 14,13 14.5,16.5 13.5,17.5 6.5,10.5 7.5,9.5 11,10 14,7 Z M10,14 L4,20",
        ["Spark"] = "M12,3 Q13,10 20,12 Q13,13 12,20 Q10,13 4,12 Q10,10 12,3 Z",
        ["Check"] = "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M8,12 L10.6,14.6 16,9",
        ["Info"] = "M21,12 A9,9 0 1 1 3,12 A9,9 0 1 1 21,12 M12,11 V16 M12,8 V8.1",
        ["BrandFolder"] = "M2.5,5.5 C2.5,3.8 3.8,2.5 5.5,2.5 H10.2 C11.1,2.5 11.9,2.9 12.4,3.6 L13.7,5.2 H22.5 C24.2,5.2 25.5,6.5 25.5,8.2 V19.5 C25.5,21.2 24.2,22.5 22.5,22.5 H5.5 C3.8,22.5 2.5,21.2 2.5,19.5 Z",
        ["CategoryDetail"] = "M8,12 H16 M8,15 H13",
        ["Folder"] = "M1.3 4.3Q1.3 1.3 4.3 1.3H15L19.3 5.6H33.7Q36.7 5.6 36.7 8.6" +
            "V25.7Q36.7 28.7 33.7 28.7H4.3Q1.3 28.7 1.3 25.7Z",
        ["HiddenFolderEye"] = "M9.5 17.5Q19 10.5 28.5 17.5Q19 24.5 9.5 17.5Z M11.5 23.5L26.5 11.5",
        ["File"] = "M1.3 4.3Q1.3 1.3 4.3 1.3H16L24.7 10V29.7Q24.7 32.7 21.7 32.7" +
            "H4.3Q1.3 32.7 1.3 29.7Z",
        ["FileDetail"] = "M16 1.3V10H24.7M7 18H19M7 23H16",
        ["LinkArrow"] = "M47 22L60.8 8.2M48.8 8.2H60.8V20.2"
    }.ToDictionary(pair => pair.Key, pair => Freeze(Geometry.Parse(pair.Value)));

    private static readonly Brush HiddenMarkerBrush = Brush("#C53B3B");
    private static readonly Pen HiddenMarkerPen = Stroke(HiddenMarkerBrush, 2.2);

    private static AppSettings palette = new();
    private CancellationTokenSource? iconRequest;
    private ImageSource? fileIcon;

    static Glyph()
    {
        // Local sizes would override the wider link slots in WPF data templates.
        WidthProperty.OverrideMetadata(typeof(Glyph), new FrameworkPropertyMetadata(18d));
        HeightProperty.OverrideMetadata(typeof(Glyph), new FrameworkPropertyMetadata(18d));
    }

    /// <summary>
    /// Creates an icon with a default size of 18 by 18.
    /// </summary>
    public Glyph()
    {
        Focusable = false;
        IsHitTestVisible = false;
        Loaded += (_, _) => UpdateFileIcon();
        Unloaded += (_, _) => ClearFileIcon();
    }

    public string Symbol { get => (string)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public WorkspaceItem? Item { get => (WorkspaceItem?)GetValue(ItemProperty); set => SetValue(ItemProperty, value); }

    /// <summary>
    /// When true, always draws the vector item icon instead of a shell file icon.
    /// </summary>
    public bool PreferVector
    {
        get => (bool)GetValue(PreferVectorProperty);
        set => SetValue(PreferVectorProperty, value);
    }

    private static void OnItemChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var glyph = (Glyph)sender;
        if (glyph.IsLoaded)
        {
            glyph.UpdateFileIcon();
        }
    }

    private async void UpdateFileIcon()
    {
        ClearFileIcon();
        if (PreferVector || Item is not { IsFile: true, Missing: false, Path: { Length: > 0 } path })
        {
            return;
        }

        using var request = new CancellationTokenSource();
        iconRequest = request;
        try
        {
            var icon = await ShellFileIcon.LoadAsync(path, request.Token);

            // A recycled row may already be displaying another item when the lookup finishes.
            if (!request.IsCancellationRequested)
            {
                fileIcon = icon;
                InvalidateVisual();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        finally
        {
            if (iconRequest == request)
            {
                iconRequest = null;
            }
        }
    }

    private void ClearFileIcon()
    {
        var request = iconRequest;
        iconRequest = null;
        request?.Cancel();

        if (fileIcon is not null)
        {
            fileIcon = null;
            InvalidateVisual();
        }
    }

    /// <summary>
    /// Applies the user's item-color preferences to subsequently drawn icons.
    /// </summary>
    internal static void SetPalette(AppSettings settings) => palette = settings;

    /// <summary>
    /// Returns the fill and stroke hex colors for an item kind.
    /// </summary>
    internal static (string Fill, string Stroke) ItemColors(ItemKind kind) => kind switch
    {
        ItemKind.Folder or ItemKind.FolderLink => (palette.FolderColor, "#A87D41"),
        ItemKind.Category or ItemKind.CategoryLink => (palette.CategoryColor, "#8A71A7"),
        _ => (palette.FileColor, "#606979")
    };

    /// <summary>
    /// Returns whether a vector item icon should include the hidden-folder eye-off marker.
    /// </summary>
    internal static bool ShowsHiddenFolderMarker(ItemKind kind, WorkspaceItem? item) =>
        item?.IsHidden == true && kind is ItemKind.Folder or ItemKind.FolderLink;

    /// <summary>
    /// Resolves the item kind to draw from an explicit symbol name or the bound workspace item.
    /// </summary>
    /// <param name="symbol">Optional explicit symbol name, such as an <see cref="ItemKind"/> value.</param>
    /// <param name="item">Optional bound workspace item used when <paramref name="symbol"/> is blank.</param>
    internal static ItemKind? ResolveItemKind(string? symbol, WorkspaceItem? item)
    {
        if (Enum.TryParse<ItemKind>(symbol, out var kind))
        {
            return kind;
        }

        return string.IsNullOrEmpty(symbol) ? item?.Kind : null;
    }

    /// <summary>
    /// Draws the symbol using the control's foreground and the configured item palette.
    /// </summary>
    protected override void OnRender(DrawingContext drawing)
    {
        ItemKind? kind = ResolveItemKind(Symbol, Item);
        if (fileIcon is not null)
        {
            DrawShellFileIcon(drawing, kind == ItemKind.FileLink);
            return;
        }

        if (kind is { } itemKind)
        {
            DrawItem(drawing, itemKind);
            return;
        }

        double scale = Math.Min(ActualWidth, ActualHeight) / 24.0;
        drawing.PushTransform(new ScaleTransform(scale, scale));
        if (Symbol == "Brand")
        {
            drawing.PushTransform(new ScaleTransform(24.0 / 28.0, 24.0 / 28.0));
            drawing.DrawGeometry(Brushes.White, null, Shapes["BrandFolder"]);
            drawing.Pop();
            drawing.DrawGeometry(null, Stroke(Brush("#4161DF")), Shapes["CategoryDetail"]);
        }
        else if (Shapes.TryGetValue(Symbol, out var shape))
        {
            double thickness = Symbol switch
            {
                "More" => 3,
                "Expand" or "Collapse" or "Equal" => 2.2,
                _ => 1.65
            };
            drawing.DrawGeometry(null, Stroke(Foreground, thickness), shape);
        }

        drawing.Pop();
    }

    private void DrawShellFileIcon(DrawingContext drawing, bool isFileLink)
    {
        double unit = ActualHeight;
        double iconSize = unit * 0.85;
        double top = (unit - iconSize) / 2.0;
        drawing.DrawImage(fileIcon!, new Rect(1, top, iconSize, iconSize));

        if (isFileLink)
        {
            DrawLinkArrow(drawing, ItemKind.FileLink);
        }
    }

    private void DrawItem(DrawingContext drawing, ItemKind kind)
    {
        var (fill, stroke) = ItemColors(kind);
        Brush fillBrush = Brush(fill);
        Brush strokeBrush = Brush(stroke);
        PushItemTransform(drawing);
        if (kind is ItemKind.Folder or ItemKind.FolderLink)
        {
            drawing.DrawGeometry(fillBrush, Stroke(strokeBrush, 2.6), Shapes["Folder"]);
            if (ShowsHiddenFolderMarker(kind, Item))
            {
                drawing.DrawGeometry(null, HiddenMarkerPen, Shapes["HiddenFolderEye"]);
                drawing.DrawEllipse(HiddenMarkerBrush, null, new Point(19, 17.5), 2.2, 2.2);
            }
        }
        else if (kind is ItemKind.Category or ItemKind.CategoryLink)
        {
            var pen = Stroke(strokeBrush, 2.3);
            for (int i = 0; i < 3; i++)
            {
                var pill = new Rect(3.15 + i * 12.5, 3.15, 7.7, 23.7);
                drawing.DrawRoundedRectangle(fillBrush, pen, pill, 3.85, 3.85);
            }
        }
        else
        {
            drawing.PushTransform(new TranslateTransform(6, -2));
            var pen = new Pen(strokeBrush, 2.6) { LineJoin = PenLineJoin.Round };
            drawing.DrawGeometry(fillBrush, pen, Shapes["File"]);
            drawing.DrawGeometry(null, pen, Shapes["FileDetail"]);
            drawing.Pop();
        }

        drawing.Pop();
        if (kind is ItemKind.FolderLink or ItemKind.CategoryLink or ItemKind.FileLink)
        {
            DrawLinkArrow(drawing, kind);
        }
    }

    private void PushItemTransform(DrawingContext drawing)
    {
        // Use the same 62-unit link canvas for both variants so the arrow never shrinks the base.
        double scale = ActualHeight / 42;
        drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, 0, 6 * scale));
    }

    private void DrawLinkArrow(DrawingContext drawing, ItemKind kind)
    {
        string color = kind switch
        {
            ItemKind.CategoryLink => "#977AB5",
            ItemKind.FileLink => "#696F7F",
            _ => ItemColors(kind).Stroke
        };
        PushItemTransform(drawing);
        drawing.DrawGeometry(null, new Pen(Brush(color), 2.2), Shapes["LinkArrow"]);
        drawing.Pop();
    }

    private static Brush Brush(string color) =>
        Freeze(new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)));

    private static Pen Stroke(Brush color, double width = 1.5) => Freeze(new Pen(color, width)
    {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round
    });

    private static T Freeze<T>(T resource) where T : Freezable
    {
        resource.Freeze();
        return resource;
    }
}
