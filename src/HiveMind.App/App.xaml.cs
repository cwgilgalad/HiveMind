using HiveMind.App.Composition;
using HiveMind.Core.Audit;
using HiveMind.Core.Crypto;
using HiveMind.Core.Storage;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;

namespace HiveMind.App;

/// <summary>The WinUI application: it opens the services, and a window for them.</summary>
public partial class App : Application
{
    // Usually everything is open by then, so the first thing the user sees is a window with content.
    private static readonly TimeSpan _longestWaitForContent = TimeSpan.FromMilliseconds(300);

    // UI thread only. The services close with the last one.
    private readonly List<MainWindow> _windows = [];
    private readonly WinUiDispatcher _dispatcher = new(DispatcherQueue.GetForCurrentThread(), Fail);
    private Task<AppServices>? _opening;

    /// <summary>Loads the application's XAML resources.</summary>
    public App()
    {
        UnhandledException += (_, e) => Fail(e.Exception);
        InitializeComponent();
    }

    /// <summary>Watches a task that nothing awaits, such as one an event handler starts. A fault ends the process.</summary>
    /// <param name="task">The task.</param>
    internal static void Run(Task task) => _ = task.ContinueWith(
        faulted => Fail(faulted.Exception!.GetBaseException()),
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);

    /// <summary>Opens a window for a tab that leaves another one.</summary>
    /// <param name="services">The open services.</param>
    /// <param name="tab">The tab.</param>
    internal void TearOut(AppServices services, TabState tab)
    {
        var window = NewWindow();
        var shell = window.Attach(services);
        window.Activate();
        Run(shell.InitializeTornOffAsync(tab));
    }

    /// <summary>Forgets a window that is closing, and closes the services after the last one.</summary>
    /// <param name="window">The window, which no longer uses the services.</param>
    internal async Task ReleaseAsync(MainWindow window)
    {
        _windows.Remove(window);
        if (_windows.Count > 0 || _opening is not { } opening)
        {
            return;
        }

        // The window can close before the services are open. StartAsync sees why they didn't open.
        await ((Task)opening).ConfigureAwait(
            ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        if (opening.IsCompletedSuccessfully)
        {
            var services = await opening.ConfigureAwait(true);
            await services.DisposeAsync().ConfigureAwait(true);
        }
    }

    /// <inheritdoc/>
    protected override void OnLaunched(LaunchActivatedEventArgs args) =>
        Run(StartAsync([.. Environment.GetCommandLineArgs().Skip(1)]));

    // Every exception nobody caught ends here. It names the type and the methods, but not the message, which
    // can hold registry data. A XAML parser's message is about HiveMind's own files, and useless without.
    private static void Fail(Exception exception) => Environment.FailFast(string.Join(
        Environment.NewLine,
        exception.GetType().FullName,
        exception is XamlParseException ? exception.Message : null,
        exception.StackTrace));

    private async Task StartAsync(string[] arguments)
    {
        var window = NewWindow();
        _opening = AppServices.OpenAsync(AppContext.BaseDirectory, _dispatcher, window.Notices, Localized.Get);
        await Task.WhenAny(_opening, Task.Delay(_longestWaitForContent)).ConfigureAwait(true);
        window.Activate();

        AppServices services;
        try
        {
            services = await _opening.ConfigureAwait(true);
        }
        catch (JournalInUseException)
        {
            window.ShowStartProblem(
                Localized.Get("Start_AlreadyOpen_Title"), Localized.Get("Start_AlreadyOpen_Message"), details: null);
            return;
        }
        catch (MasterKeyUnavailableException ex)
        {
            window.ShowStartProblem(
                Localized.Get("Start_KeyUnavailable_Title"), Localized.Get("Start_KeyUnavailable_Message"), ex.Message);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            window.ShowStartProblem(
                Localized.Get("Start_DataFolder_Title"), Localized.Get("Start_DataFolder_Message"), ex.Message);
            return;
        }

        if (window.IsClosing)
        {
            return;
        }

        var shell = window.Attach(services);
        await shell.InitializeAsync(arguments).ConfigureAwait(true);
        if (window.IsActive && !window.IsClosing)
        {
            // The window was activated before it had a shell to tell.
            await shell.ActivatedAsync().ConfigureAwait(true);
        }
    }

    private MainWindow NewWindow()
    {
        var window = new MainWindow(this, _dispatcher);
        _windows.Add(window);
        return window;
    }
}
