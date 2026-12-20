using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using FolderManager.Core;
using ColorTranslator = System.Drawing.ColorTranslator;
using WindowsForms = System.Windows.Forms;

namespace FolderManager.Wpf;

/// <summary>
/// Shows a color swatch and opens the Windows color picker for it.
/// </summary>
internal sealed class ColorPickerButton : Button
{
    private readonly Border swatch = new()
    {
        Width = 24, Height = 18, CornerRadius = new(3), BorderThickness = new(1),
        BorderBrush = Ui.Brush("Line"), Margin = new(0, 0, 8, 0)
    };

    private readonly TextBlock caption = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly string label;

    /// <summary>
    /// Creates a picker for the labeled setting and its current RGB hex color.
    /// </summary>
    internal ColorPickerButton(string label, string color)
    {
        this.label = label;
        SetResourceReference(StyleProperty, "OutlineButton");
        HorizontalContentAlignment = HorizontalAlignment.Left;

        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(swatch);
        content.Children.Add(caption);
        Content = content;
        ToolTip = $"Choose a color for {label.ToLowerInvariant()}";
        SetColor(color);
    }

    internal string Hex { get; private set; } = "";

    /// <summary>
    /// Lets the user select a new color without changing the saved preferences.
    /// </summary>
    protected override void OnClick()
    {
        base.OnClick();
        using var picker = new WindowsForms.ColorDialog
        {
            Color = ColorTranslator.FromHtml(Hex),
            FullOpen = true
        };
        var owner = new DialogOwner(new WindowInteropHelper(Window.GetWindow(this)).Handle);
        if (picker.ShowDialog(owner) == WindowsForms.DialogResult.OK)
        {
            var color = picker.Color;
            SetColor($"#{color.R:X2}{color.G:X2}{color.B:X2}");
        }
    }

    private void SetColor(string hex)
    {
        Hex = AppSettings.ValidateColor(hex);
        swatch.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex));
        caption.Text = $"{label}  ·  {Hex}";
        AutomationProperties.SetName(this, $"{label} color, {Hex}");
    }

    /// <summary>
    /// Lets the Windows picker use the containing WPF window as its owner.
    /// </summary>
    private sealed class DialogOwner(nint handle) : WindowsForms.IWin32Window
    {
        public nint Handle => handle;
    }
}
