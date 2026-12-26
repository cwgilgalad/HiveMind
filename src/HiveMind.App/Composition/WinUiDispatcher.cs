using HiveMind.ViewModels.Services;
using Microsoft.UI.Dispatching;

namespace HiveMind.App.Composition;

/// <summary>The UI thread, as the view models see it.</summary>
/// <param name="queue">The UI thread's queue.</param>
/// <param name="fail">Gets the exception when something posted throws. It ends the process.</param>
internal sealed class WinUiDispatcher(DispatcherQueue queue, Action<Exception> fail) : IUiDispatcher
{
    /// <inheritdoc/>
    public bool HasThreadAccess => queue.HasThreadAccess;

    /// <inheritdoc/>
    public void Post(Action action)
    {
        // False means that the queue is shutting down, and nobody is left to see what the action does.
        _ = queue.TryEnqueue(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // The app's one catch-all. An exception that leaves a dispatcher callback isn't sure to
                // reach Application.UnhandledException, and the view models post their faults here on
                // purpose.
                fail(ex);
            }
        });
    }
}
