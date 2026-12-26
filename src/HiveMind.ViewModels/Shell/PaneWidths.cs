namespace HiveMind.ViewModels.Shell;

/// <summary>
/// How the window's width is shared between the tree, the values and the inspector, in
/// device-independent pixels. The session file is the user's to edit, so a width it holds is used only
/// when it makes sense.
/// </summary>
public static class PaneWidths
{
    /// <summary>The narrowest the tree gets.</summary>
    public const double MinTree = 160;

    /// <summary>What the value list keeps, as long as the other two are above their minimums.</summary>
    public const double MinValues = 240;

    /// <summary>The narrowest the inspector gets.</summary>
    public const double MinInspector = 200;

    /// <summary>The width of the splitter between two panes.</summary>
    public const double SplitterWidth = 8;

    /// <summary>The width of the tree and of the inspector when nothing usable is saved.</summary>
    public const double Default = 280;

    // Wider than any screen.
    private const double Max = 100_000;

    /// <summary>
    /// The widths to show the panes with. When they don't all fit, the inspector shrinks first, then the
    /// tree, each to its minimum. The saved widths stay as they are.
    /// </summary>
    /// <param name="available">The width of all panes and splitters.</param>
    /// <param name="tree">The saved width of the tree.</param>
    /// <param name="inspector">The saved width of the inspector.</param>
    /// <param name="showInspector">Whether the inspector shows; its width is 0 when it doesn't.</param>
    public static (double Tree, double Inspector) Fit(double available, double tree, double inspector, bool showInspector)
    {
        var wantedTree = Usable(tree, MinTree);
        var room = Room(available, showInspector);
        if (!showInspector)
        {
            return (Clamp(wantedTree, MinTree, room), 0);
        }

        var fittingInspector = Clamp(Usable(inspector, MinInspector), MinInspector, room - wantedTree);
        return (Clamp(wantedTree, MinTree, room - fittingInspector), fittingInspector);
    }

    /// <summary>The width a pane gets when its splitter is moved to <paramref name="wanted"/>.</summary>
    /// <param name="available">The width of all panes and splitters.</param>
    /// <param name="wanted">The width asked for.</param>
    /// <param name="min">The pane's minimum.</param>
    /// <param name="other">The width of the pane on the other side of the values, or 0.</param>
    /// <param name="showInspector">Whether the inspector shows.</param>
    public static double Limit(double available, double wanted, double min, double other, bool showInspector) =>
        Clamp(wanted, min, Room(available, showInspector) - other);

    // What the tree and the inspector may share. An unknown width counts as none.
    private static double Room(double available, bool showInspector) =>
        (double.IsFinite(available) ? available : 0) - MinValues - (showInspector ? 2 * SplitterWidth : SplitterWidth);

    private static double Usable(double saved, double min) => saved is > 0 and <= Max ? Math.Max(saved, min) : Default;

    // The minimum wins when there is no room for it.
    private static double Clamp(double wanted, double min, double max) => Math.Max(min, Math.Min(wanted, max));
}
