using System.Collections.Concurrent;
using HiveMind.ViewModels.Services;
using Microsoft.Extensions.Time.Testing;

namespace HiveMind.ViewModels.Tests;

public sealed class OperationRunnerTests
{
    // The caller's title, passed through as it is: the runner words nothing of its own here.
    private const string Title = "Exporting HKLM\\SOFTWARE";

    private static readonly TimeSpan _showAfter = TimeSpan.FromMilliseconds(500);

    // Bounds every wait on the work, so a broken runner fails the test instead of hanging it.
    private static readonly TimeSpan _workTimeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunAsync_RunsWorkOffTheUiThread_AndReturnsItsResult()
    {
        using var ui = new TestDispatcher();
        var runner = new OperationRunner(ui, new RecordingNotices(), new FakeTimeProvider(), EnUs.Get);
        var workThread = 0;
        var started = new TaskCompletionSource<Task<int>>(TaskCreationOptions.RunContinuationsAsynchronously);

        ui.Post(() => started.SetResult(runner.RunAsync(Title, (_, _) =>
        {
            workThread = Environment.CurrentManagedThreadId;
            return 42;
        })));

        Assert.Equal(42, await await started.Task.WaitAsync(_workTimeout, Token));
        Assert.NotEqual(0, workThread);
        Assert.NotEqual(ui.UiThreadId, workThread);
        await ui.DrainAsync();
        Assert.Empty(runner.Running);
    }

    [Fact]
    public async Task RunAsync_Cancel_ThrowsOperationCanceled_AndRemovesTheOperation()
    {
        using var ui = new TestDispatcher();
        var time = new FakeTimeProvider();
        var runner = new OperationRunner(ui, new RecordingNotices(), time, EnUs.Get);
        var task = runner.RunAsync(Title, (_, token) =>
        {
            token.WaitHandle.WaitOne(_workTimeout);
            token.ThrowIfCancellationRequested();
            return 0;
        });

        time.Advance(_showAfter);
        await ui.DrainAsync();
        Assert.Single(runner.Running).Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        await ui.DrainAsync();
        Assert.Empty(runner.Running);
    }

    [Fact]
    public async Task RunAsync_BackgroundOperationFinishes_PostsSuccessToast()
    {
        using var ui = new TestDispatcher();
        using var gate = new ManualResetEventSlim();
        var time = new FakeTimeProvider();
        var notices = new RecordingNotices();
        var runner = new OperationRunner(ui, notices, time, EnUs.Get);
        var task = runner.RunAsync(Title, (_, token) => gate.Wait(_workTimeout, token));

        time.Advance(_showAfter);
        await ui.DrainAsync();
        var operation = Assert.Single(runner.Running);
        operation.SendToBackground();
        Assert.True(operation.IsBackground);
        gate.Set();

        Assert.True(await task.WaitAsync(_workTimeout, Token));
        await ui.DrainAsync();
        var toast = Assert.Single(notices.Toasts);
        Assert.Equal(NoticeSeverity.Success, toast.Severity);
        Assert.Equal(Title, toast.Title);
        Assert.Equal(EnUs.Get("Operation_Completed_Message"), toast.Message);
        Assert.Empty(notices.Shown);
        Assert.Empty(runner.Running);
    }

    // The runner shows nothing for the first 500 ms, so a quick operation doesn't flash.
    [Fact]
    public async Task RunAsync_ShowsTheOperationOnlyAfter500Ms()
    {
        using var ui = new TestDispatcher();
        using var gate = new ManualResetEventSlim();
        var time = new FakeTimeProvider();
        var runner = new OperationRunner(ui, new RecordingNotices(), time, EnUs.Get);
        var task = runner.RunAsync(Title, (_, token) => gate.Wait(_workTimeout, token));

        time.Advance(_showAfter - TimeSpan.FromMilliseconds(1));
        await ui.DrainAsync();
        Assert.Empty(runner.Running);

        time.Advance(TimeSpan.FromMilliseconds(1));
        await ui.DrainAsync();
        Assert.Equal(Title, Assert.Single(runner.Running).Title);

        gate.Set();
        await task.WaitAsync(_workTimeout, Token);
        await ui.DrainAsync();
        Assert.Empty(runner.Running);
    }

