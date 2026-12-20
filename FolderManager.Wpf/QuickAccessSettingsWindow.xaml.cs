using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// Edits Quick Access sidebar preferences and commits them when saved.
/// </summary>
public partial class QuickAccessSettingsWindow : Window
{
    private readonly AppSettings current;
    private readonly Action<AppSettings> save;

    /// <summary>
    /// Creates a Quick Access settings dialog initialized from the current preferences.
    /// </summary>
    internal QuickAccessSettingsWindow(Window owner, AppSettings current, Action<AppSettings> save)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        this.current = current;
        this.save = save;

        QuickAccessDocuments.IsChecked = current.ShowDocumentsInQuickAccess;
        QuickAccessDownloads.IsChecked = current.ShowDownloadsInQuickAccess;
        QuickAccessDesktop.IsChecked = current.ShowDesktopInQuickAccess;
        QuickAccessCategories.Text = current.QuickAccessCategoryLimit.ToString();
        QuickAccessFolders.Text = current.QuickAccessFolderLimit.ToString();
        QuickAccessFiles.Text = current.QuickAccessFileLimit.ToString();
    }

    private void SaveClicked(object sender, RoutedEventArgs args)
    {
        Control? field = null;
        try
        {
            var next = current with
            {
                ShowDocumentsInQuickAccess = QuickAccessDocuments.IsChecked == true,
                ShowDownloadsInQuickAccess = QuickAccessDownloads.IsChecked == true,
                ShowDesktopInQuickAccess = QuickAccessDesktop.IsChecked == true,
                QuickAccessCategoryLimit = ReadNumber(QuickAccessCategories, "Suggested categories"),
                QuickAccessFolderLimit = ReadNumber(QuickAccessFolders, "Suggested folders"),
                QuickAccessFileLimit = ReadNumber(QuickAccessFiles, "Suggested files")
            };

            field = null;
            save(next);
            DialogResult = true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or
            UnauthorizedAccessException or System.Data.Common.DbException or NotSupportedException)
        {
            ErrorMessage.Text = error.Message;
            UIElementAutomationPeer.CreatePeerForElement(ErrorMessage)?
                .RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            field?.Focus();
            (field as TextBox)?.SelectAll();
        }

        int ReadNumber(NumberBox input, string label)
        {
            field = input;
            int min = input.Minimum;
            int max = input.Maximum;
            if (int.TryParse(input.Text, out int value) && value >= min && value <= max)
            {
                return value;
            }

            string range = max == int.MaxValue ? $"at least {min:N0}" : $"from {min:N0} to {max:N0}";
            throw new ArgumentException($"{label}: enter a whole number {range}.");
        }
    }
}
