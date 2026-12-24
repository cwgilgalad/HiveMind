using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// An <see cref="INotificationService"/> that keeps every notice and toast it is given, so a test
/// can check what the user would have been told. Safe to call from several threads at once.
/// </summary>
internal sealed class RecordingNotices : INotificationService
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
