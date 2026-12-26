using System.Collections.Specialized;
using HiveMind.ViewModels.Services;
using Microsoft.Extensions.Time.Testing;

namespace HiveMind.ViewModels.Tests;

// The tests call the notices on the UI thread, as the ViewModels and the view do.
public sealed class InAppNotificationsTests : IDisposable
{
    private static readonly TimeSpan _oneMoment = TimeSpan.FromMilliseconds(1);

    private readonly TestDispatcher _ui = new();
    private readonly FakeTimeProvider _time = new();
    private readonly InAppNotifications _notices;

    public InAppNotificationsTests() => _notices = new InAppNotifications(_time, _ui);

    public void Dispose()
    {
        _notices.Dispose();
        _ui.Dispose();
    }

    [Fact]
    public async Task Show_KeepsNoticesOldestFirst_UntilDismissed()
    {
        var (first, second) = (Info("first"), Info("second"));
        await OnUiAsync(() =>
        {
            _notices.Show(first);
            _notices.Show(second);
        });
        await AdvanceAsync(TimeSpan.FromHours(1));
        Assert.Equal([first, second], _notices.Active);
        Assert.Same(_notices.Active, ((INotificationService)_notices).Active);

        await OnUiAsync(() => _notices.Dismiss(first));
        Assert.Equal([second], _notices.Active);
        Assert.Empty(_notices.Toasts);
    }

    [Fact]
    public async Task Show_SameTextAsOneShowing_IsSkipped()
    {
        var shown = new Notice(NoticeSeverity.Error, "title", "message", "details", "Retry", () => { });
        await OnUiAsync(() =>
        {
            _notices.Show(shown);
            _notices.Show(shown with { Action = () => { }, ActionLabel = null });
        });
        Assert.Same(shown, Assert.Single(_notices.Active));

        await OnUiAsync(() =>
        {
            _notices.Show(shown with { Details = "other" });
            _notices.Show(shown with { Message = "other" });
            _notices.Show(shown with { Title = "other" });
            _notices.Show(shown with { Severity = NoticeSeverity.Warning });
        });
        Assert.Equal(5, _notices.Active.Count);
    }

    [Fact]
    public async Task Show_SameTextAfterDismiss_ShowsAgain()
    {
        await OnUiAsync(() =>
        {
            _notices.Show(Info("again"));
            _notices.Dismiss(_notices.Active[0]);
            _notices.Show(Info("again"));
        });
        Assert.Single(_notices.Active);
    }

    [Fact]
    public async Task Toast_GoesAfterToastTime_OnTheUiThread()
    {
        var threads = new List<int>();
        ((INotifyCollectionChanged)_notices.Toasts).CollectionChanged +=
            (_, _) => threads.Add(Environment.CurrentManagedThreadId);
        Assert.Equal(TimeSpan.FromSeconds(8), InAppNotifications.ToastTime);

        await OnUiAsync(() => _notices.Toast(Info("toast")));
        await AdvanceAsync(InAppNotifications.ToastTime - _oneMoment);
        Assert.Single(_notices.Toasts);
        Assert.Empty(_notices.Active);

        await AdvanceAsync(_oneMoment);
        Assert.Empty(_notices.Toasts);
        Assert.Equal([_ui.UiThreadId, _ui.UiThreadId], threads);
    }

    [Fact]
    public async Task Toast_Fourth_RemovesTheOldest()
    {
        await OnUiAsync(() =>
        {
            _notices.Toast(Info("one"));
            _notices.Toast(Info("two"));
            _notices.Toast(Info("three"));
            _notices.Toast(Info("four"));
        });
        Assert.Equal(["two", "three", "four"], _notices.Toasts.Select(toast => toast.Title));
    }

    [Fact]
    public async Task Toast_SameTextTwice_EachHasItsOwnTime()
    {
        await OnUiAsync(() => _notices.Toast(Info("same")));
        await AdvanceAsync(TimeSpan.FromSeconds(5));
        await OnUiAsync(() => _notices.Toast(Info("same")));
        await AdvanceAsync(TimeSpan.FromSeconds(3));
        Assert.Single(_notices.Toasts);

        await AdvanceAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(_notices.Toasts);
    }

    [Fact]
    public async Task Dismiss_RemovesAToast_AndIgnoresANoticeNotShowing()
    {
        await OnUiAsync(() =>
        {
            _notices.Toast(Info("toast"));
            _notices.Dismiss(Info("not showing"));
        });
        Assert.Single(_notices.Toasts);

        await OnUiAsync(() => _notices.Dismiss(_notices.Toasts[0]));
        Assert.Empty(_notices.Toasts);
        await AdvanceAsync(InAppNotifications.ToastTime);
    }

    [Fact]
    public async Task HoldToasts_StopsTheClocks_ReleaseGivesFullTimeAgain()
    {
        await OnUiAsync(() => _notices.Toast(Info("before")));
        await AdvanceAsync(TimeSpan.FromSeconds(7));
        await OnUiAsync(() =>
        {
            _notices.HoldToasts();
            _notices.Toast(Info("while held"));
        });
        await AdvanceAsync(TimeSpan.FromMinutes(10));
        Assert.Equal(2, _notices.Toasts.Count);

        await OnUiAsync(_notices.ReleaseToasts);
        await AdvanceAsync(InAppNotifications.ToastTime - _oneMoment);
        Assert.Equal(2, _notices.Toasts.Count);
        await AdvanceAsync(_oneMoment);
        Assert.Empty(_notices.Toasts);
    }

    // The clock ran out, but the pointer came first in the UI thread's queue.
    [Fact]
    public async Task HoldToasts_JustAfterTheTimeRanOut_KeepsTheToast()
    {
        await OnUiAsync(() => _notices.Toast(Info("toast")));
        await OnUiAsync(() =>
        {
            _time.Advance(InAppNotifications.ToastTime);
            _notices.HoldToasts();
        });
        Assert.Single(_notices.Toasts);

        await OnUiAsync(_notices.ReleaseToasts);
        await AdvanceAsync(InAppNotifications.ToastTime);
        Assert.Empty(_notices.Toasts);
    }

    // The pointer never leaves a toast that was closed under it, so nothing calls ReleaseToasts.
    [Fact]
    public async Task HoldToasts_LastToastDismissed_TheNextOneHasItsTime()
    {
        await OnUiAsync(() =>
        {
            _notices.Toast(Info("closed"));
            _notices.HoldToasts();
            _notices.Dismiss(_notices.Toasts[0]);
            _notices.Toast(Info("next"));
        });
        await AdvanceAsync(InAppNotifications.ToastTime);
        Assert.Empty(_notices.Toasts);
    }

    [Fact]
    public async Task Dispose_StopsTheTimers()
    {
        await OnUiAsync(() =>
        {
            _notices.Toast(Info("toast"));
            _notices.Dispose();
            _notices.Toast(Info("late"));
        });
        await AdvanceAsync(InAppNotifications.ToastTime);
        Assert.Equal(2, _notices.Toasts.Count);
    }

    private static Notice Info(string title) => new(NoticeSeverity.Info, title, "message");

    private async Task OnUiAsync(Action action)
    {
        _ui.Post(action);
        await _ui.DrainAsync();
    }

    private async Task AdvanceAsync(TimeSpan time)
    {
        _time.Advance(time);
        await _ui.DrainAsync();
    }
}
