using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FolderManager.Wpf;

/// <summary>
/// An editable whole-number field with arrow buttons and Up/Down key support.
/// </summary>
public sealed class NumberBox : TextBox
{
    /// <summary>
    /// Connects the arrow buttons in the number field template.
    /// </summary>
    public NumberBox() => AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(StepClicked));

    /// <summary>
    /// Gets or sets the inclusive lower bound for valid input and spinner steps.
    /// </summary>
    public int Minimum { get; set; }

    /// <summary>
    /// Gets or sets the inclusive upper bound for valid input and spinner steps.
    /// </summary>
    public int Maximum { get; set; } = int.MaxValue;

    /// <summary>
    /// Steps the number by one when the user presses an unmodified Up or Down arrow.
    /// </summary>
    protected override void OnPreviewKeyDown(KeyEventArgs args)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && args.Key is Key.Up or Key.Down)
        {
            Step(args.Key == Key.Up ? 1 : -1);
            args.Handled = true;
        }

        base.OnPreviewKeyDown(args);
    }

    private void StepClicked(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is RepeatButton { Name: "Increase" or "Decrease" } button)
        {
            Step(button.Name == "Increase" ? 1 : -1);
            args.Handled = true;
        }
    }

    private void Step(int direction)
    {
        long next = int.TryParse(Text, out int number) ? (long)number + direction : Minimum;
        Text = Math.Clamp(next, Minimum, Maximum).ToString();
        CaretIndex = Text.Length;
    }
}
