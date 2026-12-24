using System.Collections.Specialized;
using System.Text;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tests;

// The tests call the shell on the UI thread, as the window does, and none sleeps: the shell's timer
// runs on a fake clock. A session is set up by saving one to the store the shell loads from. Shown
// text comes from the en-US .resw (R122).
public sealed class ShellViewModelTests
{
    private const string DriveNotice = "notice:portable-unprotected";

    // Bounds every wait, so a broken shell fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
    private static readonly RegistryPath _contoso = _software.Child("Contoso");
    private static readonly RegistryPath _fabrikam = _software.Child("Fabrikam");
    private static readonly WindowLayout _defaultLayout = new(1280, 800, 320, 320, false);
    private static readonly WindowLayout _savedLayout = new(1000, 700, 250, 280, true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Initialize_NoSession_OneTabAtThisPc()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        await t.RunOnUiAsync(() =>
        {
            var tab = Assert.Single(shell.Tabs);
            Assert.Same(tab, shell.ActiveTab);
            Assert.Null(tab.CurrentKey);
            Assert.Equal(RegistryBitness.Bits64, tab.Bitness);
            Assert.Equal(_defaultLayout, shell.Layout);
            return true;
        });
        Assert.Empty(t.Notices.Shown);
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));

        // Starting changes nothing worth saving.
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.False(File.Exists(SessionFile(t)));
    }

    [Fact]
    public async Task Initialize_RestoresTabsActiveTabBitnessAndLayout()
    {
        using var t = NewServices();
        string[] history = [@"HKLM\SOFTWARE\Fabrikam", @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso", "HKCU"];
        SaveSession(
            t,
            active: 1,
            history,
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits32, null),
            new TabState(_contoso.ToString(), RegistryBitness.Bits64, "Start"),
            new TabState(string.Empty, RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        var first = await t.RunOnUiAsync(() => shell.ActiveTab);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        await t.RunOnUiAsync(() =>
        {
            Assert.Equal([_fabrikam, _contoso, null], shell.Tabs.Select(tab => tab.CurrentKey));
            Assert.Equal(
                [RegistryBitness.Bits32, RegistryBitness.Bits64, RegistryBitness.Bits64], shell.Tabs.Select(tab => tab.Bitness));
            Assert.DoesNotContain(first, shell.Tabs);
            Assert.Same(shell.Tabs[1], shell.ActiveTab);
            Assert.Equal("Start", shell.ActiveTab.Values.Selected?.Name);
            Assert.Equal(_savedLayout, shell.Layout);

            // Every tab offers the saved paths, in their order: restoring a tab isn't going somewhere.
            Assert.All(shell.Tabs, tab => Assert.Equal(history, tab.Address.PathHistory));
            Assert.Equal(new TabState(_contoso.ToString(), RegistryBitness.Bits64, "Start"), shell.Tabs[1].ToTabState());
            Assert.Equal(new TabState(string.Empty, RegistryBitness.Bits64, null), shell.Tabs[2].ToTabState());
            return true;
        });
        Assert.Empty(t.Notices.Shown);
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));
    }

    [Fact]
    public async Task Initialize_RestoredKeyGone_NearestParentAndOneNotice()
    {
        using var t = NewServices();
        var gone = _software.Child("Gone");
        var goneToo = _contoso.Child("Gone too");
        SaveSession(
            t,
            active: 0,
            [],
            new TabState(gone.ToString(), RegistryBitness.Bits64, null),
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits64, null),
            new TabState(goneToo.ToString(), RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        Assert.Equal([_software, _fabrikam, _contoso], await t.RunOnUiAsync(() => shell.Tabs.Select(tab => tab.CurrentKey).ToList()));
        var notice = Assert.Single(t.Notices.Shown);
        AssertNotice(notice, NoticeSeverity.Warning, "Session_KeysGone_Title", "Session_KeysGone_Message");
        Assert.Equal($"{gone}{Environment.NewLine}{goneToo}", notice.Details);
    }

    [Fact]
    public async Task Initialize_RestoreSessionOff_StartsFresh()
    {
        using var t = NewServices();
        t.Settings.Save(t.Settings.Current with { RestoreSession = false });
        SaveSession(t, active: 0, [@"HKLM\SOFTWARE"], new TabState(_contoso.ToString(), RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        await t.RunOnUiAsync(() =>
        {
            Assert.Null(Assert.Single(shell.Tabs).CurrentKey);
            Assert.Empty(shell.ActiveTab.Address.PathHistory);
            Assert.Equal(_savedLayout, shell.Layout);
            return true;
        });

        // Privacy: where the user goes isn't written, and what was there before goes.
        await t.AwaitOnUiAsync(() => shell.ActiveTab.NavigateAsync(_fabrikam));
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        var saved = LoadSession(t);
        Assert.Empty(saved.Tabs);
        Assert.Empty(saved.PathHistory);
        Assert.Equal(_savedLayout, saved.Layout);
    }

    [Fact]
    public async Task Settings_RestoreSessionTurnedOff_RemovesTheSavedTabs()
    {
        using var t = NewServices();
        SaveSession(t, active: 0, [@"HKLM\SOFTWARE"], new TabState(_contoso.ToString(), RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        await t.RunOnUiAsync(() => shell.SettingsPage.Change(s => s with { RestoreSession = false }));
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);

        Assert.Empty(LoadSession(t).Tabs);
        Assert.Empty(LoadSession(t).PathHistory);
    }

    [Fact]
    public async Task Initialize_CommandLinePath_OpensANewActiveTabAfterRestoredOnes()
    {
        using var t = NewServices();
        SaveSession(
            t,
            active: 0,
            [],
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits32, null),
            new TabState(_software.ToString(), RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([@"HKLM\SOFTWARE\Contoso"]));

        await t.RunOnUiAsync(() =>
        {
            Assert.Equal([_fabrikam, _software, _contoso], shell.Tabs.Select(tab => tab.CurrentKey));
            Assert.Same(shell.Tabs[2], shell.ActiveTab);
            Assert.Equal(RegistryBitness.Bits64, shell.ActiveTab.Bitness);
            return true;
        });
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Initialize_CommandLinePath_NothingRestored_UsesTheOneTab()
    {
        using var t = NewServices();
        var spaced = _software.Child("Two Words");
        t.Fake.AddKey(spaced);
        using var shell = await NewShellAsync(t);
        var first = await t.RunOnUiAsync(() => shell.ActiveTab);

        // Windows splits an unquoted path at its space.
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([@"HKLM\SOFTWARE\Two", "Words"]));

        await t.RunOnUiAsync(() =>
        {
            Assert.Same(first, Assert.Single(shell.Tabs));
            Assert.Equal(spaced, first.CurrentKey);
            return true;
        });
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Initialize_CommandLineValue_IsSelected()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync(["reg", "query", @"HKLM\SOFTWARE\Contoso", "/v", "Start"]));

        Assert.Equal(_contoso, await t.RunOnUiAsync(() => shell.ActiveTab.CurrentKey));
        Assert.Equal("Start", await t.RunOnUiAsync(() => shell.ActiveTab.Values.Selected?.Name));
    }

    [Theory]
    [InlineData("not a path", true)]
    [InlineData("  ", false)]
    public async Task Initialize_CommandLineNotAPath_OnlyShowsANotice(string argument, bool notice)
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([argument]));

        Assert.Null(await t.RunOnUiAsync(() => Assert.Single(shell.Tabs).CurrentKey));
        if (notice)
        {
            AssertNotice(Assert.Single(t.Notices.Shown), NoticeSeverity.Warning, "Navigate_NotAPathTitle", "Navigate_NotAPath");
        }
        else
        {
            Assert.Empty(t.Notices.Shown);
        }
    }

    [Theory]
    [InlineData("settings.json", "Shell_SettingsProblem_Message")]
    [InlineData("favorites.json", "Shell_FavoritesProblem_Message")]
    [InlineData("session.json", "Shell_SessionProblem_Message")]
    public async Task Initialize_CorruptSettingsOrSession_ShowsOneNoticeEach(string file, string messageKey)
    {
        using var t = NewServices();
        await File.WriteAllTextAsync(Path.Combine(DataRoot(t), file), "{ not json", Token);
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        var notice = Assert.Single(t.Notices.Shown);
        AssertNotice(notice, NoticeSeverity.Warning, "Shell_FileProblem_Title", messageKey);
        var problem = t.Settings.LastLoadProblem ?? t.Services.Favorites.LastLoadProblem ?? t.Services.Session.LastLoadProblem;
        Assert.NotNull(problem);
        Assert.Equal(problem, notice.Details);
        Assert.Single(await t.RunOnUiAsync(() => shell.Tabs));
    }

    [Fact]
    public async Task Initialize_JournalRecovered_ShowsANotice()
    {
        using var t = NewServices();
        var services = t.Services with { Host = t.Services.Host with { JournalRecoveredFrom = JournalProblem.TruncatedTail } };
        using var shell = await NewShellAsync(t, services);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        var notice = Assert.Single(t.Notices.Shown);
        AssertNotice(notice, NoticeSeverity.Warning, "Shell_JournalRecovered_Title", "Shell_JournalRecovered_Message");
        Assert.Equal("TruncatedTail", notice.Details);
    }

    [Fact]
    public async Task Initialize_Banners_ShownEachStart_DriveNoticeOnce()
    {
        using var t = NewServices();
        var host = t.Services.Host;
        var services = t.Services with
        {
            Host = host with
            {
                IsElevated = true,
                InstallFolderAdminOnly = false,
                DataVolumeFileSystem = "FAT32",
                DataRoot = host.DataRoot with { IsPortable = true },
            },
        };
        string[] expected = [EnUs.Get("Banner_Elevated_Title"), EnUs.Get("Banner_Folder_Title"), EnUs.Get("Banner_PortableUnprotected_Title")];

        using (var shell = await NewShellAsync(t, services))
        {
            await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));
            Assert.Equal(expected, t.Notices.Shown.Select(n => n.Title));
            Assert.Contains(DriveNotice, t.Settings.Current.TipsShown);

            // Showing the tips again isn't showing this notice again.
            await t.RunOnUiAsync(() =>
            {
                shell.Onboarding.ShowTipsAgain();
                return true;
            });
        }

        using (var shell = await NewShellAsync(t, services))
        {
            await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));
            Assert.Equal([.. expected, .. expected.Take(2)], t.Notices.Shown.Select(n => n.Title));
        }
    }

    [Fact]
    public async Task Initialize_PortableFallback_IsShownEachStart()
    {
        using var t = NewServices();
        var host = t.Services.Host;
        var services = t.Services with
        {
            Host = host with { DataRoot = host.DataRoot with { Fallback = DataRootFallback.PortableFolderNotWritable } },
        };
        for (var start = 1; start <= 2; start++)
        {
            using var shell = await NewShellAsync(t, services);
            await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));
            Assert.Equal(start, t.Notices.Shown.Count(n => n.Title == EnUs.Get("Banner_PortableFallback_Title")));
        }

        Assert.Empty(t.Settings.Current.TipsShown);
    }

    [Fact]
    public async Task CloseLastTab_OpensAFreshTab()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.ActiveTab.NavigateAsync(_contoso));

        await t.RunOnUiAsync(() =>
        {
            var old = shell.ActiveTab;
            var emptied = false;
            shell.Tabs.CollectionChanged += (_, _) => emptied |= shell.Tabs.Count == 0 || !shell.Tabs.Contains(shell.ActiveTab);
            shell.CloseTab(old);
            var fresh = Assert.Single(shell.Tabs);
            Assert.NotSame(old, fresh);
            Assert.Same(fresh, shell.ActiveTab);
            Assert.Null(fresh.CurrentKey);
            Assert.False(emptied);

            // The closed tab isn't the shell's any more.
            shell.CloseTab(old);
            Assert.Same(fresh, Assert.Single(shell.Tabs));
            Assert.Throws<ArgumentException>(() => shell.ActiveTab = old);
            Assert.Throws<ArgumentNullException>(() => shell.ActiveTab = null!);
            return true;
        });
    }

    [Fact]
    public async Task CloseTab_ActivatesTheRightNeighbour_OrTheLeft()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() =>
        {
            var a = shell.ActiveTab;
            var b = shell.NewTab();
            var c = shell.NewTab();
            var d = shell.NewTab();
            Assert.Same(d, shell.ActiveTab);
            Assert.Equal([a, b, c, d], shell.Tabs);

            shell.ActiveTab = b;
            shell.CloseTab(b);
            Assert.Same(c, shell.ActiveTab);
            shell.CloseTab(a);
            Assert.Same(c, shell.ActiveTab);
            shell.ActiveTab = d;
            shell.CloseTab(d);
            Assert.Same(c, shell.ActiveTab);
            return true;
        });
    }

    [Fact]
    public async Task NewTab_WithAPath_GoesThereAndIsActiveAtOnce()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.ActiveTab.NavigateAsync(_fabrikam));

        var tab = await t.RunOnUiAsync(() => shell.NewTab(_contoso));
        await ReachedAsync(t, tab, _contoso);

        Assert.Same(tab, await t.RunOnUiAsync(() => shell.ActiveTab));

        // One path history per window: the new tab got the first one's, and gives its own back.
        await t.RunOnUiAsync(() =>
        {
            Assert.Equal([@"HKLM\SOFTWARE\Contoso", @"HKLM\SOFTWARE\Fabrikam"], tab.Address.PathHistory);
            shell.ActiveTab = shell.Tabs[0];
            Assert.Equal([@"HKLM\SOFTWARE\Contoso", @"HKLM\SOFTWARE\Fabrikam"], shell.ActiveTab.Address.PathHistory);
            return true;
        });
    }

    [Fact]
    public async Task Session_SaveIsDebouncedToOneWritePerSecond()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));
        using var writes = new SessionWrites(DataRoot(t));

        await SetWidthAsync(1);
        await AdvanceAsync(500);
        await SetWidthAsync(2);
        await AdvanceAsync(400);
        await SetWidthAsync(3);
        await AdvanceAsync(99);
        Assert.False(File.Exists(SessionFile(t)));
        await AdvanceAsync(1);
        await writes.NextAsync();
        Assert.Equal(3, LoadSession(t).Layout.Width);

        await SetWidthAsync(4);
        await AdvanceAsync(999);
        Assert.Equal(3, LoadSession(t).Layout.Width);
        await AdvanceAsync(1);
        await writes.NextAsync();
        Assert.Equal(4, LoadSession(t).Layout.Width);

        async Task SetWidthAsync(double width) =>
            await t.RunOnUiAsync(() => shell.Layout = shell.Layout with { Width = width });

        async Task AdvanceAsync(int milliseconds)
        {
            t.Time.Advance(TimeSpan.FromMilliseconds(milliseconds));
            await t.Ui.DrainAsync();
        }
    }

    [Fact]
    public async Task Session_EveryKindOfChange_IsSaved()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        await t.AwaitOnUiAsync(() => shell.ActiveTab.NavigateAsync(_contoso));
        await SavesAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits64, null));
        Assert.Equal([@"HKLM\SOFTWARE\Contoso"], LoadSession(t).PathHistory);

        await t.RunOnUiAsync(() => shell.ActiveTab.Values.Selected = shell.ActiveTab.Values.Rows.Single(r => r.Name == "Start"));
        await SavesAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits64, "Start"));

        await t.AwaitOnUiAsync(() => shell.ActiveTab.SetBitnessAsync(RegistryBitness.Bits32));
        await SavesAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits32, "Start"));

        await t.RunOnUiAsync(() => shell.NewTab());
        var thisPc = new TabState(string.Empty, RegistryBitness.Bits64, null);
        await SavesAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits32, "Start"), thisPc);
        Assert.Equal(1, LoadSession(t).ActiveTab);

        await t.RunOnUiAsync(() => shell.ActiveTab = shell.Tabs[0]);
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.Equal(0, LoadSession(t).ActiveTab);

        await t.RunOnUiAsync(() =>
        {
            shell.CloseTab(shell.Tabs[0]);
            return true;
        });
        await SavesAsync(thisPc);

        async Task SavesAsync(params TabState[] tabs)
        {
            await t.AwaitOnUiAsync(shell.FlushSessionAsync);
            Assert.Equal(tabs, LoadSession(t).Tabs);
        }
    }

    [Fact]
    public async Task Flush_WritesTheNewestState_AndDuringRestoreKeepsTheTabsStillToCome()
    {
        var fake = NewFake();
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        TabState[] saved =
        [
            new(_contoso.ToString(), RegistryBitness.Bits64, "Start"),
            new(_fabrikam.ToString(), RegistryBitness.Bits32, "Version"),
            new(string.Empty, RegistryBitness.Bits64, null),
        ];
        SaveSession(t, active: 0, [], saved);
        using var shell = await NewShellAsync(t);
        var gate = source.Hold(_contoso);
        var starting = await t.RunOnUiAsync(() => shell.InitializeAsync([]));
        await gate.Entered.WaitAsync(_timeout, Token);

        await t.RunOnUiAsync(() => shell.Layout = _defaultLayout);
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.Equal(_defaultLayout, LoadSession(t).Layout);
        Assert.Equal(saved, LoadSession(t).Tabs);

        // The user goes on: one tab still to come goes elsewhere, and it stays there.
        await t.AwaitOnUiAsync(() => shell.Tabs[1].NavigateAsync(_software));
        gate.Open();
        await starting.WaitAsync(_timeout, Token);
        Assert.Equal([_contoso, _software, null], await t.RunOnUiAsync(() => shell.Tabs.Select(tab => tab.CurrentKey).ToList()));

        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.Equal([saved[0], new TabState(_software.ToString(), RegistryBitness.Bits32, null), saved[2]], LoadSession(t).Tabs);
    }

    [Fact]
    public async Task Restore_ViewChangedWhileWaiting_RestoresTheKeyInTheNewView()
    {
        var fake = NewFake();
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        SaveSession(
            t,
            active: 0,
            [],
            new TabState(_contoso.ToString(), RegistryBitness.Bits64, "Start"),
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits64, null));
        using var shell = await NewShellAsync(t);
        var gate = source.Hold(_contoso);
        var starting = await t.RunOnUiAsync(() => shell.InitializeAsync([]));
        await gate.Entered.WaitAsync(_timeout, Token);

        await t.AwaitOnUiAsync(() => shell.Tabs[0].SetBitnessAsync(RegistryBitness.Bits32));
        await t.AwaitOnUiAsync(() => shell.Tabs[1].SetBitnessAsync(RegistryBitness.Bits32));
        Assert.Equal(
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits32, null), await t.RunOnUiAsync(() => shell.Tabs[1].ToTabState()));
        gate.Open();
        await starting.WaitAsync(_timeout, Token);

        await t.RunOnUiAsync(() =>
        {
            Assert.Equal([_contoso, _fabrikam], shell.Tabs.Select(tab => tab.CurrentKey));
            Assert.Equal(new TabState(_contoso.ToString(), RegistryBitness.Bits32, "Start"), shell.Tabs[0].ToTabState());
            Assert.All(shell.Tabs, tab => Assert.Equal(RegistryBitness.Bits32, tab.Bitness));
            return true;
        });
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Dispose_WhileRestoring_StopsTheRest()
    {
        var fake = NewFake();
        var source = new ScriptedValuesSource(fake);
        using var t = new TestServices(fake, source);
        SaveSession(
            t,
            active: 0,
            [],
            new TabState(_contoso.ToString(), RegistryBitness.Bits64, null),
            new TabState(_fabrikam.ToString(), RegistryBitness.Bits64, null));
        var shell = await NewShellAsync(t);
        var gate = source.Hold(_contoso);
        var starting = await t.RunOnUiAsync(() => shell.InitializeAsync([]));
        await gate.Entered.WaitAsync(_timeout, Token);

        await t.RunOnUiAsync(() =>
        {
            shell.Dispose();
            return true;
        });
        gate.Open();
        await starting.WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();

        Assert.Equal(0, source.Reads(_fabrikam));

        // Closing saves nothing by itself, and the timer is gone.
        t.Time.Advance(TimeSpan.FromSeconds(5));
        await t.Ui.DrainAsync();
        Assert.Equal(_savedLayout, LoadSession(t).Layout);
    }

    [Fact]
    public async Task Session_SaveFails_WarnsOnce_FlushDoesNotThrow()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.InitializeAsync([]));

        // A folder where the file goes makes every write fail.
        Directory.CreateDirectory(SessionFile(t));
        await t.RunOnUiAsync(() => shell.Layout = _savedLayout);
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);

        var notice = Assert.Single(t.Notices.Shown);
        AssertNotice(notice, NoticeSeverity.Warning, "Session_SaveFailed_Title", "Session_SaveFailed_Message");
        Assert.False(string.IsNullOrWhiteSpace(notice.Details));

        // The session is still unsaved, so the next flush writes it with no further change.
        Directory.Delete(SessionFile(t));
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.Equal(_savedLayout, LoadSession(t).Layout);
    }

    [Fact]
    public async Task TearOut_RaisesTheRequestAndRemovesTheTab()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        var tab = await t.RunOnUiAsync(() => shell.NewTab());
        await t.AwaitOnUiAsync(() => tab.NavigateAsync(_contoso, "Start"));

        await t.RunOnUiAsync(() =>
        {
            TabState? torn = null;
            shell.TearOutRequested += (sender, requested) =>
            {
                Assert.Same(shell, sender);
                Assert.Same(tab, requested);
                Assert.Contains(tab, shell.Tabs);
                torn = requested.ToTabState();
            };
            shell.TearOut(tab);
            Assert.Equal(new TabState(_contoso.ToString(), RegistryBitness.Bits64, "Start"), torn);
            Assert.DoesNotContain(tab, shell.Tabs);
            Assert.Same(Assert.Single(shell.Tabs), shell.ActiveTab);
            return true;
        });
    }

    [Fact]
    public async Task TearOut_OnlyTab_DoesNothing()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() =>
        {
            // Without a subscriber the tab would just be lost.
            var second = shell.NewTab();
            shell.TearOut(second);
            Assert.Equal(2, shell.Tabs.Count);
            shell.CloseTab(second);

            var raised = 0;
            shell.TearOutRequested += (_, _) => raised++;
            shell.TearOut(shell.ActiveTab);
            Assert.Single(shell.Tabs);
            Assert.Equal(0, raised);
            return true;
        });
    }

    [Fact]
    public async Task InitializeTornOff_ShowsTheTab_NeverSavesTheSession()
    {
        using var t = NewServices();
        var services = t.Services with { Host = t.Services.Host with { IsElevated = true } };
        SaveSession(t, active: 0, [], new TabState(_fabrikam.ToString(), RegistryBitness.Bits64, null));
        var before = await File.ReadAllBytesAsync(SessionFile(t), Token);
        using var shell = await NewShellAsync(t, services);
        await t.AwaitOnUiAsync(() => shell.InitializeTornOffAsync(new TabState(_contoso.ToString(), RegistryBitness.Bits32, "Start")));

        await t.RunOnUiAsync(() =>
        {
            var tab = Assert.Single(shell.Tabs);
            Assert.Same(tab, shell.ActiveTab);
            Assert.Equal(new TabState(_contoso.ToString(), RegistryBitness.Bits32, "Start"), tab.ToTabState());
            Assert.Equal(_defaultLayout, shell.Layout);
            shell.Layout = _savedLayout;
            return true;
        });
        t.Time.Advance(TimeSpan.FromSeconds(5));
        await t.AwaitOnUiAsync(shell.FlushSessionAsync);
        Assert.Equal(before, await File.ReadAllBytesAsync(SessionFile(t), Token));
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Activated_SecondWindow_GetsFavoritesAndSettings()
    {
        using var t = NewServices();
        using var a = await NewShellAsync(t);
        using var b = await NewShellAsync(t);
        await t.RunOnUiAsync(() =>
        {
            a.Favorites.Add(_contoso);
            a.SettingsPage.Change(s => s with { Mode = UiMode.Expert });
            Assert.Empty(b.Favorites.Items);
            Assert.Equal(UiMode.Simple, b.Settings.Mode);
            return true;
        });

        await t.AwaitOnUiAsync(b.ActivatedAsync);
        await t.RunOnUiAsync(() =>
        {
            Assert.Equal(a.Favorites.Items, b.Favorites.Items);
            Assert.Equal(UiMode.Expert, b.Settings.Mode);
            Assert.Equal(UiMode.Expert, b.ActiveTab.Values.Mode);

            // The second window's page starts from the new settings too, so its next save keeps them.
            Assert.Equal(UiMode.Expert, b.SettingsPage.Mode);
            b.SettingsPage.ShowStatusBar = false;
            b.SettingsPage.Save();
            b.Favorites.Add(_fabrikam);
            return true;
        });

        Assert.Equal(UiMode.Expert, t.Settings.Current.Mode);
        Assert.Equal([_contoso.ToString(), _fabrikam.ToString()], new FavoritesStore(DataRoot(t)).Load().Select(f => f.Path));
    }

    [Fact]
    public async Task Activated_NothingChanged_RaisesNothing()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() => shell.Favorites.Add(_contoso));
        await t.AwaitOnUiAsync(async () =>
        {
            var raised = new List<string?>();
            shell.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            ((INotifyCollectionChanged)shell.Favorites.Items).CollectionChanged += (_, e) => raised.Add(e.Action.ToString());
            await shell.ActivatedAsync();
            Assert.Empty(raised);
        });
    }

    [Fact]
    public async Task Activated_ClipboardChip_OnlyWhenTheSettingIsOn()
    {
        using var t = NewServices();
        t.Clipboard.Text = @"HKLM\SOFTWARE\Contoso";
        t.Settings.Save(t.Settings.Current with { ShowClipboardChip = false });
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(shell.ActivatedAsync);
        Assert.Null(await t.RunOnUiAsync(() => shell.ActiveTab.Address.Chip));

        await t.RunOnUiAsync(() => shell.SettingsPage.Change(s => s with { ShowClipboardChip = true }));
        await t.AwaitOnUiAsync(shell.ActivatedAsync);
        Assert.Equal(_contoso, await t.RunOnUiAsync(() => shell.ActiveTab.Address.Chip?.Target.Key));
    }

    [Fact]
    public async Task Settings_Change_AppliesToEveryTab_AndToTheAuditSink()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() =>
        {
            shell.NewTab();
            Assert.False(t.Journal.VerboseAudit);
            var changed = new List<string?>();
            shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            shell.SettingsPage.Change(s => s with
            {
                UseAbbreviations = false,
                ShowTreeTimestamps = true,
                ExpandAllLimit = 77,
                Mode = UiMode.Expert,
                VerboseAudit = true,
            });
            Assert.Contains(nameof(ShellViewModel.Settings), changed);
            Assert.Same(t.Settings.Current, shell.Settings);
            Assert.True(t.Journal.VerboseAudit);
            return true;
        });
        await t.AwaitOnUiAsync(() => shell.Tabs[0].SetBitnessAsync(RegistryBitness.Bits32));

        await t.RunOnUiAsync(() =>
        {
            shell.NewTab();
            Assert.Equal(3, shell.Tabs.Count);
            Assert.All(shell.Tabs, tab =>
            {
                Assert.Equal(PathFormat.Full, tab.Address.DisplayFormat);
                Assert.True(tab.Tree.ShowTimestamps);
                Assert.Equal(77, tab.Tree.ExpandAllLimit);
                Assert.Equal(UiMode.Expert, tab.Values.Mode);
            });
            return true;
        });
    }

    [Fact]
    public async Task Start_VerboseAuditOn_TheSinkFollows()
    {
        using var t = NewServices();
        t.Settings.Save(t.Settings.Current with { VerboseAudit = true });
        Assert.False(t.Journal.VerboseAudit);
        using var shell = await NewShellAsync(t);
        Assert.True(t.Journal.VerboseAudit);
    }

    [Fact]
    public async Task Guard_JournalFails_ShowsOneError_RunsOnce()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        var runs = 0;
        await t.AwaitOnUiAsync(() => shell.GuardAsync(() =>
        {
            runs++;
            throw new IOException("The disk is full.");
        }));

        Assert.Equal(1, runs);
        var notice = Assert.Single(t.Notices.Shown);
        AssertNotice(notice, NoticeSeverity.Error, "Journal_WriteFailed_Title", "Journal_WriteFailed_Message");
        Assert.Equal("The disk is full.", notice.Details);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => t.AwaitOnUiAsync(() => shell.GuardAsync(() => throw new InvalidOperationException())));
        Assert.Single(t.Notices.Shown);
    }

    private static FakeRegistrySource NewFake()
    {
        var fake = new FakeRegistrySource();
        fake.SetValue(_contoso, "Start", RegValueType.DWord, [2, 0, 0, 0]);
        fake.SetValue(_contoso, "Version", RegValueType.Sz, Encoding.Unicode.GetBytes("1.0\0"));
        fake.SetValue(_fabrikam, "Version", RegValueType.Sz, Encoding.Unicode.GetBytes("2.0\0"));
        return fake;
    }

    private static TestServices NewServices() => new(NewFake());

    private static Task<ShellViewModel> NewShellAsync(TestServices t, ShellServices? services = null) =>
        t.RunOnUiAsync(() => new ShellViewModel(services ?? t.Services));

    private static string DataRoot(TestServices t) => t.Services.Host.DataRoot.Path;

    private static string SessionFile(TestServices t) => Path.Combine(DataRoot(t), "session.json");

    private static void SaveSession(TestServices t, int active, IReadOnlyList<string> history, params TabState[] tabs) =>
        t.Services.Session.Save(new SessionState(SessionState.CurrentSchemaVersion, tabs, active, _savedLayout, history));

    private static SessionState LoadSession(TestServices t)
    {
        var session = new SessionStore(DataRoot(t)).Load();
        Assert.NotNull(session);
        return session;
    }

    private static void AssertNotice(Notice notice, NoticeSeverity severity, string titleKey, string messageKey)
    {
        Assert.Equal(severity, notice.Severity);
        Assert.Equal(EnUs.Get(titleKey), notice.Title);
        Assert.Equal(EnUs.Get(messageKey), notice.Message);
    }

    // Completes once the tab shows the key and its path is in the path history, which comes last.
    private static async Task ReachedAsync(TestServices t, KeyTabViewModel tab, RegistryPath key)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await t.RunOnUiAsync(() =>
        {
            tab.PropertyChanged += (_, _) => Check();
            tab.Address.PropertyChanged += (_, _) => Check();
            Check();
            return true;

            void Check()
            {
                if (tab.CurrentKey == key && tab.Address.PathHistory.Count > 1)
                {
                    reached.TrySetResult();
                }
            }
        });
        await reached.Task.WaitAsync(_timeout, Token);
    }

    // Tells when session.json was written. A write ends by moving a finished file to that name.
    private sealed class SessionWrites : IDisposable
    {
        private readonly SemaphoreSlim _written = new(0);
        private readonly FileSystemWatcher _watcher;

        public SessionWrites(string folder)
        {
            _watcher = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName };
            _watcher.Renamed += (_, e) =>
            {
                if (Path.GetFileName(e.Name) == "session.json")
                {
                    _written.Release();
                }
            };
            _watcher.EnableRaisingEvents = true;
        }

        public async Task NextAsync() => Assert.True(await _written.WaitAsync(_timeout, Token), "The session wasn't written.");

        public void Dispose()
        {
            _watcher.Dispose();
            _written.Dispose();
        }
    }
}
