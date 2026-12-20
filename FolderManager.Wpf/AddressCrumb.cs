using FolderManager.Core;

namespace FolderManager.Wpf;

/// <summary>
/// A breadcrumb targeting a location, optionally with the route used to reach it.
/// </summary>
internal sealed record AddressCrumb(string Label, Location Location, NavigationHistory.Visit? Visit = null)
{
    /// <summary>
    /// Formats the same labels shown in the breadcrumb trail as an editable address.
    /// </summary>
    internal static string FormatTrail(IEnumerable<AddressCrumb> crumbs)
    {
        var labels = crumbs.Select(crumb => crumb.Label).ToArray();
        if (labels.Length > 1)
        {
            labels[0] = labels[0].TrimEnd('\\');
        }

        return string.Join('\\', labels);
    }

    /// <summary>
    /// Finds the longest breadcrumb prefix in the submitted address and returns its remaining text.
    /// </summary>
    internal static (AddressCrumb? Crumb, string Remainder) MatchTrail(string address,
        IReadOnlyList<AddressCrumb> trail)
    {
        string text = address.TrimEnd('\\');
        for (int count = trail.Count; count > 0; count--)
        {
            string prefix = FormatTrail(trail.Take(count)).TrimEnd('\\');
            if (text.Equals(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return (trail[count - 1], "");
            }

            if (text.StartsWith(prefix + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return (trail[count - 1], text[(prefix.Length + 1)..]);
            }
        }

        return (null, address);
    }
}
