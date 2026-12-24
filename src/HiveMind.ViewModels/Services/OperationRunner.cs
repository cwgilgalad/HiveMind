using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace HiveMind.ViewModels.Services;

/// <summary>
/// Runs long operations off the UI thread (UX-06). An operation shows in <see cref="Running"/> only
/// once it has run for 500 ms, so a quick one doesn't flash. One the user sends to the background
/// ends with a success toast, unless the caller shows its own result. Failures go back to the
/// caller, which shows the error with its details.
/// </summary>
public sealed class OperationRunner : IOperationRunner
{
    /// <summary>How long an operation runs before it shows.</summary>
    public static readonly TimeSpan ShowAfter = TimeSpan.FromMilliseconds(500);

    private readonly IUiDispatcher _dispatcher;
    private readonly INotificationService _notices;
    private readonly TimeProvider _time;
    private readonly Func<string, string> _localize;
    private readonly ObservableCollection<RunningOperation> _running = [];

    /// <summary>Creates the runner.</summary>
    /// <param name="dispatcher">The UI thread, the only thread that touches <see cref="Running"/> and notices.</param>
    /// <param name="notices">Where the background-finished toast goes.</param>
    /// <param name="time">The clock for the 500 ms delay.</param>
    /// <param name="localize">
    /// Looks a <c>.resw</c> key up; the toast text comes through it (R122). Task 12's
    /// <c>ShellServices.Localize</c> is the function the App passes.
    /// </param>
    public OperationRunner(IUiDispatcher dispatcher, INotificationService notices, TimeProvider time, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(notices);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(localize);
        _dispatcher = dispatcher;
        _notices = notices;
        _time = time;
        _localize = localize;
        Running = new ReadOnlyObservableCollection<RunningOperation>(_running);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RunningOperation> Running { get; }

    /// <inheritdoc/>
    public async Task<T> RunAsync<T>(string title, Func<IProgress<OperationProgress>, CancellationToken, T> work, bool toastWhenDone = true)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(work);

        using var cancellation = new CancellationTokenSource();
        var operation = new RunningOperation(title, cancellation);
        var progress = new DispatcherProgress(_dispatcher, operation);
        var token = cancellation.Token;
        var succeeded = false;
        using var timer = _time.CreateTimer(_ => _dispatcher.Post(() => Show(operation)), null, ShowAfter, Timeout.InfiniteTimeSpan);
        try
        {
            var result = await Task.Run(() => work(progress, token), token).ConfigureAwait(false);
            succeeded = true;
            return result;
        }
        finally
        {
            var toast = succeeded && toastWhenDone;
            _dispatcher.Post(() => Finish(operation, toast));
        }
    }

    // Show and Finish run on the UI thread in the order they were posted. A Show the timer posts
    // after Finish finds the operation finished and does nothing, so nothing is left in Running.
    private void Show(RunningOperation operation)
    {
        if (!operation.IsFinished)
        {
            operation.IsShown = true;
            _running.Add(operation);
        }
    }

    private void Finish(RunningOperation operation, bool toastIfBackground)
    {
        operation.IsFinished = true;
        if (operation.IsShown)
        {
            _running.Remove(operation);
        }

        if (toastIfBackground && operation.IsBackground)
        {
            _notices.Toast(new Notice(NoticeSeverity.Success, operation.Title, _localize("Operation_Completed_Message")));
        }
    }

    /// <summary>
    /// Hands progress to the UI thread. Reports that arrive faster than the UI thread takes them
    /// collapse into the latest, so a busy operation can't flood the dispatcher.
    /// </summary>
    private sealed class DispatcherProgress(IUiDispatcher dispatcher, RunningOperation operation) : IProgress<OperationProgress>
    {
        private OperationProgress? _latest;
        private int _posted;

        public void Report(OperationProgress value)
        {
            Volatile.Write(ref _latest, value);
            if (Interlocked.Exchange(ref _posted, 1) == 0)
            {
                dispatcher.Post(() =>
                {
                    // A full fence: a plain release store could let the read below move ahead of
                    // it, so a report landing in between would be neither read nor posted.
                    Interlocked.Exchange(ref _posted, 0);
                    operation.Progress = Volatile.Read(ref _latest);
                });
            }
        }
    }
}

/// <summary>
/// An operation the runner is running, for the progress UI to bind to. Its properties change only
/// on the UI thread.
/// </summary>
public sealed class RunningOperation : ObservableObject
{
    private readonly CancellationTokenSource _cancellation;
    private OperationProgress? _progress;
    private bool _isBackground;

    internal RunningOperation(string title, CancellationTokenSource cancellation)
    {
        Title = title;
        _cancellation = cancellation;
    }

    /// <summary>The operation's name, already localized.</summary>
    public string Title { get; }

    /// <summary>The latest progress the work reported, or null before its first report.</summary>
    public OperationProgress? Progress
    {
        get => _progress;
        internal set => SetProperty(ref _progress, value);
    }

    /// <summary>Whether the user sent the operation to the background, so it toasts when it finishes.</summary>
    public bool IsBackground
    {
        get => _isBackground;
        private set => SetProperty(ref _isBackground, value);
    }

    // UI-thread state for the runner: whether the operation was added to Running, and whether it ended.
    internal bool IsShown { get; set; }

    internal bool IsFinished { get; set; }

    /// <summary>Asks the work to stop. The runner's task then throws <see cref="OperationCanceledException"/>.</summary>
    public void Cancel()
    {
        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The operation finished first: there is nothing left to cancel.
        }
    }

    /// <summary>Hides the operation's progress and toasts when it finishes.</summary>
    public void SendToBackground() => IsBackground = true;
}
