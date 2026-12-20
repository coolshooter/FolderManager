using System.Text.Json;
using System.Text.RegularExpressions;

namespace FolderManager.Core;

/// <summary>
/// User preferences saved separately from workspace metadata.
/// </summary>
public sealed record AppSettings
{
    public string Home { get; set; } = "";
    public string? LeftAddress { get; set; }
    public string? RightAddress { get; set; }

    /// <summary>
    /// Stores the current left pane route from its first visit to the saved destination.
    /// </summary>
    public NavigationHistory.RouteStep[]? LeftRoute { get; set; }

    /// <summary>
    /// Stores the current right pane route from its first visit to the saved destination.
    /// </summary>
    public NavigationHistory.RouteStep[]? RightRoute { get; set; }

    public bool DualPane { get; set; } = true;
    public bool RightActive { get; set; }
    public double LeftShare { get; set; } = 0.5;

    private const int DefaultHomeAutomaticLinkLimit = 15;

    /// <summary>
    /// Maximum number of automatic links counted toward the built-in Home cap (0–1000).
    /// </summary>
    public int HomeAutomaticLinkLimit { get; set; } = DefaultHomeAutomaticLinkLimit;

    /// <summary>
    /// Maximum number of automatic links counted toward the cap in each non-Home location (0–1000).
    /// </summary>
    public int OtherAutomaticLinkLimit { get; set; } = 5;

    /// <summary>
    /// Usage cutoff for other items compared with the top item in a folder (0–100 percent).
    /// </summary>
    public int FrequentItemUsagePercent { get; set; } = 25;

    /// <summary>
    /// Maximum number of frequent items promoted separately from one folder (1–1000).
    /// </summary>
    public int FrequentItemsPerFolderLimit { get; set; } = 3;

    /// <summary>
    /// Hides automatic links on built-in Home, including pinned links, without deleting them.
    /// </summary>
    public bool HideHomeAutomaticLinks { get; set; }

    /// <summary>
    /// Hides automatic links in other locations, including pinned links, without deleting them.
    /// </summary>
    public bool HideOtherAutomaticLinks { get; set; }

    /// <summary>
    /// Shows a relative path from the current non-category location to each link's target location.
    /// Defaults to on.
    /// </summary>
    public bool ShowRelativeLinkPaths { get; set; } = true;

    public bool WriteFolderIds { get; set; }
    public int SearchLimit { get; set; } = 250;
    public int MissingDays { get; set; } = 180;
    public int MissingLimit { get; set; } = 5000;
    public int SkipPercent { get; set; } = 85;

    /// <summary>
    /// Starts file panes with the navigation-route address bar expanded. Defaults to off.
    /// </summary>
    public bool ShowNavigationRouteBar { get; set; }

    /// <summary>
    /// Starts file panes with the physical Location address bar expanded. Defaults to on.
    /// </summary>
    public bool ShowLocationAddressBar { get; set; } = true;

    public string FolderColor { get; set; } = "#F5D899";
    public string CategoryColor { get; set; } = "#E5CBFB";
    public string FileColor { get; set; } = "#ECF2FB";
    public Dictionary<SyntaxStyle, string> SyntaxColors { get; set; } = DefaultSyntaxColors();
    public Dictionary<string, string> QuickAccess { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Upper bound for each Quick Access suggestion limit.
    /// </summary>
    public const int MaxQuickAccessSuggestionLimit = 1000;

    /// <summary>
    /// Maximum number of suggested category destinations. Defaults to three; zero hides this group.
    /// </summary>
    public int QuickAccessCategoryLimit { get; set; } = 3;

    /// <summary>
    /// Maximum number of suggested folder destinations. Defaults to three; zero hides this group.
    /// </summary>
    public int QuickAccessFolderLimit { get; set; } = 3;

    /// <summary>
    /// Maximum number of suggested automatic file links. Defaults to three; zero hides this group.
    /// </summary>
    public int QuickAccessFileLimit { get; set; } = 3;

    /// <summary>
    /// Shows the Documents shortcut in Quick Access when enabled. Defaults to off.
    /// </summary>
    public bool ShowDocumentsInQuickAccess { get; set; }

    /// <summary>
    /// Shows the Downloads shortcut in Quick Access when enabled. Defaults to off.
    /// </summary>
    public bool ShowDownloadsInQuickAccess { get; set; }

    /// <summary>
    /// Shows the Desktop shortcut in Quick Access when enabled. Defaults to off.
    /// </summary>
    public bool ShowDesktopInQuickAccess { get; set; }

    /// <summary>
    /// Checks whether an item is allowed by the automatic-link visibility preference for its display scope.
    /// </summary>
    /// <param name="item">The item being considered for display.</param>
    /// <param name="home">Whether the Home visibility rule applies instead of the other-location rule.</param>
    public bool CanShowItem(WorkspaceItem item, bool home) =>
        !item.Automatic || !(home ? HideHomeAutomaticLinks : HideOtherAutomaticLinks);

    /// <summary>
    /// Creates the default editor syntax profile.
    /// </summary>
    public static Dictionary<SyntaxStyle, string> DefaultSyntaxColors() => new()
    {
        [SyntaxStyle.Keyword] = "#2347B9", [SyntaxStyle.Type] = "#087783", [SyntaxStyle.Comment] = "#4D7436",
        [SyntaxStyle.String] = "#A13B39", [SyntaxStyle.Number] = "#7C36A4"
    };

    /// <summary>
    /// Checks an RGB HTML color value.
    /// </summary>
    public static string ValidateColor(string color) => color is not null && Regex.IsMatch(color, "^#[0-9a-fA-F]{6}$")
        ? color : throw new ArgumentException("Colors must be six-digit hex values, such as #F5D899.");

    /// <summary>
    /// Reads preferences, falling back to defaults if the file cannot be read.
    /// </summary>
    public static AppSettings Load(string file)
    {
        try
        {
            using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            var settings = document.RootElement.Deserialize<AppSettings>() ?? new();
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                settings.ApplyLegacyLinkPreferences(document.RootElement);
            }

            settings.Validate();
            return settings;
        }
        catch (Exception error) when (error is IOException or JsonException or ArgumentException)
        {
            return new();
        }
    }

