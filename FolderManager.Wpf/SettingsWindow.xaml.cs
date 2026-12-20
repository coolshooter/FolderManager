using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using FolderManager.Core;
using Microsoft.Win32;

namespace FolderManager.Wpf;

/// <summary>
/// Edits workspace preferences in grouped cards and commits them when saved.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings current;
    private readonly Func<string, Location> resolveHome;
    private readonly Action<AppSettings> save;
    private readonly ColorPickerButton folders;
    private readonly ColorPickerButton categories;
    private readonly ColorPickerButton files;

    /// <summary>
    /// Opens a draft of the current settings with callbacks to validate Home and save.
    /// </summary>
    internal SettingsWindow(Window owner, AppSettings current, Func<string, Location> resolveHome,
        Action<AppSettings> save)
    {
        InitializeComponent();
        Owner = owner;
        MaxHeight = SystemParameters.WorkArea.Height;
        this.current = current;
        this.resolveHome = resolveHome;
        this.save = save;

        AppVersion.Text = GetAppVersion();
        Home.Text = current.Home;
        SkipPercent.Text = current.SkipPercent.ToString();
        ShowNavigationRouteBar.IsChecked = current.ShowNavigationRouteBar;
        ShowLocationAddressBar.IsChecked = current.ShowLocationAddressBar;
        QuickAccessDocuments.IsChecked = current.ShowDocumentsInQuickAccess;
        QuickAccessDownloads.IsChecked = current.ShowDownloadsInQuickAccess;
        QuickAccessDesktop.IsChecked = current.ShowDesktopInQuickAccess;
        QuickAccessCategories.Text = current.QuickAccessCategoryLimit.ToString();
        QuickAccessFolders.Text = current.QuickAccessFolderLimit.ToString();
        QuickAccessFiles.Text = current.QuickAccessFileLimit.ToString();
        HomeAutomaticLimit.Text = current.HomeAutomaticLinkLimit.ToString();
        OtherAutomaticLimit.Text = current.OtherAutomaticLinkLimit.ToString();
        FrequentItemUsagePercent.Text = current.FrequentItemUsagePercent.ToString();
        FrequentItemsPerFolderLimit.Text = current.FrequentItemsPerFolderLimit.ToString();
        HideHomeAutomaticLinks.IsChecked = current.HideHomeAutomaticLinks;
        HideOtherAutomaticLinks.IsChecked = current.HideOtherAutomaticLinks;
        ShowRelativeLinkPaths.IsChecked = current.ShowRelativeLinkPaths;
        FolderIds.IsChecked = current.WriteFolderIds;
        SearchLimit.Text = current.SearchLimit.ToString();
        MissingDays.Text = current.MissingDays.ToString();
        MissingLimit.Text = current.MissingLimit.ToString();

        folders = new("Folders", current.FolderColor) { Margin = new(0, 0, 0, 6) };
        categories = new("Categories", current.CategoryColor) { Margin = new(0, 0, 0, 6) };
        files = new("Files", current.FileColor);
        ColorPickers.Children.Add(folders);
        ColorPickers.Children.Add(categories);
        ColorPickers.Children.Add(files);
    }

    private static string GetAppVersion()
    {
        const string buildSeparator = "+build.";
        var version = typeof(SettingsWindow).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (version is null)
        {
            return "Version unavailable";
        }

        var buildStart = version.IndexOf(buildSeparator, StringComparison.Ordinal);
        if (buildStart < 0)
        {
            return $"Version {version}";
        }

        var buildNumber = version[(buildStart + buildSeparator.Length)..];
        return $"Version {version[..buildStart]} (build {buildNumber})";
    }

    private void BrowseHome(object sender, RoutedEventArgs args)
    {
        var picker = new OpenFolderDialog { Title = "Choose a Home folder" };
        if (Path.IsPathFullyQualified(Home.Text) && Directory.Exists(Home.Text))
        {
            picker.InitialDirectory = Home.Text;
        }

        if (picker.ShowDialog(this) == true)
        {
            Home.Text = picker.FolderName;
            ErrorMessage.Text = "";
        }
    }

    private void SaveClicked(object sender, RoutedEventArgs args)
    {
        Control? field = Home;
        try
        {
            var home = string.IsNullOrWhiteSpace(Home.Text) ? Location.Home : resolveHome(Home.Text);
            var next = current with
            {
                Home = home.IsHome ? "" : home.Address,
                SkipPercent = ReadNumber(SkipPercent, "Usage to skip a level"),
                ShowNavigationRouteBar = ShowNavigationRouteBar.IsChecked == true,
                ShowLocationAddressBar = ShowLocationAddressBar.IsChecked == true,
                ShowDocumentsInQuickAccess = QuickAccessDocuments.IsChecked == true,
                ShowDownloadsInQuickAccess = QuickAccessDownloads.IsChecked == true,
                ShowDesktopInQuickAccess = QuickAccessDesktop.IsChecked == true,
                QuickAccessCategoryLimit = ReadNumber(QuickAccessCategories, "Suggested categories"),
                QuickAccessFolderLimit = ReadNumber(QuickAccessFolders, "Suggested folders"),
                QuickAccessFileLimit = ReadNumber(QuickAccessFiles, "Suggested files"),
                HomeAutomaticLinkLimit = ReadNumber(HomeAutomaticLimit, "Automatic links on Home"),
                OtherAutomaticLinkLimit = ReadNumber(OtherAutomaticLimit, "Automatic links per other location"),
                FrequentItemUsagePercent = ReadNumber(FrequentItemUsagePercent, "Frequent item Usage cutoff"),
                FrequentItemsPerFolderLimit = ReadNumber(FrequentItemsPerFolderLimit, "Frequent items per folder"),
                HideHomeAutomaticLinks = HideHomeAutomaticLinks.IsChecked == true,
                HideOtherAutomaticLinks = HideOtherAutomaticLinks.IsChecked == true,
                ShowRelativeLinkPaths = ShowRelativeLinkPaths.IsChecked == true,
                WriteFolderIds = FolderIds.IsChecked == true,
                SearchLimit = ReadNumber(SearchLimit, "Folders checked per search"),
                MissingDays = ReadNumber(MissingDays, "Days to keep missing records"),
                MissingLimit = ReadNumber(MissingLimit, "Maximum missing records"),
                FolderColor = folders.Hex,
                CategoryColor = categories.Hex,
                FileColor = files.Hex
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
