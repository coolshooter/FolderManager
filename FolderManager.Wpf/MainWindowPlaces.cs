using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FolderManager.Core;

namespace FolderManager.Wpf;

public partial class MainWindow
{
    private readonly StackPanel favoritePlaces = new();
    private IReadOnlyList<WorkspaceItem> favorites = [];

    private void BuildPlaces()
    {
        Places.Children.Clear();
        Legend.Children.Clear();
        placeButtons.Clear();
        Places.Children.Add(QuickAccessHeading());
        Place("Home", "Home", HomeDestination.Address, check: false);
        Places.Children.Add(favoritePlaces);
        RenderFavorites();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Place("Projects", "Projects", Path.Combine(profile, "Projects"));
        if (settings.ShowDocumentsInQuickAccess)
        {
            Place("Documents", "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        }

        if (settings.ShowDownloadsInQuickAccess && profile.Length > 0)
        {
            Place("Downloads", "Downloads", Path.Combine(profile, "Downloads"));
        }

        if (settings.ShowDesktopInQuickAccess)
        {
            Place("Desktop", "Projects", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        }

        Place("Archive", "Archive", Path.Combine(profile, "Archive"));
        foreach (var (label, address) in settings.QuickAccess)
        {
            Place(label, "FolderLink", address, check: false, custom: true);
        }

        Places.Children.Add(Heading("THIS PC", top: 12));
        foreach (var drive in DriveInfo.GetDrives())
        {
            var letter = drive.Name.TrimEnd('\\');
            Place($"{(drive.DriveType == DriveType.Fixed ? "Local disk" : "Drive")} ({letter})",
                "Drive", drive.Name, check: false);
        }

        Legend.Children.Add(new Border { Background = Ui.Brush("Line"), Height = 1 });
        Legend.Children.Add(Heading("ITEM TYPES"));
        foreach (var kind in new[] { ItemKind.Folder, ItemKind.Category, ItemKind.FolderLink, ItemKind.CategoryLink,
            ItemKind.FileLink, ItemKind.File })
        {
            var label = Ui.Label(kind.ToString(), new WorkspaceItem(null, "", kind, null).TypeName, 16);
            label.Margin = new(8, 1, 0, 1);
            label.Height = 18;
            TextBlock.SetFontSize(label, 11);
            TextBlock.SetForeground(label, Ui.Brush("Muted"));
            Legend.Children.Add(label);
        }

        void Place(string label, string icon, string address, bool check = true, bool custom = false)
        {
            if (string.IsNullOrWhiteSpace(address) || check && ValidLocation(address) is null)
            {
                return;
            }

            var location = Location.Parse(address);
            if (custom && NativePaths.IsRoot(location.Path))
            {
                return;
            }

            var button = PlaceButton(label, icon, location);
            if (custom)
            {
                button.ContextMenu = new ContextMenu();
                button.ContextMenu.Items.Add(Ui.Entry("Remove from Quick access", () =>
                {
                    settings.QuickAccess.Remove(label);
                    SaveState();
                    BuildPlaces();
                    UpdateChrome();
                }));
            }

            Places.Children.Add(button);
        }
    }

    private void RenderFavorites()
    {
        placeButtons.RemoveAll(place => favoritePlaces.Children.Contains(place.Button));
        favoritePlaces.Children.Clear();
        foreach (var item in favorites.Where(item => settings.CanShowItem(item, item.IsStoredOnHome)))
        {
            var button = item.IsFile ? FavoriteFileButton(item) :
                PlaceButton(item.Name, item.Kind.ToString(), item.Destination(), item);
            favoritePlaces.Children.Add(button);
        }
    }

    private Button PlaceButton(string label, string icon, Location location, WorkspaceItem? item = null)
    {
        var button = CreatePlaceButton(label, icon, location.Address);
        button.Click += async (_, _) => await Run(() => GoTo(active, location, bypass: item is not null,
            interaction: item, useDestinationRoute: true));
        placeButtons.Add((button, location.Address));
        return button;
    }

    private Button FavoriteFileButton(WorkspaceItem item)
    {
        var button = CreatePlaceButton(item.Name, item.Kind.ToString(), item.Path!);
        button.Click += async (_, _) => await Run(() => OpenRow(active, PaneRow.For(item)));
        return button;
    }

    private static Button CreatePlaceButton(string label, string icon, string address)
    {
        var button = Ui.Button(Ui.Label(icon, label, 16, trim: true), label);
        button.ToolTip = address;
        button.Height = 31;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        return button;
    }

    private void AddQuickAccess(PaneState pane)
    {
        string? label = PromptWindow.Ask(this, "Add to Quick access", "Label", workspace.Name(pane.Location),
            "Keeps this location one click away in the sidebar.", "Add", text =>
                string.IsNullOrWhiteSpace(text) ? throw new ArgumentException("Enter a label.") : text.Trim());
        if (label is null)
        {
            return;
        }

        settings.QuickAccess[label] = pane.Location.Address;
        SaveState();
        BuildPlaces();
        UpdateChrome();
    }

    private DockPanel QuickAccessHeading()
    {
        var row = new DockPanel { Margin = new(8, 5, 0, 3) };
        var button = Ui.Button(new Glyph { Symbol = "Settings", Width = 14, Height = 14, Foreground = Ui.Brush("Muted") },
            "Quick Access settings");
        button.Width = 24;
        button.Height = 24;
        button.Padding = new(0);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Click += async (_, _) => await Run(ShowQuickAccessSettings);
        DockPanel.SetDock(button, Dock.Right);
        row.Children.Add(button);

        var title = new TextBlock
        {
            Text = "QUICK ACCESS", FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Muted"),
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(title);
        return row;
    }

    private async Task ShowQuickAccessSettings()
    {
        var dialog = new QuickAccessSettingsWindow(this, settings, next =>
        {
            next.Save(SettingsFile);
            workspace.Settings = settings = next;
        });
        if (dialog.ShowDialog() == true)
        {
            BuildPlaces();
            UpdateChrome();
            await CheckSyncAsync();
            Status.Text = "Saved Quick Access settings.";
        }
    }

    private static TextBlock Heading(string text, double top = 9) => new()
    {
        Text = text, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Muted"),
        Margin = new(8, top, 0, 5)
    };
}
