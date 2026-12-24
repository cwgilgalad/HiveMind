using System.Globalization;
using System.Text;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing;
using HiveMind.ViewModels.Favorites;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

// The tests call the view model on the UI thread, as the view does, and wait on its tasks; none
// sleeps. Shown text is built from the en-US .resw, never from an English literal (R122).
public sealed class FavoritesViewModelTests
{
    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _contoso = _hklm.Child("SOFTWARE").Child("Contoso");
    private static readonly RegistryPath _fabrikam = _hklm.Child("SOFTWARE").Child("Fabrikam");
    private static readonly RegistryPath _regeditKey = PathParser.Parse(RegeditFavoritesImporter.FavoritesKey)!.Key;

    [Fact]
    public async Task Add_SamePathTwice_KeepsOne()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);

        var first = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        var second = await t.RunOnUiAsync(() => favorites.Add(_hklm.Child("software").Child("CONTOSO")));

        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal([first], await ItemsAsync(t, favorites));
        Assert.Equal(first, Assert.Single(t.Services.Favorites.Load()));
    }

    [Fact]
    public async Task Add_NamesTheFavoriteAfterTheKey()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);

        var added = await t.RunOnUiAsync(() => favorites.Add(_contoso));

        Assert.NotNull(added);
        Assert.Equal("Contoso", added.Name);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", added.Path);
        Assert.Null(added.Hotkey);
    }

    [Fact]
    public async Task Remove_DeletesAndSaves()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);
        var contoso = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        var fabrikam = await t.RunOnUiAsync(() => favorites.Add(_fabrikam));

        await t.RunOnUiAsync(() =>
        {
            favorites.Remove(contoso!.Id);
            favorites.Remove("no such id");
            return true;
        });

        Assert.Equal([fabrikam!], await ItemsAsync(t, favorites));
        Assert.Equal(fabrikam, Assert.Single(t.Services.Favorites.Load()));
    }

    [Fact]
    public async Task Update_TakenHotkey_Throws_AndKeepsItems()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);
        var contoso = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        var fabrikam = await t.RunOnUiAsync(() => favorites.Add(_fabrikam));
        var withHotkey = contoso! with { Hotkey = 2 };
        await t.RunOnUiAsync(() =>
        {
            favorites.Update(withHotkey);
            return true;
        });

        await Assert.ThrowsAnyAsync<ArgumentException>(() => t.RunOnUiAsync(() =>
        {
            favorites.Update(fabrikam! with { Hotkey = 2 });
            return true;
        }));

        Assert.Equal([withHotkey, fabrikam!], await ItemsAsync(t, favorites));
        Assert.Equal([withHotkey, fabrikam!], t.Services.Favorites.Load());
    }

    [Fact]
    public async Task ForHotkey_ReturnsTheFavorite()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);
        var contoso = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        var withHotkey = contoso! with { Hotkey = 3 };
        await t.RunOnUiAsync(() =>
        {
            favorites.Update(withHotkey);
            return true;
        });

        Assert.Equal(withHotkey, await t.RunOnUiAsync(() => favorites.ForHotkey(3)));
        Assert.Null(await t.RunOnUiAsync(() => favorites.ForHotkey(4)));
    }

    [Fact]
    public async Task RegeditImport_ReadsValues_SkipsUnparseable()
    {
        using var t = new TestServices();
        t.Fake.SetValue(_regeditKey, "Services", RegValueType.Sz, Utf16(@"Computer\HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"));
        t.Fake.SetValue(_regeditKey, "Bad", RegValueType.Sz, Utf16("nonsense"));
        var favorites = await NewAsync(t);

        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        var imported = Assert.Single(await ItemsAsync(t, favorites));
        Assert.Equal("Services", imported.Name);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", imported.Path);
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Success, notice.Severity);
        Assert.Equal(EnUs.Get("Favorites_NoticeTitle"), notice.Title);
        Assert.Equal(EnUs.Get("Favorites_RegeditImportedOneSkippedOne"), notice.Message);
    }

    [Fact]
    public async Task RegeditImport_RootNamedInAnotherLanguage_IsRead()
    {
        // Regedit keeps its address bar's text, and the root's name is translated: French Windows
        // writes "Ordinateur\...", and older Windows wrote "My Computer\...".
        using var t = new TestServices();
        t.Fake.SetValue(_regeditKey, "Services", RegValueType.Sz, Utf16(@"Ordinateur\HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"));
        t.Fake.SetValue(_regeditKey, "Run", RegValueType.Sz, Utf16(@"My Computer\HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run"));
        var favorites = await NewAsync(t);

        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        Assert.Equal(
            [@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run"],
            (await ItemsAsync(t, favorites)).Select(f => f.Path));
    }

    [Fact]
    public async Task KeysThatDifferByASpaceAtTheEnd_AreTwoFavorites()
    {
        using var t = new TestServices();
        t.Fake.SetValue(_regeditKey, "Spaced", RegValueType.Sz, Utf16(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Contoso "));
        var favorites = await NewAsync(t);
        var plain = PathParser.Parse(@"HKLM\SOFTWARE\Contoso")!.Key;
        var spaced = PathParser.Parse(@"HKLM\SOFTWARE")!.Key.Child("Contoso ");

        await t.RunOnUiAsync(() => favorites.Add(plain));
        Assert.Null(await t.RunOnUiAsync(() => favorites.ForKey(spaced)));
        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        Assert.Equal([plain.ToString(), spaced.ToString()], (await ItemsAsync(t, favorites)).Select(f => f.Path));
        Assert.Equal("Spaced", (await t.RunOnUiAsync(() => favorites.ForKey(spaced)))?.Name);
    }

    [Fact]
    public async Task RegeditImport_NoFavoritesKey_SaysNoneFound()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);

        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        Assert.Empty(await ItemsAsync(t, favorites));
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Info, notice.Severity);
        Assert.Equal(EnUs.Get("Favorites_RegeditNone"), notice.Message);
    }

    [Fact]
    public async Task RegeditImport_IsJournaledAsConfiguration()
    {
        using var t = new TestServices();
        t.Fake.SetValue(_regeditKey, "Contoso", RegValueType.ExpandSz, Utf16(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso"));
        var favorites = await NewAsync(t);
        var segment = t.Journal.CurrentSegmentPath;

        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.Configuration, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal("favorites.imported", body.Kind);
        Assert.Equal(RegeditFavoritesImporter.FavoritesKey, body.Target);
        Assert.NotNull(body.Details);
        Assert.Equal("regedit", body.Details["source"]);
        Assert.Equal("1", body.Details["added"]);
        Assert.Equal("0", body.Details["skipped"]);
    }

    [Fact]
    public async Task RegeditImport_AgainAddsNothing()
    {
        using var t = new TestServices();
        t.Fake.SetValue(_regeditKey, "Contoso", RegValueType.Sz, Utf16(@"HKLM\SOFTWARE\Contoso"));
        var favorites = await NewAsync(t);
        var segment = t.Journal.CurrentSegmentPath;
        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        await t.AwaitOnUiAsync(() => favorites.ImportRegeditAsync(t.Fake));

        Assert.Single(await ItemsAsync(t, favorites));
        Assert.Equal(2, t.Notices.Shown.Count);
        var again = t.Notices.Shown[1];
        Assert.Equal(NoticeSeverity.Info, again.Severity);
        Assert.Equal(EnUs.Get("Favorites_RegeditAlreadyHere"), again.Message);
        Assert.Single(JournalReader.ReadRecords(segment));
    }

    [Fact]
    public async Task ExportJson_IsJournaledAsDataMovement_WithDestination()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var favorites = await NewAsync(t);
        await t.RunOnUiAsync(() => favorites.Add(_contoso));
        await t.RunOnUiAsync(() => favorites.Add(_fabrikam));
        var path = Path.Combine(dir.Path, "favorites.json");
        t.FileDialogs.SavePath = path;
        var segment = t.Journal.CurrentSegmentPath;

        await t.AwaitOnUiAsync(() => favorites.ExportJsonAsync());

        var items = await ItemsAsync(t, favorites);
        Assert.Equal(Encoding.UTF8.GetBytes(t.Services.Favorites.ExportJson(items)), File.ReadAllBytes(path));
        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.DataMovement, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal("export.favorites", body.Kind);
        Assert.NotNull(body.Details);
        Assert.Equal("favorites", body.Details["scope"]);
        Assert.Equal(path, body.Details["destination"]);
        Assert.Equal("json", body.Details["format"]);
        Assert.Equal("2", body.Details["count"]);
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Success, notice.Severity);
        Assert.Equal(Format("Favorites_Exported", 2), notice.Message);
    }

    [Fact]
    public async Task ExportJson_UserCancels_WritesAndRecordsNothing()
    {
        using var t = new TestServices();
        var favorites = await NewAsync(t);
        await t.RunOnUiAsync(() => favorites.Add(_contoso));
        t.FileDialogs.SavePath = null;
        var segment = t.Journal.CurrentSegmentPath;

        await t.AwaitOnUiAsync(() => favorites.ExportJsonAsync());

        Assert.Empty(JournalReader.ReadRecords(segment));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task ImportJson_MergesNewFavorites_DropsATakenHotkey()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var favorites = await NewAsync(t);
        var contoso = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        await t.RunOnUiAsync(() =>
        {
            favorites.Update(contoso! with { Hotkey = 5 });
            return true;
        });
        var other = new FavoritesStore(Path.Combine(dir.Path, "other"));
        var path = Path.Combine(dir.Path, "import.json");
        File.WriteAllText(path, other.ExportJson(
        [
            new Favorite(contoso!.Id, "Contoso again", @"HKEY_LOCAL_MACHINE\SOFTWARE\CONTOSO", null, null, null, null),
            new Favorite(contoso.Id + "x", "Fabrikam", @"HKEY_LOCAL_MACHINE\SOFTWARE\Fabrikam", "Work", null, null, 5),
        ]));
        t.FileDialogs.OpenPath = path;
        var segment = t.Journal.CurrentSegmentPath;

        await t.AwaitOnUiAsync(() => favorites.ImportJsonAsync());

        var items = await ItemsAsync(t, favorites);
        Assert.Equal(2, items.Count);
        Assert.Equal(5, items[0].Hotkey);
        Assert.Equal("Fabrikam", items[1].Name);
        Assert.Equal("Work", items[1].Folder);
        Assert.Null(items[1].Hotkey);
        Assert.Equal(items, t.Services.Favorites.Load());
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Success, notice.Severity);
        Assert.Equal(EnUs.Get("Favorites_ImportedOne"), notice.Message);
        var body = JournalReader.DecryptBody(Assert.Single(JournalReader.ReadRecords(segment)), t.JournalKey);
        Assert.Equal("favorites.imported", body.Kind);
        Assert.Equal(path, body.Target);
        Assert.NotNull(body.Details);
        Assert.Equal("json", body.Details["source"]);
        Assert.Equal("1", body.Details["added"]);
    }

    [Fact]
    public async Task ImportJson_TooBig_ReadsNothing()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var favorites = await NewAsync(t);
        var contoso = await t.RunOnUiAsync(() => favorites.Add(_contoso));
        var path = Path.Combine(dir.Path, "big.json");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)' ', FavoritesViewModel.MaxImportBytes + 1).ToArray());
        t.FileDialogs.OpenPath = path;

        await t.AwaitOnUiAsync(() => favorites.ImportJsonAsync());

        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Warning, notice.Severity);
        Assert.Equal(EnUs.Get("Favorites_ImportTooBig"), notice.Message);
        Assert.Equal([contoso!], await ItemsAsync(t, favorites));
    }

    [Fact]
    public async Task ImportJson_NotAFavoritesFile_SaysSo()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var favorites = await NewAsync(t);
        var path = Path.Combine(dir.Path, "other.json");
        File.WriteAllText(path, """{"x":1}""");
        t.FileDialogs.OpenPath = path;

        await t.AwaitOnUiAsync(() => favorites.ImportJsonAsync());

        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Warning, notice.Severity);
        Assert.Equal(EnUs.Get("Favorites_ImportNotFavorites"), notice.Message);
        Assert.Empty(await ItemsAsync(t, favorites));
    }

    [Fact]
    public async Task Save_Fails_KeepsItems_ShowsTheError()
    {
        using var t = new TestServices();
        using var dir = new TempDirectory();
        var s = t.Services;
        var favorites = await t.RunOnUiAsync(
            () => new FavoritesViewModel(new FavoritesStore(dir.Path), s.Audit, s.Notices, s.FileDialogs, s.Dispatcher, s.Localize));
        var blocker = Directory.CreateDirectory(Path.Combine(dir.Path, "favorites.json.tmp"));
        blocker.Attributes |= FileAttributes.ReadOnly;
        try
        {
            var added = await t.RunOnUiAsync(() => favorites.Add(_contoso));

            Assert.Null(added);
            Assert.Empty(await ItemsAsync(t, favorites));
            var notice = Assert.Single(t.Notices.Shown);
            Assert.Equal(NoticeSeverity.Error, notice.Severity);
            Assert.Equal(EnUs.Get("Favorites_SaveFailed"), notice.Message);
            Assert.False(string.IsNullOrWhiteSpace(notice.Details));
        }
        finally
        {
            blocker.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    [Fact]
    public async Task Reload_ShowsWhatAnotherWindowSaved_InOrder()
    {
        using var t = new TestServices();
        var one = await NewAsync(t);
        var two = await NewAsync(t);
        await t.RunOnUiAsync(() => one.Add(_contoso));
        await t.RunOnUiAsync(() => one.Add(_contoso.Child("Settings")));
        Assert.Empty(await ItemsAsync(t, two));

        await t.RunOnUiAsync(() =>
        {
            two.Reload();
            return true;
        });

        Assert.Equal(await ItemsAsync(t, one), await ItemsAsync(t, two));
        Assert.Equal(2, (await ItemsAsync(t, two)).Count);
    }

    private static Task<FavoritesViewModel> NewAsync(TestServices t)
    {
        var s = t.Services;
        return t.RunOnUiAsync(() => new FavoritesViewModel(s.Favorites, s.Audit, s.Notices, s.FileDialogs, s.Dispatcher, s.Localize));
    }

    private static Task<List<Favorite>> ItemsAsync(TestServices t, FavoritesViewModel favorites) =>
        t.RunOnUiAsync(() => favorites.Items.ToList());

    private static byte[] Utf16(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static string Format(string key, int count) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(EnUs.Get(key)), count);
}
