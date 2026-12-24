namespace HiveMind.ViewModels.Services;

/// <summary>
/// Runs long operations off the UI thread, with progress, Cancel and Run in background (UX-06).
/// </summary>
public interface IOperationRunner
{
    /// <summary>The operations running now and shown, oldest first. Changes only on the UI thread.</summary>
    IReadOnlyList<RunningOperation> Running { get; }

    /// <summary>Runs work on the thread pool.</summary>
    /// <typeparam name="T">What the work returns.</typeparam>
    /// <param name="title">The operation's name, already localized, such as <c>Exporting HKLM\SOFTWARE</c>.</param>
    /// <param name="work">The work, which reports progress and stops when the token is cancelled.</param>
    /// <param name="toastWhenDone">
    /// Whether the runner toasts when the work succeeds in the background. Pass
    /// <see langword="false"/> when the caller shows its own result.
    /// </param>
    /// <returns>What the work returned.</returns>
    /// <exception cref="OperationCanceledException">The user cancelled the operation.</exception>
    Task<T> RunAsync<T>(string title, Func<IProgress<OperationProgress>, CancellationToken, T> work, bool toastWhenDone = true);
}
