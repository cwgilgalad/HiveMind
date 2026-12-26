using HiveMind.Core.Storage;
using HiveMind.Testing;

namespace HiveMind.Core.Tests.Storage;

public sealed class FavoritesStoreTests
{
    private const string Contoso = @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso";

    private static Favorite F(string id, int? hotkey = null, string path = Contoso) =>
        new(id, "Favorite " + id, path, Folder: null, Note: null, Color: null, hotkey);

    private static string FavoritesFile(TempDirectory dir) => Path.Combine(dir.Path, "favorites.json");

    [Fact]
    public void Favorites_DuplicateHotkeys_RejectedOnSave()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        Assert.Throws<ArgumentException>(() => favorites.Save([F("a", hotkey: 1), F("b", hotkey: 1)]));
        Assert.False(File.Exists(FavoritesFile(dir)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void Favorites_HotkeyOutOfRange_Rejected(int hotkey)
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        Assert.Throws<ArgumentException>(() => favorites.Save([F("a", hotkey)]));
    }

    [Theory]
    [InlineData("", "Run", Contoso)]
    [InlineData("a", "", Contoso)]
    [InlineData("a", "Run", "")]
    public void Favorites_EmptyIdNameOrPath_RejectedOnSave(string id, string name, string path)
    {
        // R142.
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        Assert.Throws<ArgumentException>(() => favorites.Save([new Favorite(id, name, path, null, null, null, null)]));
    }

    [Fact]
    public void Favorites_DuplicateIds_RejectedOnSave()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        Assert.Throws<ArgumentException>(() => favorites.Save([F("a"), F("a")]));
    }

