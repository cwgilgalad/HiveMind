using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Tree;

namespace HiveMind.ViewModels.Tests;

// The tests call the tab on the UI thread, as the view does, and wait on its tasks; none sleeps.
// Shown text is built from the en-US .resw, never from an English literal (R122).
public sealed class KeyTabViewModelTests
{
    // Bounds every wait, so a broken tab fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _software = _hklm.Child("SOFTWARE");
    private static readonly RegistryPath _contoso = _software.Child("Contoso");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Contoso")]
    [InlineData(@"HKLM:\SOFTWARE\Contoso")]
    [InlineData(@"reg query ""HKLM\SOFTWARE\Contoso"" /v Start")]
    public async Task NavigateToText_AnySyntax_ReachesTheKey(string text)
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        Assert.Null(tab.CurrentKey);
        Assert.Equal(EnUs.Get("Tab_ThisPC"), tab.Title);

        var reached = await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(text));

        Assert.True(reached);
        var shown = await t.RunOnUiAsync(() => new
        {
            tab.CurrentKey,
            Selected = tab.Tree.Selected?.Path,
            tab.Title,
            tab.Address.Text,
            Values = tab.Values.Rows.Select(r => r.Name).ToList(),
        });
        Assert.Equal(_contoso, shown.CurrentKey);
        Assert.Equal(_contoso, shown.Selected);
        Assert.Equal("Contoso", shown.Title);
        Assert.Equal(@"HKLM\SOFTWARE\Contoso", shown.Text);
        Assert.Contains("Start", shown.Values);
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task NavigateToText_ValueName_SelectsTheValue()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();

        // The value's name matches ignoring case.
        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"reg query ""HKLM\SOFTWARE\Contoso"" /v START"));
        Assert.Equal("Start", await t.RunOnUiAsync(() => tab.Values.Selected?.Name));

        // A value that isn't there selects nothing and says nothing (M2's ghost rows cover it).
        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"reg query ""HKLM\SOFTWARE\Contoso"" /v Missing"));
        Assert.Null(await t.RunOnUiAsync(() => tab.Values.Selected));
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task NavigateToText_MissingPath_OffersNearestExistingParent()
    {
        const string Typed = @"HKLM\SOFTWARE\Missing\Deeper";
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();

        var reached = await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(Typed));

        // The text was a path, so the tab went as far as the registry allowed.
        Assert.True(reached);
        Assert.Equal(_software, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal(_software, await t.RunOnUiAsync(() => tab.Tree.Selected?.Path));
        Assert.Equal("SOFTWARE", await t.RunOnUiAsync(() => tab.Title));
        Assert.Equal(@"HKLM\SOFTWARE", await t.RunOnUiAsync(() => tab.Address.Text));

        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Warning, notice.Severity);
        Assert.Equal(EnUs.Get("Navigate_KeyMissingTitle"), notice.Title);
        Assert.Equal(Format("Navigate_KeyMissing", Typed), notice.Message);
        Assert.Equal(Format("Navigate_GoToParent", @"HKLM\SOFTWARE"), notice.ActionLabel);
        Assert.NotNull(notice.Action);
    }

    [Fact]
    public async Task MissingKeyNotice_ActionFails_TheFailureReachesTheUiThread()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        var broken = false;
        var journal = new FakeAuditSink(_ =>
        {
            if (broken)
            {
                throw new InvalidOperationException("A bug.");
            }
        });
        using var tab = new KeyTabViewModel(t.Services with { Audit = journal }, RegistryBitness.Bits64);
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_software.Child("Missing")));
        var action = Assert.Single(t.Notices.Shown).Action;
        Assert.NotNull(action);
        await t.Ui.DrainAsync();

        broken = true;
        t.Ui.Post(action);

        var thrown = await Assert.ThrowsAsync<AggregateException>(t.Ui.DrainAsync);
        Assert.Equal("A bug.", Assert.IsType<InvalidOperationException>(Assert.Single(thrown.InnerExceptions)).Message);
    }

    [Fact]
    public async Task NavigateToText_NotAPath_ReturnsFalse_ShowsFormatHint()
    {
        using var t = new TestServices();
        using var tab = t.NewTab();

        var reached = await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync("just some words"));

        Assert.False(reached);
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(NoticeSeverity.Warning, notice.Severity);
        Assert.Equal(EnUs.Get("Navigate_NotAPathTitle"), notice.Title);
        Assert.Equal(EnUs.Get("Navigate_NotAPath"), notice.Message);
        Assert.Null(await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal(EnUs.Get("Tab_ThisPC"), await t.RunOnUiAsync(() => tab.Title));
        Assert.Empty(tab.History.Entries);
    }

    [Fact]
    public async Task BackForwardParent_Work_AndUpdateCanGoFlags()
    {
        using var t = new TestServices();
        var a = _contoso.Child("A");
        var b = _contoso.Child("B");
        t.Fake.AddKey(a);
        t.Fake.AddKey(b);
        using var tab = t.NewTab();
        var changed = await WatchAsync(t, tab);
        Assert.False(tab.CanGoBack);
        Assert.False(tab.CanGoForward);

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(a));
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoBack));
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(b));
        Assert.True(await t.RunOnUiAsync(() => tab.CanGoBack));
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoForward));
        Assert.Contains(nameof(KeyTabViewModel.CanGoBack), changed);

        await t.AwaitOnUiAsync(tab.GoBackAsync);
        Assert.Equal(a, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal(a, await t.RunOnUiAsync(() => tab.Tree.Selected?.Path));
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoBack));
        Assert.True(await t.RunOnUiAsync(() => tab.CanGoForward));
        Assert.Contains(nameof(KeyTabViewModel.CanGoForward), changed);

        // Going back and forward doesn't add to the history.
        await t.AwaitOnUiAsync(tab.GoForwardAsync);
        Assert.Equal(b, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoForward));
        Assert.Equal([a, b], tab.History.Entries);

        await t.AwaitOnUiAsync(tab.GoBackAsync);
        await t.AwaitOnUiAsync(tab.GoToParentAsync);
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal("Contoso", await t.RunOnUiAsync(() => tab.Title));
        Assert.Equal([a, _contoso], tab.History.Entries);
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoForward));

        // At a root, Parent does nothing.
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_hklm));
        Assert.Equal("HKEY_LOCAL_MACHINE", await t.RunOnUiAsync(() => tab.Title));
        await t.AwaitOnUiAsync(tab.GoToParentAsync);
        Assert.Equal(_hklm, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal([a, _contoso, _hklm], tab.History.Entries);

        // The path the address bar remembers is the newest first.
        Assert.Equal(["HKLM", @"HKLM\SOFTWARE\Contoso", @"HKLM\SOFTWARE\Contoso\B", @"HKLM\SOFTWARE\Contoso\A"], tab.Address.PathHistory);
    }

    [Fact]
    public async Task GoBack_ThenAnotherKeyBeforeItShows_KeepsTheKeyTheUserLeft()
    {
        using var t = new TestServices();
        var (a, b, c) = (_contoso.Child("A"), _contoso.Child("B"), _contoso.Child("C"));
        t.Fake.AddKey(a);
        t.Fake.AddKey(b);
        t.Fake.AddKey(c);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(a));
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(b));

        await t.AwaitOnUiAsync(() => Task.WhenAll(tab.GoBackAsync(), tab.NavigateAsync(c)));

        Assert.Equal(c, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal([a, b, c], tab.History.Entries);
        await t.AwaitOnUiAsync(tab.GoBackAsync);
        Assert.Equal(b, await t.RunOnUiAsync(() => tab.CurrentKey));
    }

    [Fact]
    public async Task GoBack_TwiceBeforeTheFirstShows_GoesBackTwoKeys()
    {
        using var t = new TestServices();
        var (a, b, c) = (_contoso.Child("A"), _contoso.Child("B"), _contoso.Child("C"));
        t.Fake.AddKey(a);
        t.Fake.AddKey(b);
        t.Fake.AddKey(c);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(a));
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(b));
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(c));

        await t.AwaitOnUiAsync(() => Task.WhenAll(tab.GoBackAsync(), tab.GoBackAsync()));

        Assert.Equal(a, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal([a, b, c], tab.History.Entries);
        Assert.False(await t.RunOnUiAsync(() => tab.CanGoBack));
        await t.AwaitOnUiAsync(tab.GoForwardAsync);
        Assert.Equal(b, await t.RunOnUiAsync(() => tab.CurrentKey));
    }

    [Fact]
    public async Task GoBack_AtThePc_DoesNothing()
    {
        using var t = new TestServices();
        using var tab = t.NewTab();

        await t.AwaitOnUiAsync(tab.GoBackAsync);
        await t.AwaitOnUiAsync(tab.GoForwardAsync);
        await t.AwaitOnUiAsync(tab.GoToParentAsync);

        Assert.Null(await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal(EnUs.Get("Tab_ThisPC"), await t.RunOnUiAsync(() => tab.Title));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Navigate_Default_RecordsNothing_VerboseAudit_RecordsNavigation()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        var segment = t.Journal.CurrentSegmentPath;

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        Assert.Empty(JournalReader.ReadRecords(segment));

        t.Journal.VerboseAudit = true;
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_software));

        var record = Assert.Single(JournalReader.ReadRecords(segment));
        Assert.Equal(JournalAction.Navigation, record.Action);
        var body = JournalReader.DecryptBody(record, t.JournalKey);
        Assert.Equal(AuditKinds.Navigate, body.Kind);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE", body.Target);
    }

    [Fact]
    public async Task NavigateAsync_AuditCannotBeWritten_StillShowsTheKey()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        var journal = new FakeAuditSink(_ => throw new IOException("The disk is full."));
        var audit = new QueuedReadAudit(journal, t.Ui, t.Notices, EnUs.Get);
        using var tab = new KeyTabViewModel(t.Services with { Audit = audit }, RegistryBitness.Bits64);

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));

        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Contains("Start", await t.RunOnUiAsync(() => tab.Values.Rows.Select(r => r.Name).ToList()));
        await audit.FlushAsync().WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        Assert.Equal(EnUs.Get("Audit_ReadFailed_Title"), Assert.Single(t.Notices.Shown).Title);
    }

    [Fact]
    public async Task SetBitness32_ReloadsTheTreeInThe32BitView()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var recorder = new BitnessRecordingSource(fake);
        using var t = new TestServices(fake, recorder);
        using var tab = t.NewTab();
        Assert.Equal(RegistryBitness.Bits64, tab.Bitness);
        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"reg query ""HKLM\SOFTWARE\Contoso"" /v Start"));
        var tree64 = tab.Tree;
        var changed = await WatchAsync(t, tab);
        var before = recorder.Calls.Count;
        Assert.All(recorder.Calls, view => Assert.Equal(RegistryBitness.Bits64, view));

        await t.AwaitOnUiAsync(() => tab.SetBitnessAsync(RegistryBitness.Bits32));

        Assert.Equal(RegistryBitness.Bits32, await t.RunOnUiAsync(() => tab.Bitness));
        Assert.NotSame(tree64, await t.RunOnUiAsync(() => tab.Tree));
        Assert.Contains(nameof(KeyTabViewModel.Tree), changed);
        Assert.Contains(nameof(KeyTabViewModel.Bitness), changed);
        var after = recorder.Calls.Skip(before).ToList();
        Assert.NotEmpty(after);
        Assert.All(after, view => Assert.Equal(RegistryBitness.Bits32, view));

        // The same key is shown again, with its values, and the selected value kept.
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.Tree.Selected?.Path));
        Assert.Equal("Start", await t.RunOnUiAsync(() => tab.Values.Selected?.Name));

        // The same view again changes nothing.
        var tree32 = tab.Tree;
        var calls = recorder.Calls.Count;
        await t.AwaitOnUiAsync(() => tab.SetBitnessAsync(RegistryBitness.Bits32));
        Assert.Same(tree32, await t.RunOnUiAsync(() => tab.Tree));
        Assert.Equal(calls, recorder.Calls.Count);
    }

    [Fact]
    public async Task Navigate_NeverCallsTheSourceOnTheUiThread()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        t.Fake.AddKey(_contoso.Child("Deep").Child("Deeper"));
        using var tab = t.NewTab();

        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"HKLM\SOFTWARE\Contoso\Deep\Deeper"));
        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"HKLM\SOFTWARE\Missing\Key"));
        await t.AwaitOnUiAsync(tab.GoBackAsync);
        await t.AwaitOnUiAsync(tab.GoToParentAsync);
        await t.AwaitOnUiAsync(tab.RefreshAsync);
        await t.AwaitOnUiAsync(() => tab.SetBitnessAsync(RegistryBitness.Bits32));
        await t.AwaitOnUiAsync(() => tab.Address.GetSuggestionsAsync(@"HKLM\SOFTWARE\C", RegistryBitness.Bits64, Token));
        var segment = await t.RunOnUiAsync(() => tab.Address.Segments[^1]);
        await t.AwaitOnUiAsync(() => tab.Address.GetSiblingsAsync(segment, RegistryBitness.Bits64, Token));
        await t.Ui.DrainAsync();

        Assert.True(t.Fake.CallsFor(_contoso) > 0);
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));
    }

    [Fact]
    public async Task Refresh_ReadsTheKeyAgain_AndKeepsTheSelectedValue()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"reg query ""HKLM\SOFTWARE\Contoso"" /v Start"));

        t.Fake.SetValue(_contoso, "Added", RegValueType.Sz, Utf16("new"));
        await t.AwaitOnUiAsync(tab.RefreshAsync);

        var names = await t.RunOnUiAsync(() => tab.Values.Rows.Select(r => r.Name).ToList());
        Assert.Contains("Added", names);
        Assert.Equal("Start", await t.RunOnUiAsync(() => tab.Values.Selected?.Name));
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
    }

    [Fact]
    public async Task Navigate_UsesFullPaths_WhenAbbreviationsAreOff()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        t.Settings.Save(t.Settings.Load() with { UseAbbreviations = false });
        using var tab = t.NewTab();
        Assert.Equal(PathFormat.Full, tab.Address.DisplayFormat);

        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"HKLM\SOFTWARE\Missing"));

        Assert.Equal(@"HKEY_LOCAL_MACHINE\SOFTWARE", await t.RunOnUiAsync(() => tab.Address.Text));
        var notice = Assert.Single(t.Notices.Shown);
        Assert.Equal(Format("Navigate_KeyMissing", @"HKEY_LOCAL_MACHINE\SOFTWARE\Missing"), notice.Message);
        Assert.Equal(Format("Navigate_GoToParent", @"HKEY_LOCAL_MACHINE\SOFTWARE"), notice.ActionLabel);
    }

    [Fact]
    public async Task Navigate_BelowSam_ShowsTheLockedHive_WithoutAMissingKeyNotice()
    {
        using var t = new TestServices();
        var sam = _hklm.Child("SAM");
        t.Fake.AddKey(sam.Child("SAM").Child("Domains"));
        using var tab = t.NewTab();

        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"HKLM\SAM\SAM\Domains"));

        // SEC-06: the tree stops at the hive, which the value list shows locked.
        Assert.Equal(sam, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Empty(t.Notices.Shown);
        Assert.NotNull(await t.RunOnUiAsync(() => tab.Values.LoadProblem));
        Assert.Equal(0, t.Fake.CallsFor(sam));
    }

    [Fact]
    public async Task Navigate_LoadsTheDetails()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));

        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.Details.Details?.Path));
        Assert.Equal(12, await t.RunOnUiAsync(() => tab.Details.TotalDataSize));
    }

    [Fact]
    public async Task Watch_CurrentKeyAndExpandedRows_AreWatched()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Fake.WhenWatchedAsync(_software).WaitAsync(_timeout, Token);
        await t.Fake.WhenWatchedAsync(_hklm).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();

        Assert.Equal(1, t.Fake.WatchesOn(_contoso));
        Assert.Equal(1, t.Fake.WatchesOn(_software));
        Assert.Equal(1, t.Fake.WatchesOn(_hklm));
        Assert.Equal(0, t.Fake.WatchesOn(RegistryPath.ForRoot(RootKey.CurrentUser)));
    }

    [Fact]
    public async Task KeyChanged_ReloadsInPlace_KeepsTheSelection_AndSetsTheBadge()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso, "Version"));
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        var row = await t.RunOnUiAsync(() => tab.Tree.Selected);
        var changed = await WatchAsync(t, tab);

        t.Fake.SetValue(_contoso, "Version", RegValueType.Sz, Utf16("1.0.1"));
        t.Fake.RaiseChanged(_contoso);
        await WhenAsync(t, () => tab.Details.TotalDataSize == 16, tab.Details);

        // The row's entry is internal to the ViewModels, so the test matches the selected row's
        // name to the entry of that name.
        Assert.Equal("Version", await t.RunOnUiAsync(() => tab.Values.Selected?.Name));
        var version = await t.RunOnUiAsync(() => tab.Values.Entries.Single(e => e.Name == "Version"));
        Assert.Equal(Utf16("1.0.1"), version.Preview.ToArray());
        Assert.Same(row, await t.RunOnUiAsync(() => tab.Tree.Selected));
        Assert.True(await t.RunOnUiAsync(() => row!.ChangedExternally));
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        string[] untouched =
        [
            nameof(KeyTabViewModel.CurrentKey),
            nameof(KeyTabViewModel.Title),
            nameof(KeyTabViewModel.Tree),
            nameof(KeyTabViewModel.CanGoBack),
            nameof(KeyTabViewModel.CanGoForward),
        ];
        Assert.DoesNotContain(changed, name => untouched.Contains(name));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Refresh_ClearsTheBadge()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await BadgeContosoAsync(t, tab);
        var row = await t.RunOnUiAsync(() => RowOf(tab, _contoso));
        Assert.True(await t.RunOnUiAsync(() => row.ChangedExternally));

        await t.AwaitOnUiAsync(() => tab.RefreshAsync());

        Assert.False(await t.RunOnUiAsync(() => row.ChangedExternally));
    }

    [Fact]
    public async Task Reselect_ClearsTheBadge()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await BadgeContosoAsync(t, tab);

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_software));
        Assert.True(await t.RunOnUiAsync(() => RowOf(tab, _contoso).ChangedExternally));

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        Assert.False(await t.RunOnUiAsync(() => RowOf(tab, _contoso).ChangedExternally));
    }

    [Fact]
    public async Task KeyChanged_OnAnotherExpandedKey_RefreshesItsRow_AndBadgesIt()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Fake.WhenWatchedAsync(_software).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        var selected = await t.RunOnUiAsync(() => tab.Values.Selected);
        var fabrikam = _software.Child("Fabrikam");

        t.Fake.AddKey(fabrikam);
        t.Fake.RaiseChanged(_software);
        await WhenAsync(t, () => tab.Tree.Rows.Any(row => row.Path == fabrikam), tab.Tree.Rows);

        Assert.True(await t.RunOnUiAsync(() => RowOf(tab, _software).ChangedExternally));
        Assert.False(await t.RunOnUiAsync(() => RowOf(tab, _contoso).ChangedExternally));
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Same(selected, await t.RunOnUiAsync(() => tab.Values.Selected));
    }

    [Fact]
    public async Task KeyChanged_DuringAReload_ReloadsOnceMoreAfterIt()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();

        // The first change starts a reload, held while it reads the values.
        var first = source.Hold(_contoso);
        t.Fake.RaiseChanged(_contoso);
        await first.Entered.WaitAsync(_timeout, Token);

        // Two more arrive meanwhile: the tab wants one more reload after this one.
        t.Fake.RaiseChanged(_contoso);
        t.Fake.RaiseChanged(_contoso);
        await t.Ui.DrainAsync();

        var second = source.Hold(_contoso);
        first.Open();
        await second.Entered.WaitAsync(_timeout, Token);

        t.Fake.SetValue(_contoso, "Version", RegValueType.Sz, Utf16("2.0.0"));
        second.Open();
        await WhenAsync(t, () => tab.Details.TotalDataSize == 16, tab.Details);

        Assert.Equal(3, source.Reads(_contoso));
        var version = await t.RunOnUiAsync(() => tab.Values.Entries.Single(e => e.Name == "Version"));
        Assert.Equal(Utf16("2.0.0"), version.Preview.ToArray());
    }

    [Fact]
    public async Task Refresh_WhileANavigationRuns_LeavesTheNewKeysValuesAndDetails()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var fabrikam = _software.Child("Fabrikam");
        var sub = fabrikam.Child("Sub");
        fake.SetValue(sub, "Only", RegValueType.DWord, [1, 0, 0, 0]);
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Ui.DrainAsync();

        // A navigation to Sub is held while the tree lists Fabrikam, before it shows Sub.
        var reveal = source.HoldSubKeys(fabrikam);
        var navigation = t.AwaitOnUiAsync(() => tab.NavigateAsync(sub));
        await reveal.Entered.WaitAsync(_timeout, Token);

        // F5 meanwhile still finds Contoso current; its tree refresh is held.
        var query = source.HoldQuery(_contoso);
        var refresh = t.AwaitOnUiAsync(() => tab.RefreshAsync());
        await query.Entered.WaitAsync(_timeout, Token);

        // The navigation ends first. The refresh then resumes, and leaves Sub's values and details.
        reveal.Open();
        await navigation;
        query.Open();
        await refresh;
        await t.Ui.DrainAsync();

        Assert.Equal(sub, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal("Only", Assert.Single(await t.RunOnUiAsync(() => tab.Values.Entries)).Name);
        Assert.Equal(sub, await t.RunOnUiAsync(() => tab.Details.Details?.Path));
    }

    [Fact]
    public async Task KeyChanged_WhileANavigationRuns_LeavesTheNewKeysValuesAndDetails()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var fabrikam = _software.Child("Fabrikam");
        var sub = fabrikam.Child("Sub");
        fake.SetValue(sub, "Only", RegValueType.DWord, [1, 0, 0, 0]);
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();

        // A navigation to Sub is held while the tree lists Fabrikam, before it shows Sub.
        var reveal = source.HoldSubKeys(fabrikam);
        var navigation = t.AwaitOnUiAsync(() => tab.NavigateAsync(sub));
        await reveal.Entered.WaitAsync(_timeout, Token);

        // Contoso changes meanwhile, while it is still current; the reload's tree refresh is held.
        // A second change asks for one more reload after this one.
        var query = source.HoldQuery(_contoso);
        t.Fake.RaiseChanged(_contoso);
        await query.Entered.WaitAsync(_timeout, Token);
        t.Fake.RaiseChanged(_contoso);
        await t.Ui.DrainAsync();

        // The navigation ends first. The reload then resumes. Contoso's next query comes after the
        // reload's own steps: from the second reload's tree refresh, or from a details load.
        var next = source.HoldQuery(_contoso);
        reveal.Open();
        await navigation;
        query.Open();
        await next.Entered.WaitAsync(_timeout, Token);

        Assert.Equal(sub, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Equal("Only", Assert.Single(await t.RunOnUiAsync(() => tab.Values.Entries)).Name);
        Assert.Equal(sub, await t.RunOnUiAsync(() => tab.Details.Details?.Path));
        next.Open();
        await t.Ui.DrainAsync();
    }

    [Fact]
    public async Task Dispose_StopsWatching_AndALateChangeDoesNothing()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        using var tab = t.NewTab();
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso));
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Fake.WhenWatchedAsync(_software).WaitAsync(_timeout, Token);
        await t.Fake.WhenWatchedAsync(_hklm).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        var reads = source.Reads(_contoso);

        await t.RunOnUiAsync(() =>
        {
            t.Fake.RaiseChanged(_contoso);
            tab.Dispose();
            tab.Dispose();
            return true;
        });
        await t.Ui.DrainAsync();

        Assert.False(await t.RunOnUiAsync(() => RowOf(tab, _contoso).ChangedExternally));
        Assert.Equal(reads, source.Reads(_contoso));
        Assert.Equal(0, t.Fake.WatchesOn(_contoso));
        Assert.Equal(0, t.Fake.WatchesOn(_software));
        Assert.Equal(0, t.Fake.WatchesOn(_hklm));
    }

    // Sets the badge on _contoso's row: a change made outside HiveMind, and the reload it starts.
    private static async Task BadgeContosoAsync(TestServices t, KeyTabViewModel tab)
    {
        await t.Fake.WhenWatchedAsync(_contoso).WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
        t.Fake.SetValue(_contoso, "Version", RegValueType.Sz, Utf16("1.0.1"));
        t.Fake.RaiseChanged(_contoso);
        await WhenAsync(t, () => tab.Details.TotalDataSize == 16, tab.Details);
    }

    private static TreeRowViewModel RowOf(KeyTabViewModel tab, RegistryPath path) => tab.Tree.Rows.Single(row => row.Path == path);

    // Completes once the condition holds on the UI thread. It is checked there now and after every
    // change the sources raise, so the wait follows the tab's own posts; then the queue drains.
    private static async Task WhenAsync(TestServices t, Func<bool> condition, params object[] sources)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (condition())
            {
                reached.TrySetResult();
            }
        }

        t.Ui.Post(() =>
        {
            foreach (var source in sources)
            {
                if (source is INotifyPropertyChanged properties)
                {
                    properties.PropertyChanged += (_, _) => Check();
                }

                if (source is INotifyCollectionChanged collection)
                {
                    collection.CollectionChanged += (_, _) => Check();
                }
            }

            Check();
        });
        await reached.Task.WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();
    }

    [Theory]
    [InlineData("Ends in a space ")]
    [InlineData("\"quoted\"")]
    [InlineData("a\0b")]
    [InlineData("two\r\nlines")]
    [InlineData("]")]
    public async Task ToTabState_ThenRestore_KeepsAnyKeyName(string name)
    {
        using var t = new TestServices();
        var key = _contoso.Child(name);
        t.Fake.SetValue(key, "Start", RegValueType.DWord, [2, 0, 0, 0]);
        using var tab = t.NewTab(RegistryBitness.Bits32);
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(key, "start"));
        var state = await t.RunOnUiAsync(tab.ToTabState);
        Assert.Equal(new TabState(key.ToString(), RegistryBitness.Bits32, "Start"), state);

        // The session file is what carries it to the next start.
        t.Services.Session.Save(new SessionState(1, [state], 0, new WindowLayout(1, 1, 1, 1, false), []));
        using var restored = t.NewTab();
        Assert.True(await t.AwaitOnUiAsync(() => restored.RestoreAsync(t.Services.Session.Load()!.Tabs[0])));

        Assert.Equal(key, await t.RunOnUiAsync(() => restored.CurrentKey));
        Assert.Equal("Start", await t.RunOnUiAsync(() => restored.Values.Selected?.Name));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Restore_GoesIntoTheHistory_NotIntoThePathHistory()
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        using var tab = t.NewTab();

        Assert.True(await t.AwaitOnUiAsync(() => tab.RestoreAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits64, null))));
        Assert.Empty(await t.RunOnUiAsync(() => tab.Address.PathHistory));

        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_software));
        Assert.True(await t.RunOnUiAsync(() => tab.CanGoBack));
        await t.AwaitOnUiAsync(tab.GoBackAsync);
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => tab.CurrentKey));
    }

    [Theory]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Missing\Key", false, "SOFTWARE")]
    [InlineData(@"HKEY_LOCAL_MACHINE\SAM\SAM\Domains", true, "SAM")]
    [InlineData("not a path", false, null)]
    [InlineData("", true, null)]
    public async Task Restore_KeyThatCantBeShown_ReturnsFalse_WithoutANotice(string path, bool expected, string? reached)
    {
        using var t = new TestServices();
        AddContoso(t.Fake);
        t.Fake.AddKey(_hklm.Child("SAM").Child("SAM").Child("Domains"));
        using var tab = t.NewTab();

        Assert.Equal(expected, await t.AwaitOnUiAsync(() => tab.RestoreAsync(new TabState(path, RegistryBitness.Bits64, null))));

        Assert.Equal(reached is null ? null : _hklm.Child(reached), await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Empty(t.Notices.Shown);

        // It is where it is now, not where it was asked to go.
        Assert.Equal(
            reached is null ? string.Empty : _hklm.Child(reached).ToString(), await t.RunOnUiAsync(() => tab.ToTabState().Path));
    }

    [Fact]
    public async Task Apply_ChangesTheTab_AndTheTreeOfAnotherView()
    {
        using var t = new TestServices();
        using var tab = t.NewTab();
        await t.RunOnUiAsync(() =>
        {
            tab.Apply(t.Settings.Current with { UseAbbreviations = false, ShowTreeTimestamps = true, ExpandAllLimit = 5, Mode = UiMode.Expert });
            return true;
        });
        await t.AwaitOnUiAsync(() => tab.SetBitnessAsync(RegistryBitness.Bits32));

        Assert.Equal(PathFormat.Full, tab.Address.DisplayFormat);
        Assert.Equal(UiMode.Expert, tab.Values.Mode);
        Assert.True(tab.Tree.ShowTimestamps);
        Assert.Equal(5, tab.Tree.ExpandAllLimit);
    }

    [Fact]
    public async Task Dispose_DuringANavigation_LeavesTheTabAlone()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        using var tab = t.NewTab();
        var gate = source.Hold(_contoso);
        var going = await t.RunOnUiAsync(() => tab.NavigateAsync(_contoso, "Start"));
        await gate.Entered.WaitAsync(_timeout, Token);
        await t.RunOnUiAsync(() =>
        {
            tab.Dispose();
            return true;
        });
        gate.Open();
        await going.WaitAsync(_timeout, Token);

        Assert.Null(await t.RunOnUiAsync(() => tab.Values.Selected));
        Assert.Null(await t.RunOnUiAsync(() => tab.Details.Details));
    }

    private static void AddContoso(FakeRegistrySource fake)
    {
        fake.SetValue(_contoso, "Start", RegValueType.DWord, [2, 0, 0, 0]);
        fake.SetValue(_contoso, "Version", RegValueType.Sz, Utf16("1.0"));
    }

    private static byte[] Utf16(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static string Format(string key, string arg) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(EnUs.Get(key)), arg);

    // Collects the names of the tab's property changes, subscribed on the UI thread.
    private static async Task<IReadOnlyCollection<string?>> WatchAsync(TestServices t, INotifyPropertyChanged tab)
    {
        var changed = new System.Collections.Concurrent.ConcurrentBag<string?>();
        await t.RunOnUiAsync(() =>
        {
            tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            return true;
        });
        return changed;
    }
}
