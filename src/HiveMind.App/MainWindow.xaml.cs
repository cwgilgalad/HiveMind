using System.ComponentModel;
using HiveMind.App.Composition;
using HiveMind.App.Views;
using HiveMind.Core;
using HiveMind.Core.Storage;
using HiveMind.Interop.Platform;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinRT.Interop;

namespace HiveMind.App;

/// <summary>One window: the tabs in the title bar, the menus, the notices, the active tab and the status bar.</summary>
public sealed partial class MainWindow : Window
{
    // In device-independent pixels, as the layout's sizes are.
    private const double SmallestWidth = 640;
    private const double SmallestHeight = 400;

    // What is left to drag the window by, beside the caption buttons, when tabs fill the strip.
    private const double SmallestDragWidth = 48;

    private readonly App _app;
    private readonly IUiDispatcher _dispatcher;
    private readonly nint _handle;
    private AppServices? _services;
    private ShellViewModel? _shell;

    // The size and state that the window and the layout last agreed on, and the size in pixels.
    private (double Width, double Height, bool Maximized) _frame;
    private SizeInt32 _size;
    private bool _resizing;
    private bool _closed;

    /// <summary>Makes a window that waits for its services.</summary>
    /// <param name="app">The application.</param>
    /// <param name="dispatcher">The UI thread.</param>
    internal MainWindow(App app, IUiDispatcher dispatcher)
    {
        _app = app;
        _dispatcher = dispatcher;
        Notices = new InAppNotifications(TimeProvider.System, dispatcher);
        InitializeComponent();
        _handle = WindowNative.GetWindowHandle(this);

        Title = BuildInfo.ProductName;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Tabs.DragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AutomationProperties.SetName(Progress, Localized.Get("Start_Progress"));

        AppWindow.Changed += OnFrameChanged;
        Activated += OnActivated;
        Closed += OnClosed;
    }

    /// <summary>The window's notices. They work before the window has its services.</summary>
    internal InAppNotifications Notices { get; }

    /// <summary>Whether the window is the one the user works in.</summary>
    internal bool IsActive { get; private set; }

    /// <summary>Whether the window is on its way out, and takes nothing more.</summary>
    internal bool IsClosing { get; private set; }

    /// <summary>Gives the window its shell, and shows it. The caller initializes the shell.</summary>
    /// <param name="services">The open services.</param>
    /// <returns>The window's shell.</returns>
    internal ShellViewModel Attach(AppServices services)
    {
        var shell = new ShellViewModel(services.ForWindow(this, Notices));
        _services = services;
        _shell = shell;
        shell.TearOutRequested += OnTearOutRequested;
        shell.ViewRequested += OnViewRequested;
        shell.PropertyChanged += OnShellChanged;

        ApplyTheme(shell.Settings.Theme);
        ApplyLayout(shell.Layout);
        Tabs.Attach(shell, canDrag: !services.IsElevated);
        MenuBarHost.Attach(Menus, Root, shell, _dispatcher);
        ActiveNotices.ShowActive(Notices);
        Toasts.ShowToasts(Notices);
        KeyView.Attach(shell, _dispatcher);
        Status.Attach(shell);
        Progress.IsActive = false;
        Body.Visibility = Visibility.Visible;

        return shell;
    }

    /// <summary>Says why HiveMind can't start, in place of everything below the title bar.</summary>
    /// <param name="title">What is wrong, ready to display.</param>
    /// <param name="message">What the user can do, ready to display.</param>
    /// <param name="details">What Windows or HiveMind reported; null for nothing.</param>
    internal void ShowStartProblem(string title, string message, string? details)
    {
        if (IsClosing)
        {
            return;
        }

        Progress.IsActive = false;
        var problem = new StartProblemView(title, message, details, () => App.Run(CloseAsync()));
        Grid.SetRow(problem, 1);
        Root.Children.Add(problem);
    }