    /// <summary>
    /// Validates and atomically replaces the settings file.
    /// </summary>
    public void Save(string file)
    {
        Validate();
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private void ApplyLegacyLinkPreferences(JsonElement preferences)
    {
        int legacyLimit = preferences.TryGetProperty("AutomaticLinkLimit", out var limit)
            ? limit.Deserialize<int>() : DefaultHomeAutomaticLinkLimit;

        // The old default becomes the new per-location defaults; carry over custom caps.
        if (legacyLimit != DefaultHomeAutomaticLinkLimit)
        {
            if (!preferences.TryGetProperty(nameof(HomeAutomaticLinkLimit), out _))
            {
                HomeAutomaticLinkLimit = legacyLimit;
            }

            if (!preferences.TryGetProperty(nameof(OtherAutomaticLinkLimit), out _))
            {
                OtherAutomaticLinkLimit = legacyLimit;
            }
        }

        if (preferences.TryGetProperty("HideAutomaticLinks", out var hide))
        {
            if (!preferences.TryGetProperty(nameof(HideHomeAutomaticLinks), out _))
            {
                HideHomeAutomaticLinks = hide.Deserialize<bool>();
            }

            if (!preferences.TryGetProperty(nameof(HideOtherAutomaticLinks), out _))
            {
                HideOtherAutomaticLinks = hide.Deserialize<bool>();
            }
        }
    }

    private void Validate()
    {
        if (HomeAutomaticLinkLimit is < 0 or > 1000 || OtherAutomaticLinkLimit is < 0 or > 1000 ||
            FrequentItemUsagePercent is < 0 or > 100 || FrequentItemsPerFolderLimit is < 1 or > 1000 ||
            QuickAccessCategoryLimit is < 0 or > MaxQuickAccessSuggestionLimit ||
            QuickAccessFolderLimit is < 0 or > MaxQuickAccessSuggestionLimit ||
            QuickAccessFileLimit is < 0 or > MaxQuickAccessSuggestionLimit ||
            SearchLimit is < 1 or > 10000 || MissingDays < 1 || MissingLimit < 1 || SkipPercent is < 51 or > 100 ||
            LeftShare is <= 0 or >= 1)
        {
            throw new ArgumentException("Enter valid preference limits.");
        }

        Home = Home?.Trim() ?? "";
        foreach (var color in new[] { FolderColor, CategoryColor, FileColor }
            .Concat(SyntaxColors?.Values.AsEnumerable() ?? []))
        {
            ValidateColor(color);
        }

        var defaults = DefaultSyntaxColors();
        SyntaxColors = defaults.ToDictionary(pair => pair.Key,
            pair => SyntaxColors?.GetValueOrDefault(pair.Key) ?? pair.Value);
        QuickAccess = (QuickAccess ?? []).Where(pair => !string.IsNullOrWhiteSpace(pair.Key) &&
            !string.IsNullOrWhiteSpace(pair.Value)).ToDictionary(pair => pair.Key, pair => pair.Value);
    }
}
