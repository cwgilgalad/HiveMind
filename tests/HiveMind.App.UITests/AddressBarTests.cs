using System.Text;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using static HiveMind.App.UITests.KeyView;

namespace HiveMind.App.UITests;

// The address bar and the inspector, and the export through the system's save dialog, driven as a user
// or assistive technology drives them. The tests only read the live registry.
public sealed class AddressBarTests
{
    private const string DesktopKey = @"HKCU\Control Panel\Desktop";
    private const string DesktopPath = @"HKEY_CURRENT_USER\Control Panel\Desktop";

    [Fact]
    public void Launch_ShowsTheAddressBarAndTheInspector()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);

        app.WaitUntil(() => Address(app).AsTextBox().Text == DesktopKey, "the address box holds the key's path");
        Assert.Equal(ControlType.Edit, Address(app).ControlType);
        Assert.Equal("Address", Address(app).Name);
        app.WaitUntil(
            () => Levels(app) is ["This PC", "HKCU", "Control Panel", "Desktop"], "the breadcrumbs show the key's levels");

        var inspector = app.FindById("InspectorPane");
        Assert.False(inspector.IsOffscreen);
        Assert.Equal(ToggleState.On, InspectorState(app));
        app.WaitUntil(
            () => TextsOf(app.FindById("InspectorPane")) is var texts
                && texts.Contains(DesktopPath)
                && texts.Any(text => text.StartsWith("Values: ", StringComparison.Ordinal))
                && texts.Any(text => text.StartsWith("Data size in bytes: ", StringComparison.Ordinal)),
            "the inspector describes the key");
    }

    [Fact]
    public void AddressBox_CurrentVersionPath_ShowsItsValues()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start();

        app.FocusOn(Address(app));
        Keyboard.Type(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        Keyboard.Type(VirtualKeyShort.ENTER);

        app.WaitUntil(() => ValueNames(app).Contains("ProductName"), "the value ProductName shows");
        app.WaitUntil(() => FocusedKey(app) == "CurrentVersion", "the keyboard goes to the key in the tree");
        app.WaitUntil(() => Levels(app) is [.., "CurrentVersion"], "the breadcrumbs come back with the new key");
    }

    [Fact]
    public void AddressBox_NotAPath_KeepsTheTextAndShowsANotice()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);
        app.WaitUntil(() => Address(app).AsTextBox().Text == DesktopKey, "the address box holds the key's path");

        app.OpenMenu("Go");
        app.Choose("Address bar");
        app.WaitUntil(() => Address(app).Properties.HasKeyboardFocus.ValueOrDefault, "the command gives the address box the keyboard");
        Keyboard.Type("not a path");
        Keyboard.Type(VirtualKeyShort.ENTER);

        app.Find("the notice", cf => cf.ByName("Not a registry path"));
        Assert.Equal("not a path", Address(app).AsTextBox().Text);
        Assert.True(Address(app).Properties.HasKeyboardFocus.Value);

        Keyboard.Type(VirtualKeyShort.ESCAPE);
        app.WaitUntil(() => Address(app).AsTextBox().Text == DesktopKey, "Esc puts the key's path back");
        app.WaitUntil(() => FocusedKey(app) == "Desktop", "Esc gives the tree the keyboard");
    }

    [Fact]
    public void Breadcrumb_Click_GoesToThatKey()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);

        Level(app, "Control Panel").AsButton().Invoke();

        app.WaitUntil(() => app.TabNames.Contains("Control Panel"), "the tab goes to Control Panel");
        app.WaitUntil(() => Levels(app) is [.., "HKCU", "Control Panel"], "the breadcrumbs end at Control Panel");
    }

    [Fact]
    public void BreadcrumbSiblings_ListTheKeysBesideIt_AndGoToOne()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);

        Level(app, "Keys next to Desktop").AsButton().Invoke();
        app.WaitUntil(
            () => Siblings(app).FirstOrDefault(row => row.Name == "Desktop")?.Patterns.SelectionItem.Pattern.IsSelected.Value == true,
            "the list marks the key itself");
        Siblings(app).Single(row => row.Name == "Colors").Click();

        app.WaitUntil(() => app.TabNames.Contains("Colors"), "the tab goes to Colors");
        app.WaitUntil(() => Levels(app) is [.., "Control Panel", "Colors"], "the breadcrumbs end at Colors");
    }

    [Fact]
    public void CtrlI_TogglesTheInspector()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);
        app.FindById("InspectorPane");

        app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_I);
        app.WaitUntil(() => !ShowsInspector(app), "Ctrl+I hides the inspector");
        app.WaitUntil(() => InspectorState(app) == ToggleState.Off, "the button says that the inspector is hidden");

        app.FindById("InspectorToggle").Patterns.Toggle.Pattern.Toggle();
        app.WaitUntil(() => ShowsInspector(app), "the button shows the inspector");
        app.WaitUntil(() => InspectorState(app) == ToggleState.On, "the button says that the inspector shows");

        app.OpenMenu("View");
        app.Choose("Inspector");
        app.WaitUntil(() => !ShowsInspector(app), "the menu hides the inspector");
        app.WaitUntil(() => InspectorState(app) == ToggleState.Off, "the button follows the menu");
    }

    [Fact]
    public void ExportAs_RegFile_SavesThroughTheSystemDialog()
    {
        PublishFolder.SkipUnlessSet();
        using var app = AppSession.Start(DesktopKey);
        app.WaitUntil(() => app.TabNames.Contains("Desktop"), "a tab named Desktop shows");
        var folder = Directory.CreateTempSubdirectory("HiveMind.UITests.");
        try
        {
            var file = Path.Combine(folder.FullName, "desktop.reg");
            app.OpenMenu("File", "Export as");
            app.Choose("Registry file (.reg)...");

            // The control ids of the common item dialog: 1001 is the file name's box and 1 the Save button.
            var name = app.Find("the save dialog's file name", cf => cf.ByAutomationId("1001").And(cf.ByControlType(ControlType.Edit)));
            // Typed, as a user does: the dialog doesn't notice a text that UI Automation sets.
            app.FocusOn(name);
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
            Keyboard.Type(file);
            app.WaitUntil(() => name.AsTextBox().Text == file, "the dialog holds the file's name");
            app.Find("the dialog's Save button", cf => cf.ByAutomationId("1").And(cf.ByControlType(ControlType.Button))).AsButton().Invoke();

            app.Find("the notice", cf => cf.ByName("Export finished"));
            var bytes = File.ReadAllBytes(file);
            Assert.Equal(Encoding.Unicode.GetPreamble(), bytes[..2]);
            var text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            Assert.StartsWith("Windows Registry Editor Version 5.00\r\n", text, StringComparison.Ordinal);
            Assert.Contains($"[{DesktopPath}]", text, StringComparison.Ordinal);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // Found each time: the box and what lies over it take turns.
    private static AutomationElement Address(AppSession app) => app.FindById("AddressBox");

    private static AutomationElement[] LevelButtons(AppSession app) =>
        app.Window.FindFirstDescendant(cf => cf.ByAutomationId("Breadcrumbs")) is { } strip
            ? strip.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
            : [];

    // The levels that show, without the buttons between them that list the keys beside one.
    private static List<string> Levels(AppSession app) =>
        [.. LevelButtons(app).Select(button => button.Name).Where(name => !name.StartsWith("Keys next to ", StringComparison.Ordinal))];

    private static AutomationElement Level(AppSession app, string name) =>
        app.WaitFor(() => LevelButtons(app).FirstOrDefault(button => button.Name == name), $"the breadcrumbs show {name}");

    private static AutomationElement[] Siblings(AppSession app) =>
        app.FindAll(cf => cf.ByAutomationId("SiblingList")) is [var list, ..]
            ? list.FindAllDescendants(cf => cf.ByControlType(ControlType.ListItem))
            : [];

    private static List<string> TextsOf(AutomationElement pane) =>
        [.. pane.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(text => text.Name)];

    private static bool ShowsInspector(AppSession app) => app.FindAll(cf => cf.ByAutomationId("InspectorPane")).Count > 0;

    private static ToggleState InspectorState(AppSession app) =>
        app.FindById("InspectorToggle").Patterns.Toggle.Pattern.ToggleState.Value;
}
