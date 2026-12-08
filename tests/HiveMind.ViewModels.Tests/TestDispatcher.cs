using System.Collections.Concurrent;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// A UI thread for tests: one dedicated thread that runs posted actions in order, with a
/// synchronization context, so an <c>await</c> on it comes back to it as it does on WinUI's.
/// </summary>
internal sealed class TestDispatcher : IUiDispatcher, IDisposable
{
    // A bound on DrainAsync, so a wedged UI thread fails the test instead of hanging the run.
    private static readonly TimeSpan _drainTimeout = TimeSpan.FromSeconds(30);

    private readonly BlockingCollection<Action> _queue = [];
    private readonly ConcurrentQueue<Exception> _faults = new();
    private readonly Thread _thread;
    private long _posted;

    public TestDispatcher()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Test UI thread" };
        _thread.Start();
        UiThreadId = _thread.ManagedThreadId;
    }

    /// <summary>The managed thread id of the UI thread.</summary>
    public int UiThreadId { get; }

    /// <inheritdoc/>
    public bool HasThreadAccess => Environment.CurrentManagedThreadId == UiThreadId;

    /// <inheritdoc/>
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Interlocked.Increment(ref _posted);
        _queue.Add(action);
    }

    /// <summary>
    /// Completes once the UI thread has run everything posted so far, and everything those actions
    /// posted in turn. Throws what a posted action threw.
    /// </summary>
    public async Task DrainAsync()
    {
        while (true)
        {
            var before = Interlocked.Read(ref _posted);
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Post(reached.SetResult);
            await reached.Task.WaitAsync(_drainTimeout);

            // The queue runs in order, so the marker ran after everything posted before it. If
            // nothing but the marker arrived meanwhile, the queue is empty.
            if (Interlocked.Read(ref _posted) == before + 1)
            {
                break;
            }
        }

        if (!_faults.IsEmpty)
        {
            throw new AggregateException("A posted action threw.", _faults);
        }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        _thread.Join();
        _queue.Dispose();
    }

    private void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new UiContext(this));
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _faults.Enqueue(ex);
            }
        }
    }

    private sealed class UiContext(TestDispatcher dispatcher) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => dispatcher.Post(() => d(state));

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new NotSupportedException("The test UI thread only takes posted work.");

        public override SynchronizationContext CreateCopy() => this;
    }
}
