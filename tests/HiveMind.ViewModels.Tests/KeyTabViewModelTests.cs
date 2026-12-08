using System.ComponentModel;
using System.Globalization;
using System.Text;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

// The tests call the tab on the UI thread, as the view does, and wait on its tasks; none sleeps.
// Shown text is built from the en-US .resw, never from an English literal (R122).
public sealed class KeyTabViewModelTests
{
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
        var tab = t.NewTab();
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
        var tab = t.NewTab();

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
        var tab = t.NewTab();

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
    public async Task NavigateToText_NotAPath_ReturnsFalse_ShowsFormatHint()
    {
        using var t = new TestServices();
        var tab = t.NewTab();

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
        var tab = t.NewTab();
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
    public async Task GoBack_AtThePc_DoesNothing()
    {
        using var t = new TestServices();
        var tab = t.NewTab();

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
        var tab = t.NewTab();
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
    public async Task SetBitness32_ReloadsTheTreeInThe32BitView()
    {
        var fake = new FakeRegistrySource();
        AddContoso(fake);
        var recorder = new BitnessRecordingSource(fake);
        using var t = new TestServices(fake, recorder);
        var tab = t.NewTab();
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
        var tab = t.NewTab();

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
        var tab = t.NewTab();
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
        var tab = t.NewTab();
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
        var tab = t.NewTab();

        await t.AwaitOnUiAsync(() => tab.NavigateToTextAsync(@"HKLM\SAM\SAM\Domains"));

        // SEC-06: the tree stops at the hive, which the value list shows locked.
        Assert.Equal(sam, await t.RunOnUiAsync(() => tab.CurrentKey));
        Assert.Empty(t.Notices.Shown);
        Assert.NotNull(await t.RunOnUiAsync(() => tab.Values.LoadProblem));
        Assert.Equal(0, t.Fake.CallsFor(sam));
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
