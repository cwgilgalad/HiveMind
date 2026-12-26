using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace HiveMind.App.UITests;

// The registry tree, the value list and the splitters, driven as a user or assistive technology drives
// them. The tests only read the live registry.
public sealed class KeyViewTests
{
    private const string Hklm = "HKEY_LOCAL_MACHINE";

    // In every user's Control Panel\Desktop, near the start of the list and near its end.
    private const string EarlyValue = "CursorBlinkRate";
    private const string LateValue = "SnapSizing";

    [Fact]
    public void Launch_ShowsTheTreeAndTheValueList()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        var tree = app.FindById("RegistryTree");
        var values = app.FindById("ValueList");

        Assert.Equal(ControlType.Tree, tree.ControlType);
        Assert.Equal(ControlType.List, values.ControlType);
        Assert.False(tree.IsOffscreen);
        Assert.False(values.IsOffscreen);
        Assert.False(app.FindById("ValueFilter").IsOffscreen);
        app.WaitUntil(() => KeyNames(app) is [_, _, Hklm, _, _], "the tree shows the five root keys");
    }

    [Fact]
    public void Tree_ExpandHklm_SamIsLockedAndHasNoChildren()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        Key(app, Hklm).Patterns.ExpandCollapse.Pattern.Expand();
        var sam = Key(app, "SAM");

        Assert.Contains("locked", sam.Name, StringComparison.Ordinal);
        Assert.NotEmpty(sam.HelpText);
        Assert.Equal(ExpandCollapseState.LeafNode, sam.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value);
    }

    [Fact]
    public void Tree_RowsExposeExpandCollapseLevelAndPosition()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        var hklm = Key(app, Hklm);
        Assert.Equal(ControlType.TreeItem, hklm.ControlType);
        Assert.Equal((1, 3, 5), PlaceOf(hklm));
        Assert.Equal(ExpandCollapseState.Collapsed, StateOf(hklm));

        hklm.Patterns.ExpandCollapse.Pattern.Expand();
        app.WaitUntil(() => StateOf(Key(app, Hklm)) == ExpandCollapseState.Expanded, "HKLM reads as expanded");
        Assert.Equal(2, PlaceOf(Key(app, "SOFTWARE")).Level);
        Assert.Equal((1, 3, 5), PlaceOf(Key(app, Hklm)));

        Key(app, Hklm).Patterns.ExpandCollapse.Pattern.Collapse();
        app.WaitUntil(() => KeyNames(app).Count == 5, "collapsing HKLM hides its keys");
    }

    [Fact]
    public void Tree_ArrowKeys_ExpandSelectAndCollapse()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        Key(app, Hklm).Click();
        app.WaitUntil(() => app.TabNames is [Hklm], "a click opens HKLM");
        app.WaitUntil(() => FocusedKey(app) == Hklm, "HKLM has the keyboard");

        Keyboard.Type(VirtualKeyShort.RIGHT);
        app.WaitUntil(() => KeyNames(app).Contains("SOFTWARE"), "Right expands HKLM");
        Assert.Equal(Hklm, FocusedKey(app));

        var first = KeyNames(app)[3];
        Keyboard.Type(VirtualKeyShort.RIGHT);
        app.WaitUntil(() => FocusedKey(app) == first, "Right again goes to the first subkey");
        app.WaitUntil(() => app.TabNames is [var title] && title == first, "the tab follows the selection");
        Assert.Equal(first, FocusedKey(app));

        Keyboard.Type(VirtualKeyShort.DOWN);
        app.WaitUntil(() => FocusedKey(app) == KeyNames(app)[4], "Down goes to the next key");

        Keyboard.Type(VirtualKeyShort.LEFT);
        app.WaitUntil(() => FocusedKey(app) == Hklm, "Left goes to the parent");
        app.WaitUntil(() => app.TabNames is [Hklm], "the tab goes back to HKLM");

        Keyboard.Type(VirtualKeyShort.LEFT);
        app.WaitUntil(() => KeyNames(app).Count == 5, "Left again collapses HKLM");
        Assert.Equal(Hklm, FocusedKey(app));

        // On the main keys a plus may need Shift, and on the number pad it never does.
        Keyboard.Type('+');
        app.WaitUntil(() => KeyNames(app).Contains("SOFTWARE"), "a plus expands HKLM");
        Keyboard.Type(VirtualKeyShort.SUBTRACT);
        app.WaitUntil(() => KeyNames(app).Count == 5, "the number pad's minus collapses HKLM");
        Assert.Equal(Hklm, FocusedKey(app));
    }

    [Fact]
    public void ValueFilter_NarrowsTheList_AndEscClearsIt()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(@"HKCU\Control Panel\Desktop");
        app.WaitUntil(() => ValueNames(app).Contains(EarlyValue), $"the value {EarlyValue} shows");

        var filter = app.FindById("ValueFilter");
        app.FocusOn(filter);
        Keyboard.Type(LateValue);
        app.WaitUntil(
            () => ValueNames(app) is var names && names.Contains(LateValue) && !names.Contains(EarlyValue),
            "the filter leaves only the values that match");

        Keyboard.Type(VirtualKeyShort.ESCAPE);
        app.WaitUntil(() => ValueNames(app).Contains(EarlyValue), "Esc brings every value back");
        Assert.Empty(filter.AsTextBox().Text);
    }

    [Fact]
    public void ValueHeader_Click_SortsAndSaysSo()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(@"HKCU\Control Panel\Desktop");
        app.WaitUntil(() => ValueNames(app).Contains(EarlyValue), $"the value {EarlyValue} shows");
        Assert.Equal("Name, sorted ascending", app.FindById("ValueHeaderName").Name);

        app.FindById("ValueHeaderName").AsButton().Invoke();
        app.WaitUntil(() => app.FindById("ValueHeaderName").Name == "Name, sorted descending", "the header says the order");

        // The default value's row stays first.
        app.WaitUntil(
            () => ValueNames(app) is [_, var second, var third, ..] && StringComparer.OrdinalIgnoreCase.Compare(second, third) > 0,
            "the values are in descending order");

        app.FindById("ValueHeaderType").AsButton().Invoke();
        app.WaitUntil(() => app.FindById("ValueHeaderType").Name == "Type, sorted ascending", "the list is sorted by type");
        Assert.Equal("Name", app.FindById("ValueHeaderName").Name);
    }

    [Fact]
    public void Splitter_ArrowKey_ChangesTheTreeWidth_AndRestartKeepsIt()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        var splitter = app.FindById("TreeSplitter");
        var before = splitter.Patterns.RangeValue.Pattern.Value.Value;
        Assert.Equal(before, app.FindById("RegistryTree").BoundingRectangle.Width, tolerance: 1);

        app.FocusOn(splitter);
        Keyboard.Type(VirtualKeyShort.RIGHT);
        app.WaitUntil(() => WidthOfTree(app) == before + 16, "Right makes the tree 16 wider");
        app.WaitUntil(
            () => Math.Abs(app.FindById("RegistryTree").BoundingRectangle.Width - (before + 16)) <= 1, "the tree shows its new width");

        app.Restart();
        app.WaitUntil(() => WidthOfTree(app) == before + 16, "the tree is as wide as it was");
    }

    private static double WidthOfTree(AppSession app) => app.FindById("TreeSplitter").Patterns.RangeValue.Pattern.Value.Value;

    // A row's name is the key's, then its badges.
    private static string NameOf(AutomationElement row) => row.Name.Split(", ")[0];

    private static AutomationElement[] Rows(AppSession app, string list, ControlType type) =>
        app.Window.FindFirstDescendant(cf => cf.ByAutomationId(list)) is { } found
            ? found.FindAllDescendants(cf => cf.ByControlType(type))
            : [];

    private static List<string> KeyNames(AppSession app) => [.. Rows(app, "RegistryTree", ControlType.TreeItem).Select(NameOf)];

    private static List<string> ValueNames(AppSession app) => [.. Rows(app, "ValueList", ControlType.ListItem).Select(NameOf)];

    private static AutomationElement Key(AppSession app, string name) =>
        app.WaitFor(
            () => Rows(app, "RegistryTree", ControlType.TreeItem).FirstOrDefault(row => NameOf(row) == name), $"the tree shows {name}");

    private static ExpandCollapseState StateOf(AutomationElement row) =>
        row.Patterns.ExpandCollapse.Pattern.ExpandCollapseState.Value;

    private static (int Level, int Position, int Count) PlaceOf(AutomationElement row) =>
        (row.Properties.Level.Value, row.Properties.PositionInSet.Value, row.Properties.SizeOfSet.Value);

    // The key whose row has the keyboard, or null when something else has it.
    private static string? FocusedKey(AppSession app) =>
        app.Automation.FocusedElement() is { ControlType: ControlType.TreeItem } row ? NameOf(row) : null;
}