    private static int Pixels(double size, double smallest, double scale, int largest) =>
        (int)Math.Min(Math.Max(double.IsFinite(size) ? size : smallest, smallest) * scale, largest);

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        IsActive = args.WindowActivationState != WindowActivationState.Deactivated;
        if (IsActive && !IsClosing && _shell is { } shell)
        {
            App.Run(shell.ActivatedAsync());
        }
    }

    // The first close is put off: the session, the audit queue and the journal are written first (R72).
    private void OnClosed(object sender, WindowEventArgs args)
    {
        if (!_closed)
        {
            args.Handled = true;

            // Later, not from here: with nothing to wait for, CloseAsync would call Close inside this
            // event, which Handled then cancels, and the hidden window would keep the process alive.
            _dispatcher.Post(() => App.Run(CloseAsync()));
        }
    }

    private async Task CloseAsync()
    {
        if (IsClosing)
        {
            return;
        }

        IsClosing = true;
        AppWindow.Hide();
        if (_shell is { } shell)
        {
            KeyView.Close();
            await shell.FlushSessionAsync().ConfigureAwait(true);
            shell.Dispose();
        }

        Notices.Dispose();
        await _app.ReleaseAsync(this).ConfigureAwait(true);
        _closed = true;
        Close();
    }

    private void OnTearOutRequested(object? sender, KeyTabViewModel tab) => _app.TearOut(_services!, tab.ToTabState());

    // What only the window can do.
    private void OnViewRequested(object? sender, CommandId command)
    {
        switch (command)
        {
            // Both once the menu that asked for them has closed.
            case CommandId.AddressBar:
                _dispatcher.Post(KeyView.FocusAddress);
                break;
            case CommandId.Columns:
                _dispatcher.Post(KeyView.ShowColumns);
                break;
            case CommandId.Exit:
                App.Run(CloseAsync());
                break;
        }
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not ShellViewModel shell)
        {
            return;
        }

        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.Settings):
                ApplyTheme(shell.Settings.Theme);
                break;
            case nameof(ShellViewModel.Layout):
                ApplyLayout(shell.Layout);
                break;
        }
    }

    private void ApplyTheme(ThemeSetting theme)
    {
        (Root.RequestedTheme, AppWindow.TitleBar.PreferredTheme) = theme switch
        {
            ThemeSetting.Light => (ElementTheme.Light, TitleBarTheme.Light),
            ThemeSetting.Dark => (ElementTheme.Dark, TitleBarTheme.Dark),
            _ => (ElementTheme.Default, TitleBarTheme.UseDefaultAppMode),
        };
    }

    private void ApplyLayout(WindowLayout layout)
    {
        var frame = (layout.Width, layout.Height, layout.Maximized);
        if (IsClosing || frame.Equals(_frame))
        {
            return;
        }

        _frame = frame;
        _resizing = true;
        var scale = WindowDpi.ScaleOf(_handle);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Pixels(layout.Width, SmallestWidth, scale, area.Width);
        var height = Pixels(layout.Height, SmallestHeight, scale, area.Height);

        // Windows chose the position for another size, so a part could be off the screen.
        var x = Math.Clamp(AppWindow.Position.X, area.X, area.X + area.Width - width);
        var y = Math.Clamp(AppWindow.Position.Y, area.Y, area.Y + area.Height - height);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        _size = AppWindow.Size;
        if (layout.Maximized && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

        _resizing = false;
    }

    private void OnFrameChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (IsClosing || !(args.DidSizeChange || args.DidPresenterChange))
        {
            return;
        }

        var scale = WindowDpi.ScaleOf(_handle);
        var captionButtons = Math.Max(sender.TitleBar.LeftInset, sender.TitleBar.RightInset) / scale;
        Tabs.DragRegion.MinWidth = Math.Max(captionButtons, 0) + SmallestDragWidth;

        if (_resizing || _shell is not { } shell || sender.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        // Maximized or minimized, the size isn't the one to come back to.
        var layout = shell.Layout;
        if (presenter.State == OverlappedPresenterState.Maximized)
        {
            layout = layout with { Maximized = true };
        }
        else if (presenter.State == OverlappedPresenterState.Restored)
        {
            layout = layout with { Maximized = false };
            if (!sender.Size.Equals(_size))
            {
                // Only a size that changed is kept: one cut down to a small screen isn't the user's.
                _size = sender.Size;
                layout = layout with { Width = _size.Width / scale, Height = _size.Height / scale };
            }
        }

        _frame = (layout.Width, layout.Height, layout.Maximized);
        shell.Layout = layout;
    }
}
