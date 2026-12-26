using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Capturing;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace HiveMind.App.UITests;

// The window, driven as a user or assistive technology drives it. The tests only read the live
// registry. The runner may be elevated or not, and notices may be showing.
public sealed class MainWindowTests
{
    private const string DesktopKey = @"HKCU\Control Panel\Desktop";

    // On every Windows: a key with many values, and one whose path is wider than the window.
    private const string StartKey = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string DeepKey = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    private static readonly string[] _menus = ["File", "Edit", "View", "Go", "Favorites", "Tools", "Help"];

    private static readonly string[] _laterItems =
        ["Find...", "New", "Delete", "Rename", "Permissions...", "Load Hive...", "Run as administrator"];

    [Fact]
    public void Launch_ShowsTabStripMenuBarNavigationPaneAndStatusBar()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        Assert.Equal("HiveMind", app.Window.Title);
        Assert.All(["TabStrip", "MenuBar", "NavigationPane", "StatusBar"], id => Assert.False(app.FindById(id).IsOffscreen, id));
        Assert.Equal(["This PC"], app.TabNames);
    }

    [Fact]
    public void MenuBar_IsFileEditViewGoFavoritesToolsHelp()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        Assert.Equal(_menus, MenuItemsOf(app.FindById("MenuBar")));
    }

    [Fact]
    public void Menus_HoldNoLaterMilestoneItem()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        var names = new List<string>();
        foreach (var menu in _menus)
        {
            app.OpenMenu(menu);
            var items = app.WaitFor(() => OpenItems(app) is { Count: > 0 } open ? open : null, $"the menu {menu} shows its items");
            names.AddRange(items.Select(item => item.Name));
            foreach (var submenu in items.Where(item => item.Patterns.ExpandCollapse.IsSupported).Select(item => item.Name).ToList())
            {
                app.Expand(submenu);
                names.AddRange(app.WaitFor(
                    () => OpenItems(app) is var open && open.Count > items.Count ? open : null, $"the submenu {submenu} shows its items")
                    .Select(item => item.Name));
                app.Collapse(submenu);
                app.WaitUntil(() => OpenItems(app).Count == items.Count, $"the submenu {submenu} closes");
            }

            app.Collapse(menu);
            app.WaitUntil(() => OpenItems(app).Count == 0, $"the menu {menu} closes");
        }

        // Guards the scan: one item of a menu and one of a submenu.
        Assert.Contains("New tab", names);
        Assert.Contains("Dark", names);
        Assert.DoesNotContain(names, name => _laterItems.Contains(name, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("Phase", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DisabledItem_ReadsAsDisabled_WithTheReason()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        app.OpenMenu("Edit");
        var copyPath = app.FindMenuItem("Copy path");
        app.WaitUntil(() => !copyPath.IsEnabled, "Copy path reads as disabled at This PC");
        Assert.Equal("Open a key first.", copyPath.HelpText);
    }

    [Fact]
    public void CtrlT_OpensATab_CtrlW_ClosesIt()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        app.WaitUntil(() => app.Tabs().Count == 1, "one tab shows");

        app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_T);
        app.WaitUntil(() => app.Tabs().Count == 2, "Ctrl+T opens a tab");

        app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        app.WaitUntil(() => app.Tabs().Count == 1, "Ctrl+W closes a tab");
    }

    [Fact]
    public void CommandLinePath_OpensItInANewTab()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);

        app.WaitUntil(() => app.TabNames.Contains("Desktop"), "a tab named Desktop shows");
    }

    [Fact]
    public void Relaunch_RestoresTabsAndKeys()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);
        app.WaitUntil(() => app.TabNames.Contains("Desktop"), "a tab named Desktop shows");
        app.OpenMenu("File");
        app.Choose("New tab");
        app.WaitUntil(() => app.Tabs().Count == 2, "a second tab shows");
        app.Tabs().Single(tab => tab.Name == "Desktop").Patterns.SelectionItem.Pattern.Select();
        app.WaitUntil(() => AddressOf(app) == DesktopKey, "the tab named Desktop is active");
        var tabs = app.TabNames;

        app.Restart();
        app.WaitUntil(() => app.TabNames.SequenceEqual(tabs), "both tabs are back");
        app.WaitUntil(() => AddressOf(app) == DesktopKey, "the active tab has its key's path");
        app.WaitUntil(() => KeyView.ValueNames(app).Count > 1, "the key's values show");
        app.WaitUntil(
            () => KeyView.Key(app, "Desktop").Patterns.SelectionItem.Pattern.IsSelected.Value, "the tree has the key selected");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TabMenu_MoveToNewWindow_OpensASecondWindow_AndBothCloseCleanly(bool closeTheFirstFirst)
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);
        app.WaitUntil(() => app.TabNames.Contains("Desktop"), "a tab named Desktop shows");
        app.OpenMenu("File");
        app.Choose("New tab");
        app.WaitUntil(() => app.Tabs().Count == 2, "a second tab shows");

        app.Window.SetForeground();
        app.Tabs().Single(tab => tab.Name == "Desktop").RightClick();
        app.Choose("Move to a new window");
        app.WaitUntil(() => app.Windows().Count == 2, "a second window shows");
        app.WaitUntil(() => app.TabNames is ["This PC"], "the tab left the first window");
        var second = app.Windows().Single(window => !window.Equals(app.Window));
        app.WaitUntil(
            () => second.FindFirstDescendant(cf => cf.ByControlType(ControlType.TabItem).And(cf.ByName("Desktop"))) is not null,
            "the second window shows the tab");

        var (sooner, later) = closeTheFirstFirst ? (app.Window, second) : (second, app.Window);
        sooner.Close();
        app.WaitUntil(() => app.Windows().Count == 1, "one window closes");
        Assert.True(app.IsRunning);
        later.Close();
        app.WaitForCleanExit();
    }

    [Fact]
    public void SecondStart_SaysHiveMindIsAlreadyOpen_AndTheFirstGoesOn()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        app.FindById("TabStrip");

        using (var second = AppSession.StartAnother())
        {
            second.FindById("StartProblem");
            second.Find("the heading", cf => cf.ByName("HiveMind is already open"));
            second.Find("the Close button", cf => cf.ByAutomationId("StartProblemClose")).AsButton().Invoke();
            second.WaitForCleanExit();
        }

        Assert.True(app.IsRunning);
        app.OpenMenu("File");
        app.Choose("New tab");
        app.WaitUntil(() => app.Tabs().Count == 2, "the first HiveMind opens a tab");
    }

    [Fact]
    public void StartProblem_ClosedFromTheTitleBar_EndsTheProcess()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        using var second = AppSession.StartAnother();
        second.FindById("StartProblem");

        second.Window.Close();

        second.WaitForCleanExit();
        Assert.True(app.IsRunning);
    }

    [Fact]
    public void DarkTheme_AppliesWithoutARestart()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();
        app.Window.SetForeground();

        app.OpenMenu("View", "Theme");
        app.Choose("Light");
        app.WaitUntil(() => Brightness(app) > 0.7, "the menu bar gets light");

        app.OpenMenu("View", "Theme");
        app.Choose("Dark");
        app.WaitUntil(() => Brightness(app) < 0.4, "the menu bar gets dark");
    }

    // Pictures for a person to look at; CI keeps them. The test only checks that there is something on them.
    [Fact]
    public void Screens_ForReview()
    {
        PublishFolder.SkipUnlessSet();
        Assert.SkipUnless(AppSession.ScreenshotFolder is not null, $"Needs {AppSession.ScreenshotVariable}");
        using var app = AppSession.Start(StartKey);
        app.WaitUntil(() => app.TabNames.Contains("CurrentVersion"), "a tab named CurrentVersion shows");
        app.Find("the value ProductName", cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName("ProductName", PropertyConditionFlags.MatchSubstring)));
        app.Window.SetForeground();
        var usual = app.Window.BoundingRectangle.Size;

        var files = new List<string?>();
        foreach (var theme in new[] { "Light", "Dark" })
        {
            app.OpenMenu("View", "Theme");
            app.Choose(theme);
            app.WaitUntil(() => theme == "Light" ? Brightness(app) > 0.7 : Brightness(app) < 0.4, $"the menu bar shows the {theme} theme");
            files.Add(app.Save($"{theme}-default"));

            Resize(app, 640, 400);
            files.Add(app.Save($"{theme}-smallest"));

            Resize(app, usual.Width, usual.Height);

            // More levels than fit, then the keys beside one, then the box with its suggestions.
            GoTo(app, DeepKey);
            files.Add(app.Save($"{theme}-long-path"));
            app.FindById("BreadcrumbsHidden").AsButton().Invoke();
            app.FindMenuItem("HKLM");
            files.Add(app.Save($"{theme}-long-path-hidden"));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            app.WaitUntil(
                () => app.FindAll(cf => cf.ByControlType(ControlType.MenuItem).And(cf.ByName("HKLM"))).Count == 0,
                "the menu closes");

            GoTo(app, StartKey);
            app.Find("the button for the keys beside it", cf => cf.ByName("Keys next to CurrentVersion")).AsButton().Invoke();
            app.WaitUntil(
                () => app.FindById("SiblingList").FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem)).Length > 0, "the list fills");
            files.Add(app.Save($"{theme}-siblings"));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            app.WaitUntil(() => app.FindAll(cf => cf.ByAutomationId("SiblingList")).Count == 0, "the list closes");

            app.FocusOn(app.FindById("AddressBox"));
            Keyboard.Type(@"HKLM\SOFTWARE\Microsoft\W");
            app.Find(
                "a suggestion",
                cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName(@"SOFTWARE\Microsoft\Windows NT", PropertyConditionFlags.MatchSubstring)));
            files.Add(app.Save($"{theme}-suggestions"));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            app.WaitUntil(() => KeyView.FocusedKey(app) == "CurrentVersion", "Esc gives the tree the keyboard");

            // Suggestions that are wider than the box.
            Resize(app, 640, 400);
            app.FocusOn(app.FindById("AddressBox"));
            Keyboard.Type(DeepKey[..^2]);
            app.Find(
                "the long suggestion",
                cf => cf.ByControlType(ControlType.ListItem).And(cf.ByName(DeepKey, PropertyConditionFlags.IgnoreCase)));
            files.Add(app.Save($"{theme}-smallest-suggestions"));
            Keyboard.Type(VirtualKeyShort.ESCAPE);
            app.WaitUntil(() => KeyView.FocusedKey(app) == "CurrentVersion", "Esc gives the tree the keyboard again");
            Resize(app, usual.Width, usual.Height);
        }

        app.OpenMenu("View");
        app.Choose("Expert mode");
        app.FindById("ValueHeaderSize");

        // Without the inspector there is room for the data at this size.
        app.OpenMenu("View");
        app.Choose("Inspector");
        app.WaitUntil(() => app.FindAll(cf => cf.ByAutomationId("InspectorSplitter")).Count == 0, "the inspector is hidden");
        files.Add(app.Save("Dark-expert"));

        app.FindById("ValueColumns").AsButton().Invoke();
        app.FindMenuItem("Reset all widths");
        files.Add(app.Save("Dark-expert-columns"));

        Assert.All(files, file =>
        {
            using var picture = new Bitmap(file!);
            Assert.True(ColorsIn(picture) > 1, $"{file} is blank");
        });
    }

    // Resizes the window, and waits until what is in it has followed: the inspector's button is at the right edge.
    private static void Resize(AppSession app, int width, int height)
    {
        app.Window.Patterns.Transform.Pattern.Resize(width, height);
        app.WaitUntil(
            () => app.Window.BoundingRectangle is var window
                && window.Width == width
                && Math.Abs(window.Right - app.FindById("InspectorToggle").BoundingRectangle.Right) < 40,
            $"the window is {width} wide");
    }

    // Goes to a key through the address box.
    private static void GoTo(AppSession app, string path)
    {
        app.FocusOn(app.FindById("AddressBox"));
        Keyboard.Type(path);
        Keyboard.Type(VirtualKeyShort.ENTER);
        var name = path[(path.LastIndexOf('\\') + 1)..];
        app.WaitUntil(() => KeyView.FocusedKey(app) == name, $"the tree shows {name}");
        app.WaitUntil(() => KeyView.ValueNames(app).Count > 0, $"the values of {name} show");
    }

    private static string AddressOf(AppSession app) => app.FindById("AddressBox").AsTextBox().Text;

    private static List<string> MenuItemsOf(AutomationElement menuBar) =>
        [.. menuBar.FindAllDescendants(cf => cf.ByControlType(ControlType.MenuItem)).Select(item => item.Name)];

    // The items of the menus open now: every menu item that isn't in a menu bar. The window has two of
    // those, its own and the title bar's, which holds the system menu.
    private static List<AutomationElement> OpenItems(AppSession app) =>
        [.. app.FindAll(cf => cf.ByControlType(ControlType.MenuItem)).Where(item => item.Parent.ControlType != ControlType.MenuBar)];

    private static int ColorsIn(Bitmap picture) =>
        (from x in Enumerable.Range(0, picture.Width / 4)
         from y in Enumerable.Range(0, picture.Height / 4)
         select picture.GetPixel(x * 4, y * 4)).Distinct().Count();

    // The mean brightness of the menu bar's pixels on screen, from 0 to 1.
    private static double Brightness(AppSession app)
    {
        using var image = Capture.Element(app.FindById("MenuBar"));
        var bitmap = image.Bitmap;
        var total = 0.0;
        var count = 0;
        for (var x = 0; x < bitmap.Width; x += 4)
        {
            for (var y = 0; y < bitmap.Height; y += 4)
            {
                total += bitmap.GetPixel(x, y).GetBrightness();
                count++;
            }
        }

        return total / count;
    }
}
