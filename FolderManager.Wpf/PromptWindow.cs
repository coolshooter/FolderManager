using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FolderManager.Wpf;

/// <summary>
/// Provides compact dialogs with the main prototype's labels, notes, and action buttons.
/// </summary>
internal sealed class PromptWindow : Window
{
    private readonly StackPanel fields = new();
    private readonly TextBlock error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    private Control? first;

    /// <summary>
    /// Creates a prompt with a callback that validates and accepts its values.
    /// </summary>
    internal PromptWindow(Window owner, string title, string submit, Action accept)
    {
        Owner = owner;
        Title = title;
        Width = 445;
        MaxHeight = Math.Max(420, SystemParameters.WorkArea.Height - 50);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Brushes.White;
        var root = new DockPanel();
        var header = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new(16, 12, 16, 9) };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new(12, 7, 12, 12) };
        var cancel = Ui.Button("Cancel", "Cancel", "OutlineButton");
        cancel.IsCancel = true;
        cancel.Margin = new(0, 0, 7, 0);
        var ok = Ui.Button(submit, submit, "PrimaryButton");
        ok.IsDefault = true;
        ok.MinWidth = 70;
        ok.Click += (_, _) =>
        {
            try
            {
                accept();
                DialogResult = true;
            }
            catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException or
                System.IO.IOException or System.Data.Common.DbException)
            {
                error.Text = exception.Message;
            }
        };
        actions.Children.Add(cancel);
        actions.Children.Add(ok);
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);
        DockPanel.SetDock(error, Dock.Bottom);
        error.Margin = new(16, 0, 16, 0);
        root.Children.Add(error);
        fields.Margin = new(16, 4, 16, 6);
        root.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Loaded += (_, _) =>
        {
            first?.Focus();
            if (first is TextBox text)
            {
                text.SelectAll();
            }
        };
    }

    /// <summary>
    /// Adds a labeled single-line text field.
    /// </summary>
    internal TextBox Field(string label, string text = "")
    {
        var input = new TextBox
        {
            Text = text, MinHeight = 30, Padding = new(5), Margin = new(0, 0, 0, 9),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
        };
        var caption = new Label { Content = label, Target = input, Padding = new(0, 4, 0, 4), FontWeight = FontWeights.SemiBold };
        fields.Children.Add(caption);
        fields.Children.Add(input);
        first ??= input;
        return input;
    }

    /// <summary>
    /// Adds a labeled color swatch that opens the Windows color picker.
    /// </summary>
    internal ColorPickerButton ColorField(string label, string color)
    {
        var input = new ColorPickerButton(label, color) { Margin = new(0, 0, 0, 6) };
        fields.Children.Add(input);
        first ??= input;
        return input;
    }

    /// <summary>
    /// Adds explanatory text below the current field.
    /// </summary>
    internal void Note(string text) => fields.Children.Add(new TextBlock
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Ui.Brush("Muted"), Margin = new(0, 2, 0, 8)
    });

    /// <summary>
    /// Requests one text value; returns null when canceled.
    /// </summary>
    internal static string? Ask(Window owner, string title, string label, string value, string note, string submit,
        Func<string, string> validate)
    {
        TextBox input = null!;
        string? result = null;
        var dialog = new PromptWindow(owner, title, submit, () => result = validate(input.Text));
        input = dialog.Field(label, value);
        dialog.Note(note);
        return dialog.ShowDialog() == true ? result : null;
    }
}
