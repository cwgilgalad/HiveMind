using HiveMind.Core.Registry;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Tree;

namespace HiveMind.ViewModels.Tests;

// The tests call the selection on the UI thread, as the view does. Its guard hands them each task it
// starts, so they wait for those and never sleep; the clock is a fake.
public sealed class TreeSelectionTests
{
    private static readonly RegistryPath _hkcu = RegistryPath.ForRoot(RootKey.CurrentUser);
    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly string[] _keys = ["A", "B", "C", "D", "E"];

    [Fact]
    public async Task Select_FiveQuickCalls_NavigateOnceToTheLast()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        foreach (var key in _keys)
        {
            await t.DoAsync(selection => selection.Select(t.Row(_hkcu.Child(key))));
            Assert.Equal(_hkcu.Child(key), t.Tab.Tree.Selected?.Path);
            t.Services.Time.Advance(TreeSelection.Delay / 2);
            await t.SettleAsync();
        }

        Assert.Empty(t.Tab.History.Entries);
        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();

        Assert.Equal([_hkcu.Child("E")], t.Tab.History.Entries);
        Assert.Equal(_hkcu.Child("E"), t.Tab.CurrentKey);
        Assert.Equal(1, t.Started);
    }

    [Fact]
    public async Task Open_DuringTheWait_NavigatesOnce()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        await t.DoAsync(selection =>
        {
            selection.Select(t.Row(_hkcu.Child("A")));
            selection.Open(t.Row(_hkcu.Child("B")));
        });
        await t.SettleAsync();
        Assert.Equal(_hkcu.Child("B"), t.Tab.CurrentKey);

        t.Services.Time.Advance(TreeSelection.Delay * 2);
        await t.SettleAsync();
        Assert.Equal([_hkcu.Child("B")], t.Tab.History.Entries);
        Assert.Equal(1, t.Started);
    }

    [Fact]
    public async Task SelectAndOpen_TheCurrentKey_DoNotNavigate()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);
        await t.OpenAsync(_hkcu.Child("A"));

        await t.DoAsync(selection =>
        {
            selection.Select(t.Row(_hkcu.Child("B")));
            selection.Select(t.Row(_hkcu.Child("A")));
        });
        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();
        await t.OpenAsync(_hkcu.Child("A"));

        Assert.Equal(1, t.Started);
        Assert.Equal(_hkcu.Child("A"), t.Tab.Tree.Selected?.Path);
    }

    [Fact]
    public async Task Select_WhileAnotherKeyIsOpening_KeepsTheNewSelection()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        await t.DoAsync(selection =>
        {
            selection.Open(t.Row(_hkcu.Child("A")));
            selection.Select(t.Row(_hkcu.Child("B")));
        });
        await t.SettleAsync();
        Assert.Equal(_hkcu.Child("B"), t.Tab.Tree.Selected?.Path);

        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();
        Assert.Equal(_hkcu.Child("B"), t.Tab.CurrentKey);
    }

    [Fact]
    public async Task Select_AwayAndBack_WhileGoBackIsOpening_LeavesTheHistoryAsItWas()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);
        await t.OpenAsync(_hkcu.Child("A"));
        await t.OpenAsync(_hkcu.Child("B"));

        var back = Task.CompletedTask;
        await t.DoAsync(selection =>
        {
            back = t.Tab.GoBackAsync();
            selection.Select(t.Row(_hkcu.Child("C")));
            selection.Select(t.Row(_hkcu.Child("B")));
        });
        await back;
        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();

        Assert.Equal(_hkcu.Child("B"), t.Tab.CurrentKey);
        Assert.True(t.Tab.CanGoBack);
        Assert.False(t.Tab.CanGoForward);
    }

    [Fact]
    public async Task Select_ThenAnotherNavigation_LeavesThatOneAlone()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        await t.DoAsync(selection => selection.Select(t.Row(_hkcu.Child("A"))));
        await t.Services.AwaitOnUiAsync(() => t.Tab.NavigateAsync(_hkcu.Child("B")));
        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();

        Assert.Equal(_hkcu.Child("B"), t.Tab.CurrentKey);
        Assert.Equal([_hkcu.Child("B")], t.Tab.History.Entries);
    }

    [Fact]
    public async Task Expand_ACollapsedRow_Expands()
    {
        using var t = new Session();
        var root = t.Row(_hkcu);

        Assert.True(await t.DoAsync(selection => selection.Expand(root)));
        await t.SettleAsync();

        Assert.True(root.IsExpanded);
        Assert.Contains(t.Tab.Tree.Rows, row => row.Path == _hkcu.Child("A"));
        Assert.Null(t.Tab.CurrentKey);
    }

    [Fact]
    public async Task Expand_AnExpandedRow_SelectsItsFirstChild_AfterTheWait()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        Assert.True(await t.DoAsync(selection => selection.Expand(t.Row(_hkcu))));
        await t.SettleAsync();
        Assert.Equal(_hkcu.Child("A"), t.Tab.Tree.Selected?.Path);
        Assert.Null(t.Tab.CurrentKey);

        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();
        Assert.Equal(_hkcu.Child("A"), t.Tab.CurrentKey);
    }

    [Fact]
    public async Task Expand_ARowWithoutChildren_DoesNothing()
    {
        using var t = new Session();
        await t.ExpandAsync(_hklm);

        // SAM is locked, so it has no children to show (SEC-06).
        Assert.False(await t.DoAsync(selection => selection.Expand(t.Row(_hklm.Child("SAM")))));
        await t.SettleAsync();

        Assert.Equal(0, t.Started);
        Assert.Null(t.Tab.Tree.Selected);
    }

    [Fact]
    public async Task Collapse_ACollapsedRow_SelectsItsParent_AndARootStays()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        Assert.True(await t.DoAsync(selection => selection.Collapse(t.Row(_hkcu.Child("C")))));
        Assert.Equal(_hkcu, t.Tab.Tree.Selected?.Path);
        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();
        Assert.Equal(_hkcu, t.Tab.CurrentKey);

        Assert.False(await t.DoAsync(selection => selection.Collapse(t.Row(_hklm))));
    }

    [Fact]
    public async Task Collapse_AnExpandedRow_Collapses_AndLeavesTheKeyAlone()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);
        await t.OpenAsync(_hklm);

        Assert.True(await t.DoAsync(selection => selection.Collapse(t.Row(_hkcu))));
        await t.SettleAsync();

        Assert.False(t.Row(_hkcu).IsExpanded);
        Assert.Equal(_hklm, t.Tab.CurrentKey);
        Assert.Equal(_hklm, t.Tab.Tree.Selected?.Path);
    }

    [Fact]
    public async Task Collapse_AboveTheCurrentKey_OpensTheRow()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);
        await t.ExpandAsync(_hkcu.Child("A"));
        await t.OpenAsync(_hkcu.Child("A").Child("Below"));

        Assert.True(await t.DoAsync(selection => selection.Collapse(t.Row(_hkcu))));
        await t.SettleAsync();

        Assert.False(t.Row(_hkcu).IsExpanded);
        Assert.Equal(_hkcu, t.Tab.CurrentKey);
        Assert.Equal(_hkcu, t.Tab.Tree.Selected?.Path);
    }

    [Fact]
    public async Task ADeletedKey_DoesNotNavigate()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);
        await t.OpenAsync(_hkcu.Child("A"));

        // B goes away while its row waits, and the tree selects the root key instead.
        await t.DoAsync(selection => selection.Select(t.Row(_hkcu.Child("B"))));
        t.Services.Fake.Remove(_hkcu.Child("B"));
        await t.Services.AwaitOnUiAsync(() => t.Tab.Tree.RefreshAsync(t.Row(_hkcu)));
        await t.SettleAsync();
        Assert.Equal(_hkcu, t.Tab.Tree.Selected?.Path);

        t.Services.Time.Advance(TreeSelection.Delay);
        await t.SettleAsync();
        Assert.Equal(1, t.Started);
        Assert.Equal(_hkcu.Child("A"), t.Tab.CurrentKey);
    }

    [Fact]
    public async Task AfterDispose_NothingHappens()
    {
        using var t = new Session();
        await t.ExpandAsync(_hkcu);

        await t.DoAsync(selection =>
        {
            selection.Select(t.Row(_hkcu.Child("A")));
            selection.Dispose();
            selection.Select(t.Row(_hkcu.Child("B")));
            selection.Open(t.Row(_hkcu.Child("C")));
            Assert.False(selection.Expand(t.Row(_hklm)));
            Assert.False(selection.Collapse(t.Row(_hkcu)));
            selection.Dispose();
        });
        t.Services.Time.Advance(TreeSelection.Delay * 2);
        await t.SettleAsync();

        Assert.Equal(0, t.Started);
        Assert.Null(t.Tab.CurrentKey);
    }

    // A tab over a small registry and its selection, with what the selection started.
    private sealed class Session : IDisposable
    {
        private readonly List<Task> _started = [];
        private readonly TreeSelection _selection;

        public Session()
        {
            foreach (var key in _keys)
            {
                Services.Fake.AddKey(_hkcu.Child(key));
            }

            Services.Fake.AddKey(_hkcu.Child("A").Child("Below"));
            Services.Fake.AddKey(_hklm.Child("SAM"));
            Tab = Services.NewTab();
            _selection = new TreeSelection(Tab, Services.Time, Services.Ui, action =>
            {
                var task = action();
                _started.Add(task);
                return task;
            });
        }

        public TestServices Services { get; } = new();

        public KeyTabViewModel Tab { get; }

        /// <summary>How many calls of the tab or the tree the selection started.</summary>
        public int Started => _started.Count;

        public TreeRowViewModel Row(RegistryPath path) => Tab.Tree.Rows.Single(row => row.Path == path);

        public Task<T> DoAsync<T>(Func<TreeSelection, T> call) => Services.RunOnUiAsync(() => call(_selection));

        public Task<bool> DoAsync(Action<TreeSelection> call) => DoAsync(selection =>
        {
            call(selection);
            return true;
        });

        public async Task ExpandAsync(RegistryPath path)
        {
            await Services.AwaitOnUiAsync(() => Tab.Tree.ExpandAsync(Row(path)));
            await Services.Ui.DrainAsync();
        }

        public async Task OpenAsync(RegistryPath path)
        {
            await DoAsync(selection => selection.Open(Row(path)));
            await SettleAsync();
        }

        /// <summary>Waits until all that the selection started has ended and shows.</summary>
        public async Task SettleAsync()
        {
            await Services.Ui.DrainAsync();
            await Services.AwaitOnUiAsync(() => Task.WhenAll(_started));
            await Services.Ui.DrainAsync();
        }

        public void Dispose()
        {
            _selection.Dispose();
            Tab.Dispose();
            Services.Dispose();
        }
    }
}
