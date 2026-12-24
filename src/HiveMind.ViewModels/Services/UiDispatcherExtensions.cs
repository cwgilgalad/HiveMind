namespace HiveMind.ViewModels.Services;

/// <summary>Runs work on the UI thread from any thread, for the ViewModels.</summary>
internal static class UiDispatcherExtensions
{
    /// <summary>Runs an action on the UI thread: at once when called there, else posted.</summary>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="action">The action to run.</param>
    /// <returns>A task that ends when the action has run, with what it threw if it threw.</returns>
    public static Task RunAsync(this IUiDispatcher dispatcher, Action action) =>
        dispatcher.RunAsync(() =>
        {
            action();
            return true;
        });

    /// <summary>Runs a function on the UI thread: at once when called there, else posted.</summary>
    /// <typeparam name="T">What the function returns. A task is handed back as it is, never awaited.</typeparam>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="action">The function to run.</param>
    /// <returns>A task with what the function returned, or with what it threw.</returns>
    public static Task<T> RunAsync<T>(this IUiDispatcher dispatcher, Func<T> action)
    {
        if (dispatcher.HasThreadAccess)
        {
            try
            {
                return Task.FromResult(action());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        // Continuations run asynchronously, so the caller's next step never runs inline on the UI thread.
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        dispatcher.Post(() =>
        {
            try
            {
                result.SetResult(action());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return result.Task;
    }
}