    [Fact]
    public void Favorites_SaveThenLoad_RoundTrips()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        IReadOnlyList<Favorite> saved =
        [
            new("a", "Run at sign-in", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "Startup", "Checked weekly", "#C42B1C", 1),
            F("b", hotkey: 9),
            F("c"),
        ];
        favorites.Save(saved);
        Assert.Equal(saved, favorites.Load());
        Assert.Null(favorites.LastLoadProblem);
    }

    [Fact]
    public void Favorites_NoFile_LoadsEmptyWithoutAProblem()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        Assert.Empty(favorites.Load());
        Assert.Null(favorites.LastLoadProblem);
    }

    [Fact]
    public void Favorites_ExportThenImport_RoundTrips()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        IReadOnlyList<Favorite> exported =
        [
            new("a", "Run at sign-in", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "Startup", "Checked weekly", "#C42B1C", 1),
            F("b", hotkey: 2),
        ];
        Assert.Equal(exported, favorites.ImportJson(favorites.ExportJson(exported)));
        Assert.False(File.Exists(FavoritesFile(dir)));
    }

    [Fact]
    public void Favorites_ImportJson_SkipsEntriesWhosePathDoesNotParse()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        var json = favorites.ExportJson([F("a"), F("b", path: @"C:\Windows\notepad.exe"), F("c")]);
        Assert.Equal(["a", "c"], favorites.ImportJson(json).Select(f => f.Id));
    }

    [Fact]
    public void Favorites_ExportThenImport_KeepsWhiteSpaceAtTheEndOfAPath()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        var saved = F("a", path: Contoso + ' ');
        Assert.Equal(saved, Assert.Single(favorites.ImportJson(favorites.ExportJson([saved]))));
    }

    [Fact]
    public void Favorites_ImportJson_RepairsWhatSaveWouldReject()
    {
        // The input is untrusted; the result is a list Save accepts (R142).
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        const string Json = """
            {
              "SchemaVersion": 1,
              "Favorites": [
                { "Id": "a", "Name": "One", "Path": "HKLM\\SOFTWARE\\Contoso", "Hotkey": 1 },
                { "Id": "a", "Name": "", "Path": "reg query \"HKCU\\Software\\Contoso\" /v Setting", "Hotkey": 1 },
                { "Id": "", "Name": "Three", "Path": "HKEY_USERS\\.DEFAULT", "Hotkey": 12 },
                null
              ]
            }
            """;
        var imported = favorites.ImportJson(Json);
        Assert.Collection(
            imported,
            f => Assert.Equal(new Favorite("a", "One", Contoso, null, null, null, 1), f),
            f =>
            {
                Assert.Matches("^[0-9a-f]{32}$", f.Id);
                Assert.Equal("Contoso", f.Name);
                Assert.Equal(@"HKEY_CURRENT_USER\Software\Contoso", f.Path);
                Assert.Null(f.Hotkey);
            },
            f =>
            {
                Assert.Matches("^[0-9a-f]{32}$", f.Id);
                Assert.Equal("Three", f.Name);
                Assert.Equal(@"HKEY_USERS\.DEFAULT", f.Path);
                Assert.Null(f.Hotkey);
            });
        Assert.NotEqual(imported[1].Id, imported[2].Id);
        favorites.Save(imported);
        Assert.Equal(imported, favorites.Load());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{ \"SchemaVersion\": 1 }")]
    [InlineData("{ \"SchemaVersion\": 2, \"Favorites\": [] }")]
    public void Favorites_ImportJson_NotAFavoritesFile_ThrowsFormatException(string json)
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        var ex = Assert.Throws<FormatException>(() => favorites.ImportJson(json));
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [Fact]
    public void Favorites_CorruptFile_KeepsCopyAndReturnsEmpty()
    {
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        File.WriteAllText(FavoritesFile(dir), "{ \"SchemaVersion\": 1, \"Favorites\": [");
        Assert.Empty(favorites.Load());
        Assert.Single(Directory.GetFiles(dir.Path, "favorites.json.corrupt-*"));
        Assert.NotNull(favorites.LastLoadProblem);
    }

    [Theory]
    [InlineData("""{ "SchemaVersion": 1, "Favorites": [ { "Id": "a", "Name": "A", "Path": "HKLM\\SOFTWARE", "Hotkey": 3 }, { "Id": "b", "Name": "B", "Path": "HKLM\\SOFTWARE", "Hotkey": 3 } ] }""")]
    [InlineData("""{ "SchemaVersion": 1, "Favorites": [ { "Id": "a", "Name": "A", "Path": "HKLM\\SOFTWARE", "Hotkey": 0 } ] }""")]
    [InlineData("""{ "SchemaVersion": 1, "Favorites": [ { "Name": "A", "Path": "HKLM\\SOFTWARE" } ] }""")]
    [InlineData("""{ "SchemaVersion": 1, "Favorites": [ null ] }""")]
    [InlineData("""{ "SchemaVersion": 1 }""")]
    public void Favorites_FileThatSaveWouldReject_IsKeptAsCorrupt(string content)
    {
        // Load applies Save's checks (R142); a failure is damage (R141).
        using var dir = new TempDirectory();
        var favorites = new FavoritesStore(dir.Path);
        File.WriteAllText(FavoritesFile(dir), content);
        Assert.Empty(favorites.Load());
        Assert.Single(Directory.GetFiles(dir.Path, "favorites.json.corrupt-*"));
        Assert.NotNull(favorites.LastLoadProblem);
    }

    [Fact]
    public void Current_FollowsLoadAndSave()
    {
        using var dir = new TempDirectory();
        new FavoritesStore(dir.Path).Save([F("a")]);
        var store = new FavoritesStore(dir.Path);

        // Neither ran yet, so it loads; after that the file isn't read again until Load.
        Assert.Equal([F("a")], store.Current);
        new FavoritesStore(dir.Path).Save([F("b")]);
        Assert.Equal([F("a")], store.Current);
        store.Load();
        Assert.Equal([F("b")], store.Current);

        store.Save([F("b"), F("c")]);
        Assert.Equal([F("b"), F("c")], store.Current);

        // A refused save changes nothing.
        Assert.Throws<ArgumentException>(() => store.Save([F("d"), F("d")]));
        Assert.Equal([F("b"), F("c")], store.Current);
    }

    [Fact]
    public void Current_IsACopyOfWhatWasSaved()
    {
        using var dir = new TempDirectory();
        var store = new FavoritesStore(dir.Path);
        List<Favorite> list = [F("a")];
        store.Save(list);
        list.Add(F("b"));
        Assert.Equal([F("a")], store.Current);
    }
}
