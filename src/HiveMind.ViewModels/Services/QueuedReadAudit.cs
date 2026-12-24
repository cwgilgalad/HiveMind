using HiveMind.Core.Audit;
using HiveMind.Core.Journal;

namespace HiveMind.ViewModels.Services;

/// <summary>
/// The journal as the app uses it: a wrapper, made once per process, that never lets the audit of a
/// read hold the read up or fail it (R154). Navigation and Search are queued and written one at a time
/// on the thread pool, in the order asked. Every other action goes straight to the journal on the
/// caller's thread and throws what the journal throws, since a write needs its record. Safe to call
/// from any thread.
/// </summary>
public sealed class QueuedReadAudit : IAuditSink
{
    private readonly IAuditSink _inner;
    private readonly IUiDispatcher _dispatcher;
    private readonly INotificationService _notices;
    private readonly Notice _failed;
    private readonly Lock _gate = new();

    // The newest record's write. Each write is chained to the one before it, which orders them and
    // keeps two from running at once. Guarded by _gate.
    private Task _last = Task.CompletedTask;

    // Only the queued writes touch it, and only one runs at a time.
    private bool _failureShown;

    /// <summary>Wraps the journal. Call it on the UI thread, where the strings are looked up.</summary>
    /// <param name="inner">The journal.</param>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="notices">Where the one notice about a record that couldn't be written goes.</param>
    /// <param name="localize">Maps a <c>.resw</c> key to its text.</param>
    public QueuedReadAudit(IAuditSink inner, IUiDispatcher dispatcher, INotificationService notices, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(localize);
        _inner = inner;
        _dispatcher = dispatcher;
        _notices = notices;
        _failed = new Notice(NoticeSeverity.Warning, localize("Audit_ReadFailed_Title"), localize("Audit_ReadFailed_Message"));
    }

    /// <summary>The journal's own setting.</summary>
    public bool VerboseAudit
    {
        get => _inner.VerboseAudit;
        set => _inner.VerboseAudit = value;
    }

    /// <summary>
    /// Records an action. For <see cref="JournalAction.Navigation"/> and <see cref="JournalAction.Search"/>
    /// it returns at once: with Verbose audit off it does nothing, and with it on it queues the record.
    /// A queued record the journal can't write is dropped, and the first one shows a Warning notice.
    /// Every other action is recorded before this returns.
    /// </summary>
    /// <param name="action">The kind of action.</param>
    /// <param name="body">What happened and to what.</param>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <exception cref="IOException">
    /// The journal couldn't record an action other than Navigation and Search.
    /// </exception>
    /// <exception cref="ObjectDisposedException">
    /// The journal is closed, and the action is neither Navigation nor Search.
    /// </exception>
    public void Record(JournalAction action, JournalBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (action is not (JournalAction.Navigation or JournalAction.Search))
        {
            _inner.Record(action, body);
            return;
        }

        if (!_inner.VerboseAudit)
        {
            return;
        }

        Task write;
        lock (_gate)
        {
            // Runs whether or not the write before it failed, and never inline on the caller's thread.
            write = _last.ContinueWith(
                _ => Write(action, body), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            _last = write;
        }

        // Write lets through only what is a bug; the app's unhandled-exception handler sees it.
        _dispatcher.Observe(write);
    }

    /// <summary>
    /// Waits for the queue. The window awaits it before it closes the journal, so that what the user
    /// just opened isn't lost.
    /// </summary>
    /// <returns>A task that ends when every record queued so far was tried. It never faults.</returns>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            return _last.ContinueWith(
                static _ => { }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    // A pool thread; one call at a time.
    private void Write(JournalAction action, JournalBody body)
    {
        try
        {
            _inner.Record(action, body);
        }
        catch (ObjectDisposedException)
        {
            // The app is closing, and nobody is left to tell.
        }
        catch (IOException)
        {
            if (!_failureShown)
            {
                _failureShown = true;
                _dispatcher.Post(() => _notices.Show(_failed));
            }
        }
    }
}