    [Fact]
    public async Task RunAsync_QuickOperation_IsNeverShown_AndToastsNothing()
    {
        using var ui = new TestDispatcher();
        var time = new FakeTimeProvider();
        var notices = new RecordingNotices();
        var runner = new OperationRunner(ui, notices, time, EnUs.Get);

        Assert.Equal(7, await runner.RunAsync(Title, (_, _) => 7).WaitAsync(_workTimeout, Token));
        time.Advance(_showAfter);
        await ui.DrainAsync();

        Assert.Empty(runner.Running);
        Assert.Empty(notices.Toasts);
    }

    [Fact]
    public async Task RunAsync_Progress_ReachesTheOperationOnTheUiThread()
    {
        using var ui = new TestDispatcher();
        using var proceed = new ManualResetEventSlim();
        using var reported = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        var time = new FakeTimeProvider();
        var runner = new OperationRunner(ui, new RecordingNotices(), time, EnUs.Get);
        var progress = new OperationProgress("Keys", 0.25, @"HKLM\SOFTWARE\Contoso");
        var task = runner.RunAsync(Title, (report, token) =>
        {
            proceed.Wait(_workTimeout, token);
            report.Report(progress);
            reported.Set();
            return gate.Wait(_workTimeout, token);
        });

        time.Advance(_showAfter);
        await ui.DrainAsync();
        var operation = Assert.Single(runner.Running);
        Assert.Null(operation.Progress);
        var changedOn = new ConcurrentQueue<int>();
        operation.PropertyChanged += (_, _) => changedOn.Enqueue(Environment.CurrentManagedThreadId);

        proceed.Set();
        Assert.True(reported.Wait(_workTimeout, Token));
        await ui.DrainAsync();
        Assert.Equal(progress, operation.Progress);
        Assert.Equal([ui.UiThreadId], changedOn.Distinct());

        gate.Set();
        await task.WaitAsync(_workTimeout, Token);
        await ui.DrainAsync();
        Assert.Empty(runner.Running);
    }

    [Fact]
    public async Task RunAsync_WorkThrows_RethrowsAndRemovesTheOperation()
    {
        using var ui = new TestDispatcher();
        using var gate = new ManualResetEventSlim();
        var time = new FakeTimeProvider();
        var notices = new RecordingNotices();
        var runner = new OperationRunner(ui, notices, time, EnUs.Get);
        var task = runner.RunAsync<int>(Title, (_, token) =>
        {
            gate.Wait(_workTimeout, token);
            throw new InvalidDataException("The work failed.");
        });

        time.Advance(_showAfter);
        await ui.DrainAsync();
        Assert.Single(runner.Running).SendToBackground();
        gate.Set();

        await Assert.ThrowsAsync<InvalidDataException>(() => task);
        await ui.DrainAsync();
        Assert.Empty(runner.Running);

        // The caller shows the error, with its details; the runner adds no toast of its own.
        Assert.Empty(notices.Toasts);
    }

    private sealed class RecordingNotices : INotificationService
    {
        private readonly Lock _gate = new();
        private readonly List<Notice> _shown = [];
        private readonly List<Notice> _toasts = [];

        public IReadOnlyList<Notice> Shown
        {
            get
            {
                lock (_gate)
                {
                    return [.. _shown];
                }
            }
        }

        public IReadOnlyList<Notice> Toasts
        {
            get
            {
                lock (_gate)
                {
                    return [.. _toasts];
                }
            }
        }

        public IReadOnlyList<Notice> Active => Shown;

        public void Show(Notice notice)
        {
            lock (_gate)
            {
                _shown.Add(notice);
            }
        }

        public void Toast(Notice notice)
        {
            lock (_gate)
            {
                _toasts.Add(notice);
            }
        }

        public void Dismiss(Notice notice)
        {
            lock (_gate)
            {
                _shown.Remove(notice);
            }
        }
    }
}
