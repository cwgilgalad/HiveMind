using System.Globalization;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing;

namespace HiveMind.Core.Tests.Storage;

public sealed class SessionStoreTests
{
    private static readonly WindowLayout _layout = new(1280, 800, 320, 360, Maximized: false);

    private static string SessionFile(TempDirectory dir) => Path.Combine(dir.Path, "session.json");

    private static string[] History(int count) =>
        [.. Enumerable.Range(0, count).Select(i => @"HKEY_LOCAL_MACHINE\SOFTWARE\Key" + i.ToString(CultureInfo.InvariantCulture))];

    [Fact]
    public void Session_SaveThenLoad_RoundTrips()
    {
        // Tabs and PathHistory compare as sequences, not by record equality.
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        var saved = new SessionState(
            1,
            [
                new TabState(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", RegistryBitness.Bits64, "Version"),
                new TabState(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", RegistryBitness.Bits32, null),
                new TabState(@"HKEY_CURRENT_USER\Software", RegistryBitness.Bits64, ""),
            ],
            ActiveTab: 1,
            new WindowLayout(1440.5, 900, 300.25, 380, Maximized: true),
            [@"HKEY_CURRENT_USER\Software", @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso"]);
        store.Save(saved);
        var loaded = store.Load();
        Assert.NotNull(loaded);
        Assert.Equal(saved.SchemaVersion, loaded.SchemaVersion);
        Assert.Equal(saved.Tabs, loaded.Tabs);
        Assert.Equal(saved.ActiveTab, loaded.ActiveTab);
        Assert.Equal(saved.Layout, loaded.Layout);
        Assert.Equal(saved.PathHistory, loaded.PathHistory);
        Assert.Null(store.LastLoadProblem);
    }

    [Fact]
    public void Session_NoFile_ReturnsNullWithoutAProblem()
    {
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        Assert.Null(store.Load());
        Assert.Null(store.LastLoadProblem);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"SchemaVersion\": 1, \"Tabs\": [")]
    [InlineData("{ \"SchemaVersion\": 2, \"Tabs\": [], \"ActiveTab\": 0, \"Layout\": { \"Width\": 1, \"Height\": 1, \"TreeWidth\": 1, \"InspectorWidth\": 1, \"Maximized\": false }, \"PathHistory\": [] }")]
    [InlineData("{ \"SchemaVersion\": 1, \"Tabs\": [], \"ActiveTab\": 0, \"PathHistory\": [] }")]
    [InlineData("{ \"SchemaVersion\": 1, \"Tabs\": [ { \"Path\": \"HKLM\\\\SOFTWARE\", \"Bitness\": \"Bits16\" } ], \"ActiveTab\": 0, \"Layout\": { \"Width\": 1, \"Height\": 1, \"TreeWidth\": 1, \"InspectorWidth\": 1, \"Maximized\": false }, \"PathHistory\": [] }")]
    [InlineData("{ \"SchemaVersion\": 1, \"Tabs\": [ null ], \"ActiveTab\": 0, \"Layout\": { \"Width\": 1, \"Height\": 1, \"TreeWidth\": 1, \"InspectorWidth\": 1, \"Maximized\": false }, \"PathHistory\": [] }")]
    public void Session_CorruptFile_ReturnsNullAndKeepsCopy(string content)
    {
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        File.WriteAllText(SessionFile(dir), content);
        Assert.Null(store.Load());
        Assert.Single(Directory.GetFiles(dir.Path, "session.json.corrupt-*"));
        Assert.NotNull(store.LastLoadProblem);
    }

    [Fact]
    public void Session_PathHistory_KeepsAtMost50()
    {
        // Most recent first, so the first 50 are the ones kept (R143).
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        var history = History(60);
        store.Save(new SessionState(1, [], 0, _layout, history));
        var loaded = store.Load();
        Assert.NotNull(loaded);
        Assert.Equal(history.Take(50), loaded.PathHistory);
        Assert.DoesNotContain(history[50], File.ReadAllText(SessionFile(dir)), StringComparison.Ordinal);
    }

    [Fact]
    public void Session_HandEditedFile_DropsBadTabsKeepsTheActiveOneAndTrimsHistory()
    {
        // R143: a tab whose Path doesn't parse is dropped, ActiveTab follows its tab, and Load
        // keeps the first 50 history entries even when the file holds more.
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        var history = string.Join(", ", History(55).Select(p => "\"" + p.Replace(@"\", @"\\", StringComparison.Ordinal) + "\""));
        File.WriteAllText(SessionFile(dir), $$"""
            {
              "SchemaVersion": 1,
              "Tabs": [
                { "Path": "not a registry path", "Bitness": "Bits64", "SelectedValue": null },
                { "Path": "HKLM\\SOFTWARE", "Bitness": "Bits64", "SelectedValue": null },
                { "Path": "C:\\Windows", "Bitness": "Bits64", "SelectedValue": null },
                { "Path": "HKCU\\Software", "Bitness": "Bits32", "SelectedValue": "Name" }
              ],
              "ActiveTab": 3,
              "Layout": { "Width": 1280, "Height": 800, "TreeWidth": 320, "InspectorWidth": 360, "Maximized": false },
              "PathHistory": [ {{history}} ]
            }
            """);
        var loaded = store.Load();
        Assert.NotNull(loaded);
        Assert.Equal(
            [new TabState(@"HKLM\SOFTWARE", RegistryBitness.Bits64, null), new TabState(@"HKCU\Software", RegistryBitness.Bits32, "Name")],
            loaded.Tabs);
        Assert.Equal(1, loaded.ActiveTab);
        Assert.Equal(History(50), loaded.PathHistory);
        Assert.Null(store.LastLoadProblem);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(9, 1)]
    [InlineData(-4, 0)]
    public void Session_ActiveTab_MovesToTheNextTabThatIsLeftAndStaysInRange(int saved, int expected)
    {
        // Tabs 0 and 2 survive; tab 1 does not parse, so an ActiveTab of 1 or 2 means the old tab 2.
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        File.WriteAllText(SessionFile(dir), SessionJson(saved, "HKLM", "nowhere", "HKCU"));
        Assert.Equal(expected, store.Load()!.ActiveTab);
    }

    [Fact]
    public void Session_NoTabLeft_ActiveTabIsZero()
    {
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        File.WriteAllText(SessionFile(dir), SessionJson(3, "nowhere"));
        var loaded = store.Load();
        Assert.NotNull(loaded);
        Assert.Empty(loaded.Tabs);
        Assert.Equal(0, loaded.ActiveTab);
    }

    [Fact]
    public void Session_Save_DataRootMissing_CreatesIt()
    {
        using var dir = new TempDirectory();
        var root = Path.Combine(dir.Path, "HiveMind");
        new SessionStore(root).Save(new SessionState(1, [], 0, _layout, []));
        Assert.True(File.Exists(Path.Combine(root, "session.json")));
    }

    private static string SessionJson(int activeTab, params string[] tabPaths)
    {
        var tabs = string.Join(", ", tabPaths.Select(p => $$"""{ "Path": "{{p}}", "Bitness": "Bits64", "SelectedValue": null }"""));
        return $$"""
            { "SchemaVersion": 1, "Tabs": [ {{tabs}} ], "ActiveTab": {{activeTab}},
              "Layout": { "Width": 1, "Height": 1, "TreeWidth": 1, "InspectorWidth": 1, "Maximized": false },
              "PathHistory": [] }
            """;
    }

    [Fact]
    public void Load_ThisPcTab_IsKept()
    {
        // A tab at This PC has no key, so its path is empty; the active tab still points at it.
        using var dir = new TempDirectory();
        var store = new SessionStore(dir.Path);
        var thisPc = new TabState(string.Empty, RegistryBitness.Bits32, null);
        var contoso = new TabState(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", RegistryBitness.Bits64, null);
        store.Save(new SessionState(1, [new TabState("not a path", RegistryBitness.Bits64, null), contoso, thisPc], 2, _layout, []));

        var loaded = store.Load();

        Assert.NotNull(loaded);
        Assert.Equal([contoso, thisPc], loaded.Tabs);
        Assert.Equal(1, loaded.ActiveTab);
    }
}
