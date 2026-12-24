using System.Collections.Concurrent;
using HiveMind.Core.Registry;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Details;

namespace HiveMind.ViewModels.Tests;

// Watches open on the thread pool, so every test waits for WhenOpenedAsync after SetVisible, and for
// the UI thread's queue after a change. The fake's RaiseChanged runs the callbacks on the calling
// thread, as a live watch runs them on a thread of its own.
public sealed class WatchCoordinatorTests
{
    // Bounds every wait, so a broken coordinator fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static readonly RegistryPath _hklm = RegistryPath.ForRoot(RootKey.LocalMachine);
    private static readonly RegistryPath _software = RegistryPath.ForRoot(RootKey.CurrentUser).Child("Software");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Watch_AtMost64Keys_LatestVisibleWin()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var first = Keys(fake, "First", 100);
        var second = Keys(fake, "Second", 100);
        using var watch = new WatchCoordinator(fake, ui);

        watch.SetVisible(first, RegistryBitness.Bits64);
        await OpenedAsync(watch);
        watch.SetVisible(second, RegistryBitness.Bits64);
        await OpenedAsync(watch);

        Assert.Equal(WatchCoordinator.MaxWatchedKeys, watch.WatchedCount);
        Assert.Equal(64, watch.WatchedCount);
        Assert.All(second.Take(64), key => Assert.Equal(1, fake.WatchesOn(key)));
        Assert.All(second.Skip(64), key => Assert.Equal(0, fake.WatchesOn(key)));
        Assert.All(first, key => Assert.Equal(0, fake.WatchesOn(key)));
    }

    [Fact]
    public async Task Watch_Change_RaisesKeyChangedOnTheUiThread()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Watched", 1)[0];
        using var watch = new WatchCoordinator(fake, ui);
        var raised = Record(watch);

        watch.SetVisible([key], RegistryBitness.Bits64);
        await OpenedAsync(watch);
        fake.RaiseChanged(key);
        await ui.DrainAsync();
        await OpenedAsync(watch);

        Assert.Equal((key, ui.UiThreadId), Assert.Single(raised));
    }

    [Fact]
    public async Task SetVisible_DisposesWatchesNoLongerVisible()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var keys = Keys(fake, "Key", 2);
        var (a, b) = (keys[0], keys[1]);
        using var watch = new WatchCoordinator(fake, ui);

        watch.SetVisible([a, b], RegistryBitness.Bits64);
        await OpenedAsync(watch);
        watch.SetVisible([b], RegistryBitness.Bits64);
        await OpenedAsync(watch);

        Assert.Equal(0, fake.WatchesOn(a));
        Assert.Equal(1, fake.WatchesOn(b));

        // B kept its watch: its one Watch call is the first.
        Assert.Equal(1, fake.CallsFor(b));
        Assert.Equal(1, watch.WatchedCount);
    }

    [Fact]
    public async Task Watch_ThousandSignals_RaiseKeyChangedOnce()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Busy", 1)[0];
        using var watch = new WatchCoordinator(fake, ui);
        var raised = Record(watch);

        watch.SetVisible([key], RegistryBitness.Bits64);
        await OpenedAsync(watch);

        // Raised on the UI thread, so every signal arrives before the first post can run.
        await RunOnUiAsync(ui, () =>
        {
            for (var i = 0; i < 1_000; i++)
            {
                fake.RaiseChanged(key);
            }
        });
        await ui.DrainAsync();
        await OpenedAsync(watch);
        await ui.DrainAsync();

        Assert.Equal((key, ui.UiThreadId), Assert.Single(raised));
    }

    [Fact]
    public async Task Watch_Change_ReplacesTheWatch()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Recreated", 1)[0];
        using var watch = new WatchCoordinator(fake, ui);

        watch.SetVisible([key], RegistryBitness.Bits64);
        await OpenedAsync(watch);
        fake.RaiseChanged(key);
        await ui.DrainAsync();
        await OpenedAsync(watch);

        Assert.Equal(1, fake.WatchesOn(key));
        Assert.Equal(2, fake.CallsFor(key));
        Assert.Equal(1, watch.WatchedCount);

        // R72: the reopen, started on the UI thread, ran on the thread pool.
        Assert.Equal(0, fake.CallsOnThread(ui.UiThreadId));
    }

    [Fact]
    public async Task Watch_KeyGone_IsDropped()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Doomed", 1)[0];
        using var watch = new WatchCoordinator(fake, ui);
        var raised = Record(watch);

        watch.SetVisible([key], RegistryBitness.Bits64);
        await OpenedAsync(watch);
        fake.Remove(key);
        fake.RaiseChanged(key);
        await ui.DrainAsync();
        await OpenedAsync(watch);

        Assert.Equal((key, ui.UiThreadId), Assert.Single(raised));
        Assert.Equal(0, watch.WatchedCount);
        Assert.Equal(0, fake.WatchesOn(key));
    }

    [Fact]
    public async Task Watch_SourceWithoutWatch_WatchesNothing()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Unwatched", 1)[0];
        using var watch = new WatchCoordinator(new CapabilityMaskingSource(fake, SourceCapabilities.Watch), ui);

        watch.SetVisible([key], RegistryBitness.Bits64);
        Assert.Equal(0, watch.WatchedCount);
        await OpenedAsync(watch);

        Assert.Equal(0, watch.WatchedCount);
        Assert.Equal(0, fake.CallsFor(key));
    }

    [Fact]
    public async Task Watch_ProtectedKeys_AreNeverWatched()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Open", 1)[0];
        var sam = _hklm.Child("SAM");
        var security = _hklm.Child("SECURITY");
        using var watch = new WatchCoordinator(fake, ui);

        watch.SetVisible([sam, security.Child("Policy"), key], RegistryBitness.Bits64);
        Assert.Equal(1, watch.WatchedCount);
        await OpenedAsync(watch);

        Assert.Equal(1, watch.WatchedCount);
        Assert.Equal(0, fake.CallsFor(sam));
        Assert.Equal(0, fake.CallsFor(security));
        Assert.Equal(1, fake.WatchesOn(key));
    }

    [Fact]
    public async Task Watch_MissingKey_IsSkippedQuietly()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var key = Keys(fake, "Present", 1)[0];
        var missing = _software.Child("Missing");
        using var watch = new WatchCoordinator(fake, ui);

        watch.SetVisible([missing, key], RegistryBitness.Bits64);
        await OpenedAsync(watch);

        Assert.Equal(1, watch.WatchedCount);
        Assert.Equal(0, fake.WatchesOn(missing));
        Assert.Equal(1, fake.WatchesOn(key));
    }

    [Fact]
    public async Task Dispose_DisposesEveryWatch_AndDropsLateSignals()
    {
        using var ui = new TestDispatcher();
        var fake = new FakeRegistrySource();
        var keys = Keys(fake, "Key", 3);
        using var watch = new WatchCoordinator(fake, ui);
        var raised = Record(watch);

        watch.SetVisible([keys[0], keys[1]], RegistryBitness.Bits64);
        await OpenedAsync(watch);

        // The signal's post is queued behind this action, so it runs after the dispose.
        await RunOnUiAsync(ui, () =>
        {
            fake.RaiseChanged(keys[0]);
            watch.Dispose();
        });
        await ui.DrainAsync();

        Assert.Empty(raised);
        Assert.Equal(0, watch.WatchedCount);
        Assert.All(keys, key => Assert.Equal(0, fake.WatchesOn(key)));
        Assert.Throws<ObjectDisposedException>(() => watch.SetVisible([keys[2]], RegistryBitness.Bits64));

        // An open that finishes after the dispose disposes its own watch.
        var late = new WatchCoordinator(fake, ui);
        late.SetVisible([keys[2]], RegistryBitness.Bits64);
        late.Dispose();
        await OpenedAsync(late);
        Assert.Equal(0, fake.WatchesOn(keys[2]));
    }

    // Adds count keys below HKCU\Software and returns them in order.
    private static RegistryPath[] Keys(FakeRegistrySource fake, string prefix, int count)
    {
        var keys = new RegistryPath[count];
        for (var i = 0; i < count; i++)
        {
            keys[i] = _software.Child($"{prefix}{i:D3}");
            fake.AddKey(keys[i]);
        }

        return keys;
    }

    // Records each KeyChanged with the thread it was raised on.
    private static ConcurrentQueue<(RegistryPath Key, int ThreadId)> Record(WatchCoordinator watch)
    {
        var raised = new ConcurrentQueue<(RegistryPath Key, int ThreadId)>();
        watch.KeyChanged += key => raised.Enqueue((key, Environment.CurrentManagedThreadId));
        return raised;
    }

    private static Task OpenedAsync(WatchCoordinator watch) => watch.WhenOpenedAsync().WaitAsync(_timeout, Token);

    // Runs an action on the UI thread and waits for it.
    private static async Task RunOnUiAsync(TestDispatcher ui, Action call)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() =>
        {
            try
            {
                call();
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        await done.Task.WaitAsync(_timeout, Token);
    }
}
