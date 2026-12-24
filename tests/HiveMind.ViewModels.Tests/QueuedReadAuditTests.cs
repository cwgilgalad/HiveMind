using System.Collections.Concurrent;
using System.Globalization;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

// The queue over a fake journal that a test can block or make fail. No test sleeps: each waits on a
// gate, on FlushAsync or on the UI thread's DrainAsync.
public sealed class QueuedReadAuditTests
{
    // Bounds every wait, so a broken queue fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Record_Navigation_VerboseOn_ReturnsBeforeTheJournalWrites()
    {
        using var ui = new TestDispatcher();
        using var gate = new ManualResetEventSlim();
        var journal = new FakeAuditSink(_ => gate.Wait(_timeout, CancellationToken.None));
        var queue = NewQueue(journal, ui, new RecordingNotices());
        Task flush;
        try
        {
            // On the pool, so a Record that waits for the journal fails here instead of blocking the test.
            await Task.Run(() => queue.Record(JournalAction.Navigation, Body("a")), Token).WaitAsync(_timeout, Token);

            Assert.Empty(journal.Written);
            flush = queue.FlushAsync();
            Assert.False(flush.IsCompleted);
        }
        finally
        {
            gate.Set();
        }

        await flush.WaitAsync(_timeout, Token);
        Assert.Equal([(JournalAction.Navigation, "a")], journal.Written);
    }

    [Fact]
    public async Task Record_NavigationsAndSearches_AreWrittenInOrder()
    {
        using var ui = new TestDispatcher();
        var journal = new FakeAuditSink();
        var queue = NewQueue(journal, ui, new RecordingNotices());
        var asked = Enumerable.Range(0, 200)
            .Select(i => (Action: i % 3 == 0 ? JournalAction.Search : JournalAction.Navigation, Target: Name(i)))
            .ToList();

        foreach (var (action, target) in asked)
        {
            queue.Record(action, Body(target));
        }

        await queue.FlushAsync().WaitAsync(_timeout, Token);
        Assert.Equal(asked.Select(a => (a.Action, (string?)a.Target)), journal.Written);
    }

    [Fact]
    public async Task Record_FromManyThreads_WritesEachOnce_OneAtATime()
    {
        using var ui = new TestDispatcher();
        var writing = 0;
        var overlapped = false;
        var journal = new FakeAuditSink(_ =>
        {
            overlapped |= Interlocked.Increment(ref writing) != 1;
            Thread.Yield();
            Interlocked.Decrement(ref writing);
        });
        var queue = NewQueue(journal, ui, new RecordingNotices());

        await Task.WhenAll(Enumerable.Range(0, 8).Select(thread => Task.Run(
            () =>
            {
                for (var i = 0; i < 50; i++)
                {
                    queue.Record(JournalAction.Search, Body(Name((thread * 50) + i)));
                }
            },
            Token))).WaitAsync(_timeout, Token);
        await queue.FlushAsync().WaitAsync(_timeout, Token);

        Assert.False(overlapped);
        Assert.Equal(Enumerable.Range(0, 400).Select(Name).Order(), journal.Written.Select(w => w.Target).Order());
    }

    [Fact]
    public async Task Record_NavigationFails_ShowsOneNotice_AndTheNextIsStillWritten()
    {
        using var ui = new TestDispatcher();
        var notices = new RecordingNotices();
        var journal = new FakeAuditSink(FailWhenBad(() => new IOException("The disk is full.")));
        var queue = NewQueue(journal, ui, notices);

        queue.Record(JournalAction.Navigation, Body("bad 1"));
        queue.Record(JournalAction.Search, Body("bad 2"));
        queue.Record(JournalAction.Navigation, Body("bad 3"));
        queue.Record(JournalAction.Navigation, Body("good"));
        await queue.FlushAsync().WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        Assert.Equal([(JournalAction.Navigation, "good")], journal.Written);
        var notice = Assert.Single(notices.Shown);
        Assert.Equal(NoticeSeverity.Warning, notice.Severity);
        Assert.Equal(EnUs.Get("Audit_ReadFailed_Title"), notice.Title);
        Assert.Equal(EnUs.Get("Audit_ReadFailed_Message"), notice.Message);
    }

    [Fact]
    public async Task Record_NavigationAfterTheJournalClosed_SaysNothing()
    {
        using var ui = new TestDispatcher();
        var notices = new RecordingNotices();
        var journal = new FakeAuditSink(_ => throw new ObjectDisposedException(nameof(UserJournal)));
        var queue = NewQueue(journal, ui, notices);

        queue.Record(JournalAction.Navigation, Body("a"));
        await queue.FlushAsync().WaitAsync(_timeout, Token);
        await ui.DrainAsync();

        Assert.Empty(notices.Shown);
        Assert.Empty(notices.Toasts);
    }

