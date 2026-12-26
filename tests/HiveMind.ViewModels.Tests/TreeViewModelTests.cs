using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Tree;

namespace HiveMind.ViewModels.Tests;

// The tests call the tree on the UI thread, as the view does, and wait on its tasks or on the UI
// thread's queue; none sleeps. Shown text is built from the en-US .resw, never from an English
// literal (R122, R149).
public sealed class TreeViewModelTests
{
    // Bounds every wait, so a broken tree fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _hkcu = RegistryPath.ForRoot(RootKey.CurrentUser);
    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly string[] _aAndC = ["A", "C"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Expand_PostsFirstBatchBeforeEnumerationEnds()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        AddChildren(fake, _hkcu, 10_000);
        fake.EnumerateDelayPerKey = TimeSpan.FromMicroseconds(50);
        var tree = NewTree(fake, ui);
        var roots = tree.Rows.Count;
        var hkcu = RowAt(tree, _hkcu);
        var firstBatch = new TaskCompletionSource<(int Rows, bool IsLoading)>(TaskCreationOptions.RunContinuationsAsynchronously);

        var expand = await RunOnUiAsync(ui, () =>
        {
            var posted = false;
            tree.Rows.CollectionChanged += (_, _) =>
            {
                // This runs inside the batch's post, so the snapshot runs once that batch is in.
                if (!posted)
                {
                    posted = true;
                    ui.Post(() => firstBatch.SetResult((tree.Rows.Count, hkcu.IsLoading)));
                }
            };
            return tree.ExpandAsync(hkcu, Token);
        });

        var (rows, isLoading) = await firstBatch.Task.WaitAsync(_timeout, Token);
        Assert.InRange(rows - roots, TreeViewModel.BatchSize, 9_999);
        Assert.True(isLoading);

        await expand.WaitAsync(_timeout, Token);
        await ui.DrainAsync();
        Assert.Equal(roots + 10_000, tree.Rows.Count);
        Assert.False(hkcu.IsLoading);
    }

