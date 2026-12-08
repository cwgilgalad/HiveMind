namespace HiveMind.ViewModels.Services;

/// <summary>
/// The UI thread, as a ViewModel sees it. The App wraps WinUI's <c>DispatcherQueue</c>; tests use a
/// thread of their own.
/// </summary>
public interface IUiDispatcher
{
    /// <summary>Whether the calling thread is the UI thread.</summary>
    bool HasThreadAccess { get; }

    /// <summary>Queues an action to run on the UI thread, after everything queued before it.</summary>
    /// <param name="action">The action to run.</param>
    void Post(Action action);
}
