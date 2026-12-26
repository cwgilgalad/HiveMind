using System.Collections.ObjectModel;

namespace HiveMind.ViewModels.Services;

/// <summary>
/// The notices of one window: InfoBars that stay until dismissed, and toasts that go by themselves.
/// Every member is for the UI thread.
/// </summary>
public sealed class InAppNotifications : INotificationService, IDisposable
{
    private const int MaxToasts = 3;

    private readonly TimeProvider _time;
    private readonly IUiDispatcher _dispatcher;
    private readonly ObservableCollection<Notice> _active = [];
    private readonly ObservableCollection<Notice> _toasts = [];

    // One for each toast, at the same index: two toasts can hold the same text.
    private readonly List<ToastClock> _clocks = [];
    private bool _held;
    private bool _disposed;

    /// <summary>Creates the notices of a window.</summary>
    /// <param name="time">Times the toasts.</param>
    /// <param name="dispatcher">The UI thread.</param>
    public InAppNotifications(TimeProvider time, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _time = time;
        _dispatcher = dispatcher;
        Active = new(_active);
        Toasts = new(_toasts);
    }

    /// <summary>How long a toast shows.</summary>
    public static TimeSpan ToastTime { get; } = TimeSpan.FromSeconds(8);

    /// <summary>The InfoBar notices showing now, oldest first.</summary>
    public ReadOnlyObservableCollection<Notice> Active { get; }

    /// <summary>The toasts showing now, oldest first; at most three.</summary>
    public ReadOnlyObservableCollection<Notice> Toasts { get; }

    /// <inheritdoc/>
    IReadOnlyList<Notice> INotificationService.Active => Active;

    /// <summary>
    /// Shows a notice as an InfoBar, which stays until it is dismissed. One that reads the same as an
    /// InfoBar already showing is skipped.
    /// </summary>
    /// <param name="notice">The notice to show.</param>
    public void Show(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (!_active.Any(shown => ReadsTheSame(shown, notice)))
        {
            _active.Add(notice);
        }
    }

    /// <summary>Shows a notice as a toast for <see cref="ToastTime"/>. A fourth toast removes the oldest.</summary>
    /// <param name="notice">The notice to show.</param>
    public void Toast(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (_toasts.Count == MaxToasts)
        {
            RemoveToastAt(0);
        }

        var clock = new ToastClock();
        _toasts.Add(notice);
        _clocks.Add(clock);
        Start(clock);
    }

    /// <summary>Removes an InfoBar notice or a toast.</summary>
    /// <param name="notice">The notice to remove; one that isn't showing is ignored.</param>
    public void Dismiss(Notice notice)
    {
        ArgumentNullException.ThrowIfNull(notice);
        if (!_active.Remove(notice) && _toasts.IndexOf(notice) is >= 0 and var index)
        {
            RemoveToastAt(index);
        }
    }

    /// <summary>
    /// Keeps every toast on screen until <see cref="ReleaseToasts"/>, or until the last one is
    /// dismissed: the pointer is over a toast, or the focus is in one (WCAG 2.2.1).
    /// </summary>
    public void HoldToasts()
    {
        _held = _toasts.Count > 0;
        _clocks.ForEach(Stop);
    }

    /// <summary>Gives every toast its full time again.</summary>
    public void ReleaseToasts()
    {
        _held = false;
        _clocks.ForEach(Start);
    }

    /// <summary>Stops the clocks. A toast shown later stays.</summary>
    public void Dispose()
    {
        _disposed = true;
        _clocks.ForEach(Stop);
    }

    private static bool ReadsTheSame(Notice shown, Notice notice) =>
        (shown.Severity, shown.Title, shown.Message, shown.Details) == (notice.Severity, notice.Title, notice.Message, notice.Details);

    private static void Stop(ToastClock clock)
    {
        clock.Round++;
        clock.Timer?.Dispose();
        clock.Timer = null;
    }

    private void Start(ToastClock clock)
    {
        Stop(clock);
        if (_held || _disposed)
        {
            return;
        }

        var round = clock.Round;
        clock.Timer = _time.CreateTimer(
            _ => _dispatcher.Post(() => Expire(clock, round)), null, ToastTime, Timeout.InfiniteTimeSpan);
    }

    // The clock may have been stopped, or its toast removed, after the timer fired and before this ran.
    private void Expire(ToastClock clock, int round)
    {
        if (clock.Round == round && _clocks.IndexOf(clock) is >= 0 and var index)
        {
            RemoveToastAt(index);
        }
    }

    private void RemoveToastAt(int index)
    {
        Stop(_clocks[index]);
        _clocks.RemoveAt(index);
        _toasts.RemoveAt(index);

        // A toast closed under the pointer never tells that the pointer left it.
        _held &= _toasts.Count > 0;
    }

    private sealed class ToastClock
    {
        public ITimer? Timer { get; set; }

        // Goes up at every start and stop, so a late callback knows it is out of date.
        public int Round { get; set; }
    }
}
