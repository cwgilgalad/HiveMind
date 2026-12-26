using System.Globalization;
using System.Text;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Tests;

// The tests call the shell on the UI thread, as the window's menus and shortcuts do. Shown text comes
// from the en-US .resw (R122).
public sealed class ShellCommandTests
{
    // Bounds every wait, so a broken command fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE");
    private static readonly RegistryPath _contoso = _software.Child("Contoso");
    private static readonly RegistryPath _fabrikam = _software.Child("Fabrikam");

    private static readonly CommandId[] _copyCommands =
    [
        CommandId.CopyPath, CommandId.CopyPathShort, CommandId.CopyPathFull, CommandId.CopyPathPowerShell,
        CommandId.CopyPathRegHeader, CommandId.CopyPathNative, CommandId.CopyPathRegExe,
    ];

    // The commands that need something the prepared window of the first test doesn't have.
    private static readonly CommandId[] _disabled =
    [
        CommandId.Forward, CommandId.RemoveFavorite,
        CommandId.Favorite2, CommandId.Favorite3, CommandId.Favorite4, CommandId.Favorite5,
        CommandId.Favorite6, CommandId.Favorite7, CommandId.Favorite8, CommandId.Favorite9,
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<CommandId> EveryCommand => new(Enum.GetValues<CommandId>());

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public async Task Execute_EveryCommandIsMapped(CommandId id)
    {
        using var t = NewServices();
        SaveFavorite(t, _fabrikam, hotkey: 1);
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _fabrikam);
        await GoAsync(t, shell, _contoso);

        var (enabled, reason) = await t.RunOnUiAsync(() => (shell.CanExecute(id), shell.DisabledReason(id)));
        Assert.Equal(!_disabled.Contains(id), enabled);
        Assert.Equal(enabled, reason is null);
        Assert.NotEqual(string.Empty, reason);

        // The file dialogs answer Cancel, so an export ends there; an import says there is nothing to import.
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
        await t.Ui.DrainAsync();
        Assert.All(t.Notices.Shown, notice => Assert.Equal(NoticeSeverity.Info, notice.Severity));
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));
    }

    [Fact]
    public async Task IsChecked_FollowsTheSettingsAndTheTabsView()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        Assert.Equal(
            [CommandId.ToggleInspector, CommandId.ToggleStatusBar, CommandId.DensityCompact, CommandId.ThemeSystem, CommandId.View64],
            await CheckedAsync(t, shell));

        foreach (var id in new[]
        {
            CommandId.ToggleInspector, CommandId.ToggleStatusBar, CommandId.ToggleExpertMode,
            CommandId.DensityComfortable, CommandId.ThemeDark, CommandId.View32,
        })
        {
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
        }

        Assert.Equal(
            [CommandId.ToggleExpertMode, CommandId.DensityComfortable, CommandId.ThemeDark, CommandId.View32],
            await CheckedAsync(t, shell));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ThemeLight));
        Assert.True(await t.RunOnUiAsync(() => shell.IsChecked(CommandId.ThemeLight)));
    }

    [Fact]
    public async Task IsChecked_CommandWithoutAState_IsNull()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        CommandId[] withState =
        [
            CommandId.ToggleInspector, CommandId.ToggleStatusBar, CommandId.ToggleExpertMode,
            CommandId.DensityCompact, CommandId.DensityComfortable,
            CommandId.ThemeSystem, CommandId.ThemeLight, CommandId.ThemeDark, CommandId.View64, CommandId.View32,
        ];

        Assert.Equal(
            withState,
            await t.RunOnUiAsync(() => CommandTable.All.Select(c => c.Id).Where(id => shell.IsChecked(id) is not null).ToArray()));
    }

    [Fact]
    public async Task Execute_UndefinedCommand_Throws()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        const CommandId Undefined = (CommandId)9_999;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.RunOnUiAsync(() => shell.CanExecute(Undefined)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.RunOnUiAsync(() => shell.DisabledReason(Undefined)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.RunOnUiAsync(() => shell.IsChecked(Undefined)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => t.AwaitOnUiAsync(() => shell.ExecuteAsync(Undefined)));
    }

    [Fact]
    public async Task AtThisPc_CommandsThatNeedAKey_SayWhy()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);

        await t.RunOnUiAsync(() =>
        {
            CommandId[] needKey =
            [
                .. _copyCommands, CommandId.Export, CommandId.ExportReg, CommandId.ExportCsv, CommandId.ExportJson,
                CommandId.AddFavorite, CommandId.RemoveFavorite,
            ];
            Assert.All(needKey, id => Assert.Equal(EnUs.Get("Reason_NeedsKey"), shell.DisabledReason(id)));
            Assert.Equal(EnUs.Get("Reason_NeedsTreeKey"), shell.DisabledReason(CommandId.ExpandAllBelow));
            Assert.Equal(EnUs.Get("Reason_NoEarlierKey"), shell.DisabledReason(CommandId.Back));
            Assert.Equal(EnUs.Get("Reason_NoLaterKey"), shell.DisabledReason(CommandId.Forward));
            Assert.Equal(EnUs.Get("Reason_NoParent"), shell.DisabledReason(CommandId.Parent));
            return true;
        });

        // A root key has nothing above it either.
        await GoAsync(t, shell, RegistryPath.ForRoot(RootKey.LocalMachine));
        Assert.Equal(EnUs.Get("Reason_NoParent"), await t.RunOnUiAsync(() => shell.DisabledReason(CommandId.Parent)));
    }

    [Fact]
    public async Task TabCommands_OpenAndClose()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.NewTab));
        var second = await t.RunOnUiAsync(() => shell.Tabs[1]);
        Assert.Same(second, await t.RunOnUiAsync(() => shell.ActiveTab));

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.CloseTab));
        Assert.DoesNotContain(second, await t.RunOnUiAsync(() => shell.Tabs.ToList()));
    }

    [Fact]
    public async Task NextAndPreviousTab_Wrap()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() => (shell.NewTab(), shell.NewTab()));

        // From the last of three.
        Assert.Equal([0, 1, 2, 1, 0, 2], await t.AwaitOnUiAsync(async () =>
        {
            var visited = new List<int>();
            foreach (var id in (CommandId[])
                [
                    CommandId.NextTab, CommandId.NextTab, CommandId.NextTab,
                    CommandId.PreviousTab, CommandId.PreviousTab, CommandId.PreviousTab,
                ])
            {
                await shell.ExecuteAsync(id);
                visited.Add(shell.Tabs.IndexOf(shell.ActiveTab));
            }

            return visited;
        }));
    }

    [Fact]
    public async Task SourcesThisPc_ReusesATabOrOpensOne()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        var first = await t.RunOnUiAsync(() => shell.ActiveTab);
        await t.RunOnUiAsync(() => shell.NewTab());
        await GoAsync(t, shell, _contoso);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.SourcesThisPc));
        Assert.Equal((first, 2), await t.RunOnUiAsync(() => (shell.ActiveTab, shell.Tabs.Count)));

        await GoAsync(t, shell, _fabrikam);
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.SourcesThisPc));
        Assert.Equal((null, 3), await t.RunOnUiAsync(() => (shell.ActiveTab.CurrentKey, shell.Tabs.Count)));
    }

    [Fact]
    public async Task Execute_ToggleExpertMode_ChangesColumnsInEveryTab()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await t.RunOnUiAsync(() => shell.NewTab());
        var simple = await t.RunOnUiAsync(() => shell.ActiveTab.Values.VisibleColumns);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ToggleExpertMode));
        Assert.Equal(UiMode.Expert, t.Settings.Current.Mode);
        Assert.All(await ColumnsAsync(), columns => Assert.True(columns.Count > simple.Count));

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ToggleExpertMode));
        Assert.All(await ColumnsAsync(), columns => Assert.Equal(simple, columns));

        Task<List<IReadOnlyList<ValueColumn>>> ColumnsAsync() =>
            t.RunOnUiAsync(() => shell.Tabs.Select(tab => tab.Values.VisibleColumns).ToList());
    }

    [Fact]
    public async Task ViewSettings_AreSaved()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        CommandId[] commands =
            [CommandId.ToggleInspector, CommandId.ToggleStatusBar, CommandId.DensityComfortable, CommandId.ThemeDark];
        foreach (var id in commands)
        {
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
        }

        var saved = await t.RunOnUiAsync(() => shell.Settings);
        Assert.False(saved.ShowInspector);
        Assert.False(saved.ShowStatusBar);
        Assert.Equal(Density.Comfortable, saved.Density);
        Assert.Equal(ThemeSetting.Dark, saved.Theme);
        Assert.Same(saved, t.Settings.Current);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.DensityCompact));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ThemeLight));
        Assert.Equal((Density.Compact, ThemeSetting.Light), (t.Settings.Current.Density, t.Settings.Current.Theme));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ThemeSystem));
        Assert.Equal(ThemeSetting.System, t.Settings.Current.Theme);
    }

    [Fact]
    public async Task Views_BackForwardAndParent_MoveTheActiveTab()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _fabrikam);
        await GoAsync(t, shell, _contoso);

        Assert.Equal(_fabrikam, await KeyAfterAsync(CommandId.Back));
        Assert.Equal(_contoso, await KeyAfterAsync(CommandId.Forward));
        Assert.Equal(_software, await KeyAfterAsync(CommandId.Parent));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.View32));
        Assert.Equal(RegistryBitness.Bits32, await t.RunOnUiAsync(() => shell.ActiveTab.Bitness));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.View64));
        Assert.Equal(RegistryBitness.Bits64, await t.RunOnUiAsync(() => shell.ActiveTab.Bitness));

        async Task<RegistryPath?> KeyAfterAsync(CommandId id)
        {
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
            return await t.RunOnUiAsync(() => shell.ActiveTab.CurrentKey);
        }
    }

    [Fact]
    public async Task CopyPath_EachCommandCopiesItsFormat()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);
        (CommandId Id, PathFormat Format)[] formats =
        [
            (CommandId.CopyPath, PathFormat.Abbreviated),
            (CommandId.CopyPathShort, PathFormat.Abbreviated),
            (CommandId.CopyPathFull, PathFormat.Full),
            (CommandId.CopyPathPowerShell, PathFormat.PowerShell),
            (CommandId.CopyPathRegHeader, PathFormat.RegHeader),
            (CommandId.CopyPathNative, PathFormat.Native),
            (CommandId.CopyPathRegExe, PathFormat.RegExe),
        ];
        foreach (var (id, format) in formats)
        {
            t.Clipboard.Text = null;
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
            Assert.Equal(PathFormatter.Format(_contoso, format, FakeRegistrySource.CurrentUserSid), t.Clipboard.Text);
        }
    }

    [Fact]
    public async Task CopyPath_NulName_EveryFormatDisabled_WithReason()
    {
        // The name also has a quote, which reg.exe can't hold: the NUL is the reason that counts.
        var key = _contoso.Child("a\0b\"");
        using var t = NewServices(key);
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, key);

        await t.RunOnUiAsync(() =>
        {
            Assert.All(_copyCommands, id =>
            {
                Assert.False(shell.CanExecute(id));
                Assert.Equal(EnUs.Get("CopyPath_NameHasNul"), shell.DisabledReason(id));
            });
            return true;
        });
    }

    [Theory]
    [InlineData("HKLM", "a\"b", CommandId.CopyPathRegExe, "CopyPath_CantRegExe")]
    [InlineData("HKLM", "a\nb", CommandId.CopyPathRegHeader, "CopyPath_CantRegHeader")]
    [InlineData("HKCR", "a", CommandId.CopyPathNative, "CopyPath_CantNative")]
    public async Task CopyPath_FormatThatCantHoldThePath_SaysWhy(string root, string name, CommandId id, string reasonKey)
    {
        var key = RegistryPath.ForRoot(root == "HKCR" ? RootKey.ClassesRoot : RootKey.LocalMachine).Child(name);
        using var t = NewServices(key);
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, key);

        Assert.Equal(EnUs.Get(reasonKey), await t.RunOnUiAsync(() => shell.DisabledReason(id)));
        Assert.True(await t.RunOnUiAsync(() => shell.CanExecute(CommandId.CopyPath)));
    }

    [Fact]
    public async Task Execute_Disabled_ToastsTheReason_BackStaysSilent()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        foreach (var id in (CommandId[])[CommandId.Back, CommandId.Forward, CommandId.Parent])
        {
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
        }

        Assert.Empty(t.Notices.Toasts);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.CopyPath));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.Favorite3));
        Assert.Equal(
            [
                (NoticeSeverity.Info, EnUs.Get("Command_CopyPath_Label"), EnUs.Get("Reason_NeedsKey")),
                (NoticeSeverity.Info, EnUs.Get("Command_Favorite3_Label"), Text("Reason_NoFavorite", 3)),
            ],
            t.Notices.Toasts.Select(toast => (toast.Severity, toast.Title, toast.Message)));
        Assert.Null(t.Clipboard.Text);
        Assert.Empty(t.Notices.Shown);
    }

    [Fact]
    public async Task Execute_ViewCommands_RaiseViewRequested()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);
        CommandId[] commands =
        [
            CommandId.Export, CommandId.Exit, CommandId.Columns, CommandId.Font, CommandId.AddressBar,
            CommandId.CommandPalette, CommandId.OrganizeFavorites, CommandId.Settings, CommandId.KeyboardShortcuts,
            CommandId.HelpTopics, CommandId.About,
        ];
        var requested = new List<CommandId>();
        var onUi = true;
        shell.ViewRequested += (sender, id) =>
        {
            onUi &= ReferenceEquals(sender, shell) && Environment.CurrentManagedThreadId == t.Ui.UiThreadId;
            requested.Add(id);
        };
        foreach (var id in commands)
        {
            await t.AwaitOnUiAsync(() => shell.ExecuteAsync(id));
        }

        Assert.Equal(commands, requested);
        Assert.True(onUi);
    }

    [Fact]
    public async Task Execute_ExportJson_ExportsTheCurrentKeyWithSubkeys()
    {
        // The file has one row per value, so the key below needs one.
        using var t = NewServices();
        t.Fake.SetValue(_contoso.Child("Below"), "Start", RegValueType.DWord, [2, 0, 0, 0]);
        using var folder = new TempDirectory();
        t.FileDialogs.SavePath = Path.Combine(folder.Path, "contoso.json");
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ExportJson));

        var text = await File.ReadAllTextAsync(t.FileDialogs.SavePath, Token);
        Assert.Contains("Below", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Fabrikam", text, StringComparison.Ordinal);
        Assert.Equal("Contoso.json", t.FileDialogs.LastSaveName);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ExportCsv));
        Assert.Equal("Contoso.csv", t.FileDialogs.LastSaveName);
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ExportReg));
        Assert.Equal("Contoso.reg", t.FileDialogs.LastSaveName);
    }

    [Fact]
    public async Task Execute_ExpandAllBelow_LimitReached_Toasts()
    {
        using var t = NewServices(_contoso.Child("One").Child("Two"), _contoso.Child("Three"));
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);

        // Four keys, below the default limit.
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ExpandAllBelow));
        Assert.Empty(t.Notices.Toasts);
        Assert.Contains(
            _contoso.Child("One").Child("Two"), await t.RunOnUiAsync(() => shell.ActiveTab.Tree.Rows.Select(row => row.Path).ToList()));

        await t.RunOnUiAsync(() => shell.SettingsPage.Change(current => current with { ExpandAllLimit = 2 }));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ExpandAllBelow));
        var toast = Assert.Single(t.Notices.Toasts);
        Assert.Equal(NoticeSeverity.Info, toast.Severity);
        Assert.Equal(EnUs.Get("Command_ExpandAllBelow_Label"), toast.Title);
        Assert.Equal(Text("Tree_ExpandAll_LimitReached", 2), toast.Message);
        Assert.Equal(0, t.Fake.CallsOnThread(t.Ui.UiThreadId));
    }

    [Fact]
    public async Task Execute_ExpandAllBelow_Cancelled_IsQuiet()
    {
        var below = _contoso.Child("Below");
        var source = new ScriptedValuesSource(NewFake(below.Child("Deeper")));
        using var t = new TestServices(source: source);
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);

        var gate = source.HoldSubKeys(below);
        var running = await t.RunOnUiAsync(() => shell.ExecuteAsync(CommandId.ExpandAllBelow));
        await gate.Entered.WaitAsync(_timeout, Token);

        // The UI thread is free while the walk runs, so the operation shows and can be cancelled.
        t.Time.Advance(OperationRunner.ShowAfter);
        await t.RunOnUiAsync(() =>
        {
            var operation = Assert.Single(t.Services.Operations.Running);
            Assert.Equal(EnUs.Get("Tree_ExpandAll_Title"), operation.Title);
            operation.Cancel();
            return true;
        });
        gate.Open();
        await running.WaitAsync(_timeout, Token);
        await t.Ui.DrainAsync();

        Assert.Empty(t.Notices.Toasts);
        Assert.Empty(t.Notices.Shown);
        Assert.Empty(await t.RunOnUiAsync(() => t.Services.Operations.Running.ToList()));
    }

    [Fact]
    public async Task Execute_FavoriteHotkey_Navigates()
    {
        using var t = NewServices();
        SaveFavorite(t, _fabrikam, hotkey: 9);
        using var shell = await NewShellAsync(t);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.Favorite9));
        Assert.Equal(_fabrikam, await t.RunOnUiAsync(() => shell.ActiveTab.CurrentKey));
    }

    [Fact]
    public async Task Execute_FavoriteHotkey_NameEndsInASpace_OpensThatKey_NotItsTwin()
    {
        using var t = NewServices();
        var spaced = _software.Child("Contoso ");
        t.Fake.AddKey(spaced);
        SaveFavorite(t, spaced, hotkey: 2);
        using var shell = await NewShellAsync(t);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.Favorite2));
        Assert.Equal(spaced, await t.RunOnUiAsync(() => shell.ActiveTab.CurrentKey));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.RemoveFavorite));
        Assert.Empty(new FavoritesStore(DataRoot(t)).Load());
    }

    [Fact]
    public async Task Execute_RemoveFavorite_OnlyForAFavorite()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        await GoAsync(t, shell, _contoso);
        Assert.Equal(EnUs.Get("Reason_NotAFavorite"), await t.RunOnUiAsync(() => shell.DisabledReason(CommandId.RemoveFavorite)));

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.AddFavorite));
        Assert.Equal(_contoso.ToString(), Assert.Single(new FavoritesStore(DataRoot(t)).Load()).Path);

        // Another tab may show the key in another case; it is the same key.
        await GoAsync(t, shell, _software.Child("CONTOSO"));
        Assert.True(await t.RunOnUiAsync(() => shell.CanExecute(CommandId.RemoveFavorite)));
        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.RemoveFavorite));
        Assert.Empty(new FavoritesStore(DataRoot(t)).Load());
    }

    [Fact]
    public async Task ShowTipsAgain_ForgetsTheTips()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        var tip = await t.RunOnUiAsync(() =>
        {
            shell.Onboarding.Finish();
            var next = shell.Onboarding.NextTip();
            Assert.NotNull(next);
            shell.Onboarding.MarkTipShown(next.Id);
            return next.Id;
        });
        Assert.Contains(tip, t.Settings.Current.TipsShown);

        await t.AwaitOnUiAsync(() => shell.ExecuteAsync(CommandId.ShowTipsAgain));
        Assert.DoesNotContain(tip, t.Settings.Current.TipsShown);
    }

    [Fact]
    public async Task Palette_ShowsWhatCanRunNow()
    {
        using var t = NewServices();
        using var shell = await NewShellAsync(t);
        Assert.False(await CopyPathEnabledAsync());

        await GoAsync(t, shell, _contoso);
        Assert.True(await CopyPathEnabledAsync());

        Task<bool> CopyPathEnabledAsync() => t.RunOnUiAsync(() =>
        {
            shell.Palette.Refresh();
            return shell.Palette.Results.Single(item => item.Command == CommandId.CopyPath).IsEnabled;
        });
    }

    private static FakeRegistrySource NewFake(params RegistryPath[] more)
    {
        var fake = new FakeRegistrySource();
        fake.SetValue(_contoso, "Version", RegValueType.Sz, Encoding.Unicode.GetBytes("1.0\0"));
        fake.SetValue(_fabrikam, "Version", RegValueType.Sz, Encoding.Unicode.GetBytes("2.0\0"));
        foreach (var path in more)
        {
            fake.AddKey(path);
        }

        return fake;
    }

    private static TestServices NewServices(params RegistryPath[] more) => new(NewFake(more));

    private static Task<ShellViewModel> NewShellAsync(TestServices t) => t.RunOnUiAsync(() => new ShellViewModel(t.Services));

    private static Task GoAsync(TestServices t, ShellViewModel shell, RegistryPath path) =>
        t.AwaitOnUiAsync(() => shell.ActiveTab.NavigateAsync(path));

    private static Task<CommandId[]> CheckedAsync(TestServices t, ShellViewModel shell) =>
        t.RunOnUiAsync(() => CommandTable.All.Select(command => command.Id).Where(id => shell.IsChecked(id) == true).ToArray());

    private static string DataRoot(TestServices t) => t.Services.Host.DataRoot.Path;

    private static void SaveFavorite(TestServices t, RegistryPath path, int hotkey) =>
        t.Services.Favorites.Save([new Favorite("f1", path.Leaf, path.ToString(), null, null, null, hotkey)]);

    private static string Text(string key, int argument) =>
        string.Format(CultureInfo.CurrentCulture, EnUs.Get(key), argument);
}
