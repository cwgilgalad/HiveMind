namespace HiveMind.ViewModels.Address;

/// <summary>Which breadcrumbs go into the "..." button when they don't all fit (NAV-03).</summary>
public static class BreadcrumbOverflow
{
    /// <summary>
    /// How many of the first levels to hide, so that the "..." button and the rest fit. The last level
    /// always stays, even where there is no room for all of it.
    /// </summary>
    /// <param name="widths">The width of each level, the first level first.</param>
    /// <param name="available">The width there is for all of them.</param>
    /// <param name="overflowWidth">The width of the "..." button, which shows only when something is hidden.</param>
    /// <returns>From 0 to one less than the number of levels.</returns>
    public static int CountHidden(IReadOnlyList<double> widths, double available, double overflowWidth)
    {
        ArgumentNullException.ThrowIfNull(widths);
        if (widths.Count == 0 || widths.Sum() <= available)
        {
            return 0;
        }

        var hidden = widths.Count - 1;
        var used = overflowWidth + widths[hidden];
        while (hidden > 0 && used + widths[hidden - 1] <= available)
        {
            hidden--;
            used += widths[hidden];
        }

        return hidden;
    }
}