    [Fact]
    public async Task Record_NavigationFailsUnexpectedly_ThrowsOnTheUiThread_AndTheNextIsStillWritten()
    {
        var ui = new CapturingDispatcher();
        var notices = new RecordingNotices();
        var journal = new FakeAuditSink(FailWhenBad(() => new InvalidOperationException("A bug.")));
        var queue = NewQueue(journal, ui, notices);

        queue.Record(JournalAction.Navigation, Body("bad"));
        queue.Record(JournalAction.Navigation, Body("good"));
        await queue.FlushAsync().WaitAsync(_timeout, Token);

        var posted = await ui.FirstPosted.WaitAsync(_timeout, Token);
        Assert.Equal("A bug.", Assert.Throws<InvalidOperationException>(posted).Message);
        Assert.Equal([(JournalAction.Navigation, "good")], journal.Written);
        Assert.Empty(notices.Shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Record_Configuration_WritesAtOnce_AndThrowsWhatTheJournalThrows(bool verbose)
    {
        using var ui = new TestDispatcher();
        var notices = new RecordingNotices();
        var threads = new ConcurrentQueue<int>();
        var fail = FailWhenBad(() => new IOException("The disk is full."));
        var journal = new FakeAuditSink(body =>
        {
            threads.Enqueue(Environment.CurrentManagedThreadId);
            fail(body);
        })
        {
            VerboseAudit = verbose,
        };
        var queue = NewQueue(journal, ui, notices);

        queue.Record(JournalAction.Configuration, Body("good"));
        Assert.Equal([(JournalAction.Configuration, "good")], journal.Written);
        Assert.Equal(Environment.CurrentManagedThreadId, Assert.Single(threads));

        Assert.Throws<IOException>(() => queue.Record(JournalAction.Configuration, Body("bad")));
        await queue.FlushAsync().WaitAsync(_timeout, Token);
        await ui.DrainAsync();
        Assert.Empty(notices.Shown);
    }

    [Fact]
    public async Task Record_Navigation_VerboseOff_QueuesNothing()
    {
        using var ui = new TestDispatcher();
        var calls = 0;
        var journal = new FakeAuditSink(_ => Interlocked.Increment(ref calls)) { VerboseAudit = false };
        var queue = NewQueue(journal, ui, new RecordingNotices());
        Assert.False(queue.VerboseAudit);

        queue.Record(JournalAction.Navigation, Body("a"));
        queue.Record(JournalAction.Search, Body("b"));
        await queue.FlushAsync().WaitAsync(_timeout, Token);
        Assert.Equal(0, calls);

        // The setting is the journal's own.
        queue.VerboseAudit = true;
        Assert.True(journal.VerboseAudit);
        queue.Record(JournalAction.Navigation, Body("c"));
        await queue.FlushAsync().WaitAsync(_timeout, Token);
        Assert.Equal([(JournalAction.Navigation, "c")], journal.Written);
    }

    [Fact]
    public async Task FlushAsync_WaitsForWhatWasQueued_EvenWhenARecordFails()
    {
        using var gate = new ManualResetEventSlim();
        var ui = new CapturingDispatcher();
        var journal = new FakeAuditSink(body =>
        {
            gate.Wait(_timeout, CancellationToken.None);
            FailWhenBad(() => new InvalidOperationException("A bug."))(body);
        });
        var queue = NewQueue(journal, ui, new RecordingNotices());
        await queue.FlushAsync().WaitAsync(_timeout, Token);

        Task flush;
        try
        {
            queue.Record(JournalAction.Navigation, Body("good"));
            queue.Record(JournalAction.Navigation, Body("bad"));
            flush = queue.FlushAsync();
            Assert.False(flush.IsCompleted);
        }
        finally
        {
            gate.Set();
        }

        // The last record queued is the one that fails, and the flush still doesn't fault.
        await flush.WaitAsync(_timeout, Token);
        Assert.Equal([(JournalAction.Navigation, "good")], journal.Written);
    }

    private static QueuedReadAudit NewQueue(IAuditSink journal, IUiDispatcher ui, INotificationService notices) =>
        new(journal, ui, notices, EnUs.Get);

    private static JournalBody Body(string target) => new(AuditKinds.Navigate, Target: target);

    private static string Name(int index) => index.ToString("D3", CultureInfo.InvariantCulture);

    private static Action<JournalBody> FailWhenBad(Func<Exception> failure) => body =>
    {
        if (body.Target!.StartsWith("bad", StringComparison.Ordinal))
        {
            throw failure();
        }
    };

    // A UI thread that runs nothing: it hands the first action posted to it to the test.
    private sealed class CapturingDispatcher : IUiDispatcher
    {
        private readonly TaskCompletionSource<Action> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<Action> FirstPosted => _first.Task;

        public bool HasThreadAccess => false;

        public void Post(Action action) => _first.TrySetResult(action);
    }
}
