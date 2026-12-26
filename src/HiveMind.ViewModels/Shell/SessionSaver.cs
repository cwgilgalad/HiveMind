using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// Saves the session (NAV-13) at most once a second while it changes, and at once when the window
/// closes. The state is built on the UI thread and written on the thread pool, one write at a time.
/// </summary>
/// <remarks>Call every member on the UI thread.</remarks>
internal sealed class SessionSaver : IDisposable
{
    private static readonly TimeSpan _delay = TimeSpan.FromSeconds(1);

    private readonly SessionStore _store;
    private readonly IUiDispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly Func<SessionState> _state;
    private readonly Action<string> _onFirstFailure;

    // Everything below is for the UI thread only.
    private bool _started;
    private bool _unsaved;
    private bool _failureShown;
    private bool _disposed;

    // Runs from the first unsaved change until it is due; the number tells a callback that was already
    // on its way when its timer was stopped.
    private ITimer? _timer;
    private int _timerNumber;

    // The newest write, which waits for the one before it.
    private Task _writing = Task.CompletedTask;

    /// <summary>Creates a saver that ignores changes until <see cref="Start"/>.</summary>
    /// <param name="store">Where the session is saved.</param>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="time">The clock the delay runs on.</param>
    /// <param name="state">Builds the session as it is now, on the UI thread.</param>
    /// <param name="onFirstFailure">Told, on the UI thread, why the first write that failed did.</param>
    public SessionSaver(
        SessionStore store, IUiDispatcher dispatcher, TimeProvider time, Func<SessionState> state, Action<string> onFirstFailure)
    {
        _store = store;
        _dispatcher = dispatcher;
        _time = time;
        _state = state;
        _onFirstFailure = onFirstFailure;
    }

    /// <summary>Lets changes count from now on. A torn-off window never calls it, so it saves nothing.</summary>
    public void Start() => _started = true;

    /// <summary>
    /// Marks the session unsaved. The first change starts the delay and later ones don't restart it,
    /// so a session that keeps changing is still written every second.
    /// </summary>
    public void Changed()
    {
        if (!_started || _disposed)
        {
            return;
        }

        _unsaved = true;
        if (_timer is null)
        {
            var number = ++_timerNumber;
            _timer = _time.CreateTimer(_ => _dispatcher.Post(() => OnDue(number)), null, _delay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// Writes the newest state now if anything is unsaved, after a write that is still running. A
    /// failed write doesn't throw: the session stays unsaved.
    /// </summary>
    /// <returns>A task that completes when nothing is being written any more.</returns>
    public Task FlushAsync()
    {
        StopTimer();
        return WriteNextAsync();
    }

    /// <summary>Stops the delay. It writes nothing; a write that is running ends by itself.</summary>
    public void Dispose()
    {
        _disposed = true;
        StopTimer();
    }

    private void OnDue(int number)
    {
        if (_timer is not null && number == _timerNumber)
        {
            StopTimer();
            _dispatcher.Observe(WriteNextAsync());
        }
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private Task WriteNextAsync() => _writing = WriteAfterAsync(_writing);

    private async Task WriteAfterAsync(Task previous)
    {
        // Whoever started the write before this one sees its fault.
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var state = await _dispatcher.RunAsync(() =>
        {
            if (!_unsaved || _disposed)
            {
                return null;
            }

            _unsaved = false;
            return _state();
        }).ConfigureAwait(false);
        if (state is null)
        {
            return;
        }

        string failure;
        try
        {
            await Task.Run(() => _store.Save(state)).ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failure = ex.Message;
        }

        await _dispatcher.RunAsync(() =>
        {
            _unsaved = true;
            if (!_failureShown && !_disposed)
            {
                _failureShown = true;
                _onFirstFailure(failure);
            }
        }).ConfigureAwait(false);
    }
}