    [Fact]
    public async Task Expand_10000Children_AllRowsArriveInOrder()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var names = AddChildren(fake, _hkcu, 10_000);
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);

        await ExpandAsync(ui, tree, hkcu);

        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), ChildNames(tree, hkcu));
        Assert.All(Children(tree, hkcu), row => Assert.Equal(1, row.Depth));
        Assert.True(hkcu.IsExpanded);
        Assert.False(hkcu.IsLoading);
        Assert.True(hkcu.HasChildren);

        // The other roots keep their order, after the new rows.
        Assert.Equal(fake.Roots.Select(RegistryPath.ForRoot), tree.Rows.Where(row => row.Depth == 0).Select(row => row.Path));
    }

    [Fact]
    public async Task Expand_NeverCallsTheSourceOnTheUiThread()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        AddChildren(fake, _hkcu, 600);
        var deeper = Key(_hkcu, "Key00001", "Deep", "Deeper");
        fake.AddKey(deeper);
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);

        await ExpandAsync(ui, tree, hkcu);
        var child = RowAt(tree, Key(_hkcu, "Key00001"));
        await RunOnUiAsync(ui, () => tree.OnRowRealized(child));
        await WhenAsync(ui, tree, child, () => child.HasChildren is not null);
        await AwaitOnUiAsync(ui, () => tree.RevealAsync(deeper, Token));
        await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(child, null, Token));
        await AwaitOnUiAsync(ui, () => tree.RefreshAsync(hkcu));
        await ui.DrainAsync();

        Assert.NotEqual(0, fake.CallsFor(_hkcu));
        Assert.Equal(0, fake.CallsOnThread(ui.UiThreadId));
    }

    [Fact]
    public async Task Expand_SortsOrdinalIgnoreCase()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();

        // More than one batch, and names where ordinal, ignoring case, differs from a culture's order.
        string[] awkward = ["b", "A", "_x", "a2", "Alpha", "B1", "[", "~z", "Zeta", "zeta2", "0"];
        foreach (var name in awkward)
        {
            fake.AddKey(_hkcu.Child(name));
        }

        var names = AddChildren(fake, _hkcu, 600).Concat(awkward).ToList();
        var tree = NewTree(new ReverseOrderSource(fake), ui);
        var hkcu = RowAt(tree, _hkcu);

        await ExpandAsync(ui, tree, hkcu);

        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), ChildNames(tree, hkcu));
    }

    [Fact]
    public async Task Expand_DeniedKey_RowShowsLock_NoException()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var secret = _hkcu.Child("Secret");
        fake.AddKey(secret.Child("Inside"));
        fake.Deny(secret);
        var tree = NewTree(fake, ui);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var row = RowAt(tree, secret);

        await ExpandAsync(ui, tree, row);

        Assert.Equal(KeyAccess.Denied, row.Access);
        Assert.False(row.HasChildren);
        Assert.False(row.IsExpanded);
        Assert.False(row.IsLoading);
        Assert.Empty(Children(tree, row));
        Assert.Equal(Spoken("Secret", EnUs.Get("Tree_Badge_Denied")), row.AutomationName);
        Assert.Equal(EnUs.Get("Tree_Note_Denied"), row.AccessNote);
    }

    [Fact]
    public async Task ProtectedKey_IsLocked_AndNeverQueried()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var sam = _hklm.Child("SAM");
        var security = _hklm.Child("SECURITY");
        var domains = Key(sam, "SAM", "Domains");
        fake.AddKey(domains);
        fake.AddKey(security.Child("Policy"));
        fake.AddKey(_hklm.Child("SOFTWARE"));
        var tree = NewTree(fake, ui);
        var hklm = RowAt(tree, _hklm);
        await ExpandAsync(ui, tree, hklm);
        var samRow = RowAt(tree, sam);
        var securityRow = RowAt(tree, security);

        await RunOnUiAsync(ui, () =>
        {
            tree.OnRowRealized(samRow);
            tree.OnRowRealized(securityRow);
        });
        await AwaitOnUiAsync(ui, () => tree.ExpandAsync(samRow, Token));
        var revealed = await AwaitOnUiAsync(ui, () => tree.RevealAsync(domains, Token));
        var expanded = await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(hklm, null, Token));
        await AwaitOnUiAsync(ui, () => tree.RefreshAsync(securityRow));
        await ui.DrainAsync();

        Assert.Equal(0, fake.CallsFor(sam));
        Assert.Equal(0, fake.CallsFor(security));
        Assert.All(new[] { samRow, securityRow }, row =>
        {
            Assert.Equal(KeyAccess.Locked, row.Access);
            Assert.False(row.HasChildren);
            Assert.False(row.IsExpanded);
            Assert.Equal(EnUs.Get("Tree_Note_Locked"), row.AccessNote);
        });
        Assert.Equal(Spoken("SAM", EnUs.Get("Tree_Badge_Locked")), samRow.AutomationName);

        // Reveal stops at the lock, and expand-all counts HKLM and SOFTWARE only.
        Assert.Same(samRow, revealed);
        Assert.Same(samRow, tree.Selected);
        Assert.Equal(2, expanded);
    }

    [Fact]
    public async Task RealizeRow_ChildDeletedAfterListing_RowIsRemoved()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        foreach (var name in new[] { "A", "B", "C" })
        {
            fake.AddKey(_hkcu.Child(name));
        }

        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        await ExpandAsync(ui, tree, hkcu);
        var b = RowAt(tree, _hkcu.Child("B"));
        fake.Remove(b.Path);

        await RunOnUiAsync(ui, () => tree.OnRowRealized(b));
        await WhenAsync(ui, tree, b, () => !tree.Rows.Contains(b));

        Assert.Equal(_aAndC, ChildNames(tree, hkcu));
    }

    [Fact]
    public async Task RealizeRow_ChildDeniedAfterListing_RowShowsLock()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = _hkcu.Child("A");
        fake.AddKey(key.Child("Inside"));
        var tree = NewTree(fake, ui);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var row = RowAt(tree, key);
        fake.Deny(key);

        await RunOnUiAsync(ui, () => tree.OnRowRealized(row));
        await WhenAsync(ui, tree, row, () => row.Access == KeyAccess.Denied);

        Assert.Contains(row, tree.Rows);
        Assert.False(row.HasChildren);
        Assert.Contains(EnUs.Get("Tree_Badge_Denied"), row.AutomationName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RealizeRow_FlagsBecomeBadges()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var contoso = Key(_hkcu, "Software", "Contoso");
        fake.AddKey(contoso.Child("Run"), KeyAttributes.Volatile);
        fake.AddKey(Key(contoso, "Run", "Inside"));
        fake.AddKey(contoso.Child("Link"), KeyAttributes.SymbolicLink);
        fake.AddKey(contoso.Child("Hive"), KeyAttributes.HiveRoot);
        var tree = NewTree(fake, ui);
        await AwaitOnUiAsync(ui, () => tree.RevealAsync(contoso.Child("Run"), Token));
        await ui.DrainAsync();
        var run = RowAt(tree, contoso.Child("Run"));
        var link = RowAt(tree, contoso.Child("Link"));
        var hive = RowAt(tree, contoso.Child("Hive"));

        // Rows the view has not shown carry no flags: nothing has asked for them yet.
        Assert.Equal(KeyAttributes.None, run.Flags);
        foreach (var row in new[] { run, link, hive })
        {
            await RunOnUiAsync(ui, () => tree.OnRowRealized(row));
            await WhenAsync(ui, tree, row, () => row.HasChildren is not null);
        }

        Assert.Equal(KeyAttributes.Volatile, run.Flags);
        Assert.Equal(KeyAttributes.SymbolicLink, link.Flags);
        Assert.Equal(KeyAttributes.HiveRoot, hive.Flags);
        var volatileBadge = EnUs.Get("Tree_Badge_Volatile");
        Assert.Equal(Spoken("Run", volatileBadge), run.AutomationName);
        Assert.Equal(Spoken("Link", EnUs.Get("Tree_Badge_SymbolicLink")), link.AutomationName);
        Assert.Equal(Spoken("Hive", EnUs.Get("Tree_Badge_HiveRoot")), hive.AutomationName);

        // The name a screen reader hears follows the row.
        var changed = new ConcurrentQueue<string?>();
        run.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName);
        await RunOnUiAsync(ui, () => run.ChangedExternally = true);
        Assert.Equal(
            Spoken("Run", volatileBadge, EnUs.Get("Tree_Badge_ChangedExternally")),
            run.AutomationName);
        Assert.Contains(nameof(TreeRowViewModel.AutomationName), changed);
    }

    // R174: UI Automation carries expanded, level and position, so the name must not repeat them.
    [Fact]
    public async Task AutomationName_ExpandingARow_LeavesItAlone()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_hkcu.Child("A"));
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        Assert.Equal(hkcu.DisplayName, hkcu.AutomationName);

        await ExpandAsync(ui, tree, hkcu);

        Assert.True(hkcu.IsExpanded);
        Assert.Equal(hkcu.DisplayName, hkcu.AutomationName);
    }

    [Fact]
    public async Task ParentFirstChildAndPosition_FollowTheVisibleRows()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(_hkcu.Child("A").Child("Deep").Child("Deeper"));
        fake.AddKey(_hkcu.Child("B"));
        fake.AddKey(_hkcu.Child("C"));
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        Assert.Null(tree.FirstChildOf(hkcu));
        Assert.Null(tree.ParentOf(hkcu));

        await ExpandAsync(ui, tree, hkcu);
        var a = RowAt(tree, _hkcu.Child("A"));
        await ExpandAsync(ui, tree, a);
        var deep = RowAt(tree, a.Path.Child("Deep"));
        await ExpandAsync(ui, tree, deep);
        var c = RowAt(tree, _hkcu.Child("C"));

        Assert.Same(a, tree.FirstChildOf(hkcu));
        Assert.Same(deep, tree.FirstChildOf(a));
        Assert.Null(tree.FirstChildOf(c));
        Assert.Same(hkcu, tree.ParentOf(c));
        Assert.Same(deep, tree.ParentOf(tree.FirstChildOf(deep)!));
        Assert.Equal((1, 3), tree.PositionOf(a));
        Assert.Equal((3, 3), tree.PositionOf(c));
        Assert.Equal((1, 1), tree.PositionOf(deep));
        var roots = tree.Rows.Where(row => row.Depth == 0).ToList();
        Assert.Equal(roots.Select((_, index) => (index + 1, roots.Count)), roots.Select(tree.PositionOf));

        // A row that isn't shown any more has no place.
        await RunOnUiAsync(ui, () => tree.Collapse(a));
        await ui.DrainAsync();
        Assert.Null(tree.ParentOf(deep));
        Assert.Null(tree.FirstChildOf(deep));
        Assert.Equal((0, 0), tree.PositionOf(deep));
    }

    [Fact]
    public async Task RealizeRow_NulName_DisplaysU2400()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = _hkcu.Child("Bad\0Name");
        fake.AddKey(key);
        var tree = NewTree(fake, ui);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var row = RowAt(tree, key);

        await RunOnUiAsync(ui, () => tree.OnRowRealized(row));
        await WhenAsync(ui, tree, row, () => row.HasChildren is not null);

        Assert.Equal("Bad\u2400Name", row.DisplayName);
        Assert.Equal("Bad\0Name", row.Path.Leaf);
        Assert.Equal("Bad\u2400Name", row.AutomationName);
    }

    [Fact]
    public async Task ShowTimestamps_RowsCarryLastWriteTime()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var lastWrite = fake.QueryKey(RegistryPath.ForRoot(RootKey.ClassesRoot), RegistryBitness.Bits64).LastWriteTime;
        Assert.NotNull(lastWrite);
        AddChildren(fake, _hkcu, 3);
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        var changed = new ConcurrentQueue<string?>();
        tree.PropertyChanged += (_, e) => changed.Enqueue(e.PropertyName);
        Assert.False(tree.ShowTimestamps);

        await RunOnUiAsync(ui, () => tree.ShowTimestamps = true);
        await ExpandAsync(ui, tree, hkcu);

        Assert.True(tree.ShowTimestamps);
        Assert.Contains(nameof(TreeViewModel.ShowTimestamps), changed);

        // The listing brings each key's time, so no row has to be queried for it.
        Assert.All(Children(tree, hkcu), row =>
        {
            Assert.Equal(lastWrite, row.LastWriteTime);
            Assert.Equal(0, fake.CallsFor(row.Path));
        });
    }

    [Fact]
    public async Task Reveal_DeepPath_ExpandsAncestorsAndSelects()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var deep = Key(_hklm, "SOFTWARE", "Contoso", "App", "Settings", "Deep");
        fake.AddKey(deep);
        fake.AddKey(Key(_hklm, "SOFTWARE", "Other"));
        fake.AddKey(Key(_hklm, "SYSTEM"));
        var tree = NewTree(fake, ui);

        // Key names match ignoring case, as the registry matches them.
        var row = await AwaitOnUiAsync(ui, () => tree.RevealAsync(Key(_hklm, "software", "CONTOSO", "app", "settings", "deep"), Token));
        await ui.DrainAsync();

        Assert.NotNull(row);
        Assert.Equal(deep, row.Path);
        Assert.Equal("Deep", row.DisplayName);
        Assert.Same(row, tree.Selected);
        Assert.Contains(row, tree.Rows);
        Assert.False(row.IsExpanded);
        for (var ancestor = deep.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            Assert.True(RowAt(tree, ancestor).IsExpanded, $"{ancestor} is not expanded.");
        }
    }

    [Fact]
    public async Task Reveal_MissingPath_ReturnsNearestExistingAncestorSelected()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var contoso = Key(_hkcu, "Software", "Contoso");
        fake.AddKey(contoso.Child("Present"));
        var tree = NewTree(fake, ui);

        var row = await AwaitOnUiAsync(ui, () => tree.RevealAsync(Key(contoso, "Missing", "Deeper"), Token));
        await ui.DrainAsync();

        Assert.NotNull(row);
        Assert.Equal(contoso, row.Path);
        Assert.Same(row, tree.Selected);
        Assert.True(row.IsExpanded);
    }

    [Fact]
    public async Task ExpandAllBelow_StopsAtLimit_AndReturnsTheCount()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();

        // 20 children with 24 children each: 500 keys below Big.
        var big = _hkcu.Child("Big");
        foreach (var child in AddChildren(fake, big, 20))
        {
            AddChildren(fake, big.Child(child), 24);
        }

        var tree = NewTree(fake, ui, expandAllLimit: 100);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var bigRow = RowAt(tree, big);
        var progress = new RecordingProgress();

        var expanded = await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(bigRow, progress, Token));
        await ui.DrainAsync();

        Assert.Equal(100, expanded);

        // A key is expanded once its subkeys are listed; one with none shows it has none.
        Assert.Equal(100, tree.Rows.Count(row => row.Path.IsSameOrDescendantOf(big) && (row.IsExpanded || row.HasChildren == false)));
        Assert.DoesNotContain(tree.Rows, row => row.IsLoading);
        Assert.NotEmpty(progress.Reports);
        Assert.All(progress.Reports, report => Assert.Equal(EnUs.Get("Tree_ExpandAll_Title"), report.Title));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void ExpandAllLimit_BelowOne_IsTenThousand(int limit)
    {
        using var ui = new TestDispatcher();

        var tree = NewTree(new FakeRegistrySource(), ui, limit);

        Assert.Equal(10_000, tree.ExpandAllLimit);
    }

    [Fact]
    public async Task ExpandAllLimit_Set_IsUsedByTheNextWalk()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var big = _hkcu.Child("Big");
        AddChildren(fake, big, 20);
        var tree = NewTree(fake, ui, expandAllLimit: 100);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));

        tree.ExpandAllLimit = 7;
        Assert.Equal(7, await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(RowAt(tree, big), null, Token)));

        // R147: below 1 means the default.
        tree.ExpandAllLimit = 0;
        Assert.Equal(TreeViewModel.DefaultExpandAllLimit, tree.ExpandAllLimit);
        Assert.Equal(21, await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(RowAt(tree, big), null, Token)));
    }

    [Fact]
    public async Task ExpandAllBelow_LimitBelowOne_StopsAtTenThousand()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var big = _hkcu.Child("Big");
        AddChildren(fake, big, 10_050);
        var tree = NewTree(fake, ui, expandAllLimit: 0);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var bigRow = RowAt(tree, big);

        var expanded = await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(bigRow, null, Token));

        // R147: below 1 means the default, 10,000: Big and the first 9,999 of its children.
        Assert.Equal(10_000, expanded);
    }

    [Fact]
    public async Task ExpandAllBelow_Cancel_LeavesNoRowLoading()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var big = _hkcu.Child("Big");
        AddChildren(fake, big.Child("A"), 2_000);
        fake.AddKey(big.Child("B"));
        fake.EnumerateDelayPerKey = TimeSpan.FromMicroseconds(50);
        var tree = NewTree(fake, ui);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var bigRow = RowAt(tree, big);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var expandAll = await RunOnUiAsync(ui, () =>
        {
            // Cancels as A's first batch arrives, while A is still being listed.
            tree.Rows.CollectionChanged += (_, _) =>
            {
                if (!cancellation.IsCancellationRequested && tree.Rows.Any(row => row.Depth == bigRow.Depth + 2))
                {
                    cancellation.Cancel();
                }
            };
            return tree.ExpandAllBelowAsync(bigRow, null, cancellation.Token);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => expandAll.WaitAsync(_timeout, Token));
        await ui.DrainAsync();
        Assert.DoesNotContain(tree.Rows, row => row.IsLoading);
    }

    [Fact]
    public async Task Collapse_RemovesDescendantRowsOnly()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(Key(_hkcu, "A", "A1", "A11"));
        fake.AddKey(Key(_hkcu, "A", "A2"));
        fake.AddKey(Key(_hkcu, "B", "B1"));
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        await ExpandAsync(ui, tree, hkcu);
        var a = RowAt(tree, _hkcu.Child("A"));
        var b = RowAt(tree, _hkcu.Child("B"));
        await ExpandAsync(ui, tree, a);
        await ExpandAsync(ui, tree, RowAt(tree, Key(_hkcu, "A", "A1")));
        await ExpandAsync(ui, tree, b);

        await RunOnUiAsync(ui, () => tree.Collapse(a));
        await ui.DrainAsync();

        Assert.Equal(
            new[] { _hkcu, _hkcu.Child("A"), _hkcu.Child("B"), Key(_hkcu, "B", "B1") },
            tree.Rows.Where(row => row.Path.Root == RootKey.CurrentUser).Select(row => row.Path));
        Assert.False(a.IsExpanded);
        Assert.True(a.HasChildren);
        Assert.True(b.IsExpanded);
        Assert.Equal(fake.Roots.Count + 3, tree.Rows.Count);
    }

    [Fact]
    public async Task Collapse_WhileExpanding_CancelsTheExpand()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        AddChildren(fake, _hkcu, 10_000);
        fake.EnumerateDelayPerKey = TimeSpan.FromMicroseconds(50);
        var tree = NewTree(fake, ui);
        var roots = tree.Rows.Count;
        var hkcu = RowAt(tree, _hkcu);

        var expand = await RunOnUiAsync(ui, () =>
        {
            var collapsed = false;
            tree.Rows.CollectionChanged += (_, _) =>
            {
                if (!collapsed)
                {
                    collapsed = true;
                    tree.Collapse(hkcu);
                }
            };
            return tree.ExpandAsync(hkcu, Token);
        });

        // A newer collapse ends the expand quietly: it does not throw.
        await expand.WaitAsync(_timeout, Token);
        await ui.DrainAsync();
        Assert.Equal(roots, tree.Rows.Count);
        Assert.False(hkcu.IsExpanded);
        Assert.False(hkcu.IsLoading);
    }

    [Fact]
    public async Task Expand_AgainWhileExpanding_RowsAppearOnce()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var names = AddChildren(fake, _hkcu, 1_000);
        fake.EnumerateDelayPerKey = TimeSpan.FromMicroseconds(50);
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        var second = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = await RunOnUiAsync(ui, () =>
        {
            tree.Rows.CollectionChanged += (_, _) =>
            {
                if (!second.Task.IsCompleted)
                {
                    second.SetResult(tree.ExpandAsync(hkcu, Token));
                }
            };
            return tree.ExpandAsync(hkcu, Token);
        });

        await first.WaitAsync(_timeout, Token);
        await (await second.Task.WaitAsync(_timeout, Token)).WaitAsync(_timeout, Token);
        await ui.DrainAsync();
        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), ChildNames(tree, hkcu));
        Assert.True(hkcu.IsExpanded);
        Assert.False(hkcu.IsLoading);
    }

    [Fact]
    public async Task Refresh_AddsNewKeys_RemovesGoneKeys_KeepsExpandedRows()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        fake.AddKey(Key(_hkcu, "A", "A1"));
        fake.AddKey(_hkcu.Child("B"));
        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);
        await ExpandAsync(ui, tree, hkcu);
        var a = RowAt(tree, _hkcu.Child("A"));
        await ExpandAsync(ui, tree, a);
        fake.AddKey(_hkcu.Child("C"));
        fake.Remove(_hkcu.Child("B"));

        await AwaitOnUiAsync(ui, () => tree.RefreshAsync(hkcu));
        await ui.DrainAsync();

        Assert.Equal(
            new[] { _hkcu, _hkcu.Child("A"), Key(_hkcu, "A", "A1"), _hkcu.Child("C") },
            tree.Rows.Where(row => row.Path.Root == RootKey.CurrentUser).Select(row => row.Path));
        Assert.Same(a, RowAt(tree, _hkcu.Child("A")));
        Assert.True(a.IsExpanded);
        Assert.NotNull(hkcu.LastWriteTime);
    }

    [Fact]
    public async Task Wow6432NodeRow_In64BitView_IsMarkedWow64Node()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var node = Key(_hklm, "SOFTWARE", "WOW6432Node");
        fake.AddKey(node.Child("Contoso"));
        fake.AddKey(Key(_hklm, "SOFTWARE", "Contoso"));
        var tree = NewTree(fake, ui, bitness: RegistryBitness.Bits64);

        await AwaitOnUiAsync(ui, () => tree.RevealAsync(node.Child("Contoso"), Token));
        await ui.DrainAsync();

        Assert.Equal(Wow64Status.Wow64Node, RowAt(tree, node).Wow64);
        Assert.Equal(Wow64Status.Wow64Node, RowAt(tree, node.Child("Contoso")).Wow64);
        Assert.Equal(Wow64Status.Redirected, RowAt(tree, Key(_hklm, "SOFTWARE", "Contoso")).Wow64);
        Assert.Equal(Wow64Status.NotAffected, RowAt(tree, _hklm.Child("SOFTWARE")).Wow64);
    }

    // Review Focus 2: names regedit can't carry are shown as the source gives them, never trimmed.
    [Fact]
    public async Task Expand_UnusualNames_ShownAsTheyAre()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        string[] names = [" Spaced ", "a/b", "..", new string('k', 255)];
        foreach (var name in names)
        {
            fake.AddKey(_hkcu.Child(name));
        }

        var tree = NewTree(fake, ui);
        var hkcu = RowAt(tree, _hkcu);

        await ExpandAsync(ui, tree, hkcu);
        var revealed = await AwaitOnUiAsync(ui, () => tree.RevealAsync(_hkcu.Child(" Spaced "), Token));
        await ui.DrainAsync();

        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), ChildNames(tree, hkcu));
        Assert.All(Children(tree, hkcu), row => Assert.Equal(row.Path.Leaf, row.DisplayName));
        Assert.Equal(" Spaced ", revealed?.DisplayName);
    }

    // Review Focus 3: keys deleted or re-permissioned between the listing and the walk.
    [Fact]
    public async Task ExpandAllBelow_KeysGoneOrDeniedAfterListing_SkipsThemWithoutThrowing()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var big = _hkcu.Child("Big");
        foreach (var name in new[] { "A", "B", "C" })
        {
            fake.AddKey(Key(big, name, name + "1"));
        }

        var tree = NewTree(fake, ui);
        await ExpandAsync(ui, tree, RowAt(tree, _hkcu));
        var bigRow = RowAt(tree, big);
        await ExpandAsync(ui, tree, bigRow);
        var c = RowAt(tree, big.Child("C"));
        fake.Remove(big.Child("A"));
        fake.Deny(big.Child("C"));

        var expanded = await AwaitOnUiAsync(ui, () => tree.ExpandAllBelowAsync(bigRow, null, Token));
        await ui.DrainAsync();

        // Big, B and B1: A's row is gone and C shows a lock.
        Assert.Equal(3, expanded);
        Assert.Equal(
            new[] { big, big.Child("B"), Key(big, "B", "B1"), big.Child("C") },
            tree.Rows.Where(row => row.Path.IsSameOrDescendantOf(big)).Select(row => row.Path));
        Assert.Equal(KeyAccess.Denied, c.Access);
        Assert.False(c.HasChildren);
        Assert.DoesNotContain(tree.Rows, row => row.IsLoading);
    }

    private static TreeViewModel NewTree(
        IRegistrySource source, TestDispatcher ui, int expandAllLimit = 0, RegistryBitness bitness = RegistryBitness.Bits64) =>
        new(source, ui, bitness, expandAllLimit, EnUs.Get);

    private static RegistryPath Key(RegistryPath parent, params string[] names) =>
        names.Aggregate(parent, (path, name) => path.Child(name));

    // Adds count children named Key00000, Key00001 and so on, and returns their names.
    private static List<string> AddChildren(FakeRegistrySource fake, RegistryPath parent, int count)
    {
        var names = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var name = string.Create(CultureInfo.InvariantCulture, $"Key{i:D5}");
            fake.AddKey(parent.Child(name));
            names.Add(name);
        }

        return names;
    }

    // Read these only while nothing is running: after DrainAsync or WhenAsync.
    private static TreeRowViewModel RowAt(TreeViewModel tree, RegistryPath path) => tree.Rows.Single(row => row.Path == path);

    private static List<TreeRowViewModel> Children(TreeViewModel tree, TreeRowViewModel parent)
    {
        var children = new List<TreeRowViewModel>();
        for (var i = tree.Rows.IndexOf(parent) + 1; i < tree.Rows.Count && tree.Rows[i].Depth > parent.Depth; i++)
        {
            if (tree.Rows[i].Depth == parent.Depth + 1)
            {
                children.Add(tree.Rows[i]);
            }
        }

        return children;
    }

    private static IEnumerable<string> ChildNames(TreeViewModel tree, TreeRowViewModel parent) =>
        Children(tree, parent).Select(row => row.Path.Leaf);

    // A row's screen-reader name, joined as the .resw joins it.
    private static string Spoken(params string[] parts) =>
        parts.Aggregate((name, part) => string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(EnUs.Get("Tree_Row_Join")), name, part));

    private static async Task ExpandAsync(TestDispatcher ui, TreeViewModel tree, TreeRowViewModel row)
    {
        await AwaitOnUiAsync(ui, () => tree.ExpandAsync(row, Token));
        await ui.DrainAsync();
    }

    // Runs a call on the UI thread, as the view makes it, and returns what it returned.
    private static async Task<T> RunOnUiAsync<T>(TestDispatcher ui, Func<T> call)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return await result.Task.WaitAsync(_timeout, Token);
    }

    private static async Task RunOnUiAsync(TestDispatcher ui, Action call) => await RunOnUiAsync(ui, () =>
    {
        call();
        return true;
    });

    // Starts a tree call on the UI thread and waits for the task it returns.
    private static async Task<T> AwaitOnUiAsync<T>(TestDispatcher ui, Func<Task<T>> call) =>
        await (await RunOnUiAsync(ui, call)).WaitAsync(_timeout, Token);

    private static async Task AwaitOnUiAsync(TestDispatcher ui, Func<Task> call) =>
        await (await RunOnUiAsync(ui, call)).WaitAsync(_timeout, Token);

    // Completes once the condition holds on the UI thread. It is checked there now and after every
    // change to the rows or to the row, so the wait follows the tree's own posts.
    private static async Task WhenAsync(TestDispatcher ui, TreeViewModel tree, TreeRowViewModel row, Func<bool> condition)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check()
        {
            if (condition())
            {
                reached.TrySetResult();
            }
        }

        ui.Post(() =>
        {
            tree.Rows.CollectionChanged += (_, _) => Check();
            row.PropertyChanged += (_, _) => Check();
            Check();
        });
        await reached.Task.WaitAsync(_timeout, Token);
        await ui.DrainAsync();
    }

    // Records reports on the thread that made them; Progress<T> would post them to the UI thread.
    private sealed class RecordingProgress : IProgress<OperationProgress>
    {
        public ConcurrentQueue<OperationProgress> Reports { get; } = new();

        public void Report(OperationProgress value) => Reports.Enqueue(value);
    }
}
