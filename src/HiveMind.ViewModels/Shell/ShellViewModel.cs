using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Address;
using HiveMind.ViewModels.Export;
using HiveMind.ViewModels.Favorites;
using HiveMind.ViewModels.Palette;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Settings;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// One window (NAV-02, NAV-13): its tabs, the settings they follow, the start with the last session or
/// a command line, saving the session, and every command.
/// </summary>
/// <remarks>
/// Call every member on the UI thread; events are raised and properties change there. The registry is
/// read and the session written on the thread pool (R72). Settings and favorites are shared files:
/// a window takes over what another one changed when it is activated.
/// </remarks>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    // Remembered with the tips when the notice was shown, which happens once ever (R155).
    private const string UnprotectedDriveNotice = "notice:portable-unprotected";

    private static readonly WindowLayout _defaultLayout = new(1280, 800, PaneWidths.Default, PaneWidths.Default, false);

    private readonly ShellServices _services;
    private readonly SessionSaver _saver;
    private KeyTabViewModel _activeTab;
    private HiveMindSettings _settings;
    private WindowLayout _layout = _defaultLayout;

    // The paths the user went to in any tab, most recent first (R143).
    private IReadOnlyList<string> _pathHistory = [];
    private bool _disposed;

    /// <summary>Creates a window with one tab at This PC, following the stored settings.</summary>
    /// <param name="services">What the window reaches the registry, files and platform through.</param>
    public ShellViewModel(ShellServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _settings = services.Settings.Current;
        _saver = new SessionSaver(services.Session, services.Dispatcher, services.Time, BuildSession, ShowSaveFailed);
        StatusBar = new StatusBarViewModel(services.Host, services.Localize);
        Favorites = new FavoritesViewModel(
            services.Favorites, services.Audit, services.Notices, services.FileDialogs, services.Dispatcher, services.Localize);
        SettingsPage = new SettingsViewModel(services.Settings, ApplySettings, services.Notices, services.Localize);
        Onboarding = new OnboardingViewModel(services, Favorites, SettingsPage);
        Export = new ExportViewModel(services);
        _activeTab = CreateTab(RegistryBitness.Bits64);
        Tabs = [_activeTab];
        Tabs.CollectionChanged += (_, _) => _saver.Changed();
        ApplySettings(_settings);

        // Last: it asks CanExecute for every command at once.
        Palette = new CommandPaletteViewModel(CanExecute, Favorites, services.Localize);
    }

    /// <summary>
    /// Raised when a tab should move to a window of its own. The handler reads its
    /// <see cref="KeyTabViewModel.ToTabState"/> and makes a window whose shell runs
    /// <see cref="InitializeTornOffAsync"/>; the tab is closed here when the handler returns.
    /// </summary>
    public event EventHandler<KeyTabViewModel>? TearOutRequested;

    /// <summary>The open tabs, in order. There is always at least one.</summary>
    public ObservableCollection<KeyTabViewModel> Tabs { get; }

    /// <summary>The tab the window shows.</summary>
    /// <exception cref="ArgumentException">The tab isn't in <see cref="Tabs"/>.</exception>
    public KeyTabViewModel ActiveTab
    {
        get => _activeTab;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!Tabs.Contains(value))
            {
                throw new ArgumentException("The active tab must be one of the window's tabs.", nameof(value));
            }

            if (ReferenceEquals(value, _activeTab))
            {
                return;
            }

            // One path history per window: the tab gets it while it isn't active yet, so this doesn't
            // count as a change of it.
            value.Address.RestorePathHistory(_pathHistory);
            SetProperty(ref _activeTab, value);
            _saver.Changed();
        }
    }

    /// <summary>The status bar's session chip and the start banners.</summary>
    public StatusBarViewModel StatusBar { get; }

    /// <summary>The favorites.</summary>
    public FavoritesViewModel Favorites { get; }

    /// <summary>
    /// The command palette. The view refreshes it when it opens, and passes a chosen command to
    /// <see cref="ExecuteAsync"/> or a chosen favorite's path to the active tab.
    /// </summary>
    public CommandPaletteViewModel Palette { get; }

    /// <summary>The first-run welcome and the tips.</summary>
    public OnboardingViewModel Onboarding { get; }

    /// <summary>The export flow.</summary>
    public ExportViewModel Export { get; }

    /// <summary>The Settings page. Every change of a setting goes through it.</summary>
    public SettingsViewModel SettingsPage { get; }

    /// <summary>The settings this window follows.</summary>
    public HiveMindSettings Settings
    {
        get => _settings;
        private set => SetProperty(ref _settings, value);
    }

    /// <summary>The window's size and panes. The window sets it as they change; the session keeps it.</summary>
    public WindowLayout Layout
    {
        get => _layout;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _layout, value))
            {
                _saver.Changed();
            }
        }
    }

    /// <summary>
    /// Starts the first window: shows the start notices, brings the last session back, and opens the
    /// key the command line names (NAV-04).
    /// </summary>
    /// <param name="commandLineArgs">The arguments, without the program's name.</param>
    /// <returns>A task that completes when every tab shows its key.</returns>
    public async Task InitializeAsync(IReadOnlyList<string> commandLineArgs)
    {
        ArgumentNullException.ThrowIfNull(commandLineArgs);
        ShowStartNotices();
        var session = await Task.Run(_services.Session.Load).ConfigureAwait(true);
        if (_disposed)
        {
            return;
        }

        ShowFileProblem(_services.Session.LastLoadProblem, "Shell_SessionProblem_Message");
        Layout = session?.Layout ?? _defaultLayout;
        var restored = session is not null && Settings.RestoreSession ? OpenSavedTabs(session) : [];
        _saver.Start();

        var target = ParseCommandLine(commandLineArgs);
        if (target is not null)
        {
            var tab = restored.Count > 0 ? NewTab() : ActiveTab;
            await GuardAsync(() => tab.NavigateAsync(target.Key, target.ValueName)).ConfigureAwait(true);
        }

        // One after another, what the user looks at first. A tab the user has closed or gone elsewhere
        // with meanwhile isn't touched.
        var gone = new List<string>();
        foreach (var (tab, saved) in restored.OrderBy(r => ReferenceEquals(r.Tab, ActiveTab) ? 0 : 1).ToList())
        {
            if (_disposed)
            {
                return;
            }

            if (!Tabs.Contains(tab) || !tab.IsWaitingToRestore)
            {
                continue;
            }

            var found = true;
            await GuardAsync(async () => found = await tab.RestoreAsync(saved).ConfigureAwait(false)).ConfigureAwait(true);
            if (!found)
            {
                gone.Add(RegistryNames.ForDisplay(saved.Path));
            }
        }

        if (gone.Count > 0 && !_disposed)
        {
            ShowNotice(NoticeSeverity.Warning, "Session_KeysGone_Title", "Session_KeysGone_Message", string.Join(Environment.NewLine, gone));
        }
    }

    /// <summary>
    /// Starts a window for a tab torn off another one. It shows no start notices, and it never loads or
    /// saves the session.
    /// </summary>
    /// <param name="tab">The tab, as <see cref="KeyTabViewModel.ToTabState"/> gave it.</param>
    /// <returns>A task that completes when the tab shows its key.</returns>
    public async Task InitializeTornOffAsync(TabState tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var first = ActiveTab;
        var moved = CreateTab(tab.Bitness);
        moved.PrepareRestore(tab);
        Tabs.Add(moved);
        ActiveTab = moved;
        CloseTab(first);
        await GuardAsync(() => moved.RestoreAsync(tab)).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes over the favorites and settings another window changed, and looks for a registry path on
    /// the clipboard. The window calls it each time it is activated.
    /// </summary>
    /// <returns>A task that completes when the clipboard has been read.</returns>
    public async Task ActivatedAsync()
    {
        Favorites.Reload();
        var current = _services.Settings.Current;
        if (!ReferenceEquals(current, Settings))
        {
            // The page too: its next save would write this window's old settings over the new ones.
            SettingsPage.Reload();
            ApplySettings(current);
        }

        if (Settings.ShowClipboardChip)
        {
            await ActiveTab.Address.CheckClipboardAsync(_services.Clipboard).ConfigureAwait(false);
        }
    }

    /// <summary>Opens a tab after the others, in the 64-bit view, and makes it active.</summary>
    /// <param name="path">The key to go to, or <see langword="null"/> for This PC.</param>
    /// <returns>The tab, at once; it may still be on its way to the key.</returns>
    public KeyTabViewModel NewTab(RegistryPath? path = null)
    {
        var tab = CreateTab(RegistryBitness.Bits64);
        Tabs.Add(tab);
        ActiveTab = tab;
        if (path is not null)
        {
            _services.Dispatcher.Observe(GuardAsync(() => tab.NavigateAsync(path)));
        }

        return tab;
    }

    /// <summary>
    /// Closes a tab. Closing the active one activates the tab to its right, or to its left when it was
    /// last; closing the only one opens a fresh one. A tab that isn't in <see cref="Tabs"/> does nothing.
    /// </summary>
    /// <param name="tab">The tab.</param>
    public void CloseTab(KeyTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        var index = Tabs.IndexOf(tab);
        if (index < 0)
        {
            return;
        }

        if (Tabs.Count == 1)
        {
            Tabs.Add(CreateTab(RegistryBitness.Bits64));
        }

        if (ReferenceEquals(tab, ActiveTab))
        {
            ActiveTab = Tabs[index + 1 < Tabs.Count ? index + 1 : index - 1];
        }

        Tabs.Remove(tab);
        Release(tab);
    }

    /// <summary>
    /// Moves a tab to a window of its own: raises <see cref="TearOutRequested"/>, then closes the tab.
    /// The only tab, or one nobody would open a window for, stays.
    /// </summary>
    /// <param name="tab">The tab.</param>
    public void TearOut(KeyTabViewModel tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (TearOutRequested is { } requested && Tabs.Count > 1 && Tabs.Contains(tab))
        {
            requested(this, tab);
            CloseTab(tab);
        }
    }

    /// <summary>
    /// Saves the session now if it has unsaved changes. The window awaits it before
    /// <see cref="Dispose"/>. A save that fails shows a notice, once per window, and doesn't throw.
    /// </summary>
    /// <returns>A task that completes when the session is written.</returns>
    public Task FlushSessionAsync() => _saver.FlushAsync();

    /// <summary>
    /// Runs a user's action, once. When the journal couldn't be written, which is the IOException an
    /// action lets through, it shows an error notice. Every other exception passes through.
    /// </summary>
    /// <param name="action">The action, started on this thread.</param>
    /// <returns>A task that completes when the action has.</returns>
    public async Task GuardAsync(Func<Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            await _services.Dispatcher.RunAsync(
                () => ShowNotice(NoticeSeverity.Error, "Journal_WriteFailed_Title", "Journal_WriteFailed_Message", ex.Message))
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Closes every tab and stops the delayed save. It doesn't save: await
    /// <see cref="FlushSessionAsync"/> first. A second call does nothing.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _saver.Dispose();
        foreach (var tab in Tabs)
        {
            Release(tab);
        }
    }

    // A tab with the window's settings and path history. The caller puts it in Tabs.
    private KeyTabViewModel CreateTab(RegistryBitness bitness)
    {
        var tab = new KeyTabViewModel(_services, bitness);

        // The stored settings may be newer: another window's changes come in with ActivatedAsync.
        tab.Apply(_settings);
        tab.Address.RestorePathHistory(_pathHistory);
        tab.PropertyChanged += OnTabChanged;
        tab.Values.PropertyChanged += OnValuesChanged;
        tab.Address.PropertyChanged += OnAddressChanged;
        return tab;
    }

    private void Release(KeyTabViewModel tab)
    {
        tab.PropertyChanged -= OnTabChanged;
        tab.Values.PropertyChanged -= OnValuesChanged;
        tab.Address.PropertyChanged -= OnAddressChanged;
        tab.Dispose();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(KeyTabViewModel.CurrentKey) or nameof(KeyTabViewModel.Bitness))
        {
            _saver.Changed();
        }
    }

    private void OnValuesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ValueListViewModel.Selected))
        {
            _saver.Changed();
        }
    }

    private void OnAddressChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AddressBarViewModel.PathHistory) && ReferenceEquals(sender, ActiveTab.Address))
        {
            _pathHistory = ActiveTab.Address.PathHistory;
            _saver.Changed();
        }
    }

    // What the constructor, the Settings page and an activation share.
    private void ApplySettings(HiveMindSettings settings)
    {
        var restoreChanged = settings.RestoreSession != Settings.RestoreSession;
        Settings = settings;
        _services.Audit.VerboseAudit = settings.VerboseAudit;
        foreach (var tab in Tabs)
        {
            tab.Apply(settings);
        }

        if (restoreChanged)
        {
            _saver.Changed();
        }
    }

    private void ShowStartNotices()
    {
        ShowFileProblem(_services.Settings.LastLoadProblem, "Shell_SettingsProblem_Message");
        ShowFileProblem(_services.Favorites.LastLoadProblem, "Shell_FavoritesProblem_Message");
        if (_services.Host.JournalRecoveredFrom is { } problem)
        {
            ShowNotice(NoticeSeverity.Warning, "Shell_JournalRecovered_Title", "Shell_JournalRecovered_Message", problem.ToString());
        }

        ShowBanner(StatusBar.ElevatedBanner);
        ShowBanner(StatusBar.FolderWarning);

        // Data that fell back to another folder is worth a notice each start. A drive that can't
        // protect the data is the user's choice, so it is said once (R155).
        if (_services.Host.DataRoot.Fallback != DataRootFallback.None)
        {
            ShowBanner(StatusBar.PortableWarning);
        }
        else if (StatusBar.PortableWarning is { } warning && !Settings.TipsShown.Contains(UnprotectedDriveNotice))
        {
            _services.Notices.Show(warning);

            // A settings file that couldn't be read may be fine the next time, so nothing the user
            // didn't ask for is written over it.
            if (_services.Settings.LastLoadProblem is null)
            {
                SettingsPage.Change(current => current with { TipsShown = current.TipsShown.Add(UnprotectedDriveNotice) });
            }
        }
    }

    private void ShowBanner(Notice? banner)
    {
        if (banner is not null)
        {
            _services.Notices.Show(banner);
        }
    }

    private void ShowFileProblem(string? problem, string messageKey)
    {
        if (problem is not null)
        {
            ShowNotice(NoticeSeverity.Warning, "Shell_FileProblem_Title", messageKey, problem);
        }
    }

    private void ShowSaveFailed(string reason) =>
        ShowNotice(NoticeSeverity.Warning, "Session_SaveFailed_Title", "Session_SaveFailed_Message", reason);

    private void ShowNotice(NoticeSeverity severity, string titleKey, string messageKey, string? details = null) =>
        _services.Notices.Show(new Notice(severity, _services.Localize(titleKey), _services.Localize(messageKey), details));

    // Opens the session's tabs, each at This PC until its turn comes, in place of the window's first tab.
    private List<(KeyTabViewModel Tab, TabState Saved)> OpenSavedTabs(SessionState session)
    {
        var first = ActiveTab;
        first.Address.RestorePathHistory(session.PathHistory);
        var restored = new List<(KeyTabViewModel Tab, TabState Saved)>();
        if (session.Tabs.Count == 0)
        {
            return restored;
        }

        foreach (var saved in session.Tabs)
        {
            var tab = CreateTab(saved.Bitness);
            tab.PrepareRestore(saved);
            Tabs.Add(tab);
            restored.Add((tab, saved));
        }

        ActiveTab = restored[session.ActiveTab].Tab;
        CloseTab(first);
        return restored;
    }

    // The key the command line names; null, with a notice unless it was blank, when it names none.
    // Windows splits a path that isn't quoted at its spaces, so the arguments are joined again.
    private PathParseResult? ParseCommandLine(IReadOnlyList<string> arguments)
    {
        var text = string.Join(' ', arguments);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var target = PathParser.Parse(text, _services.Host.UserSid);
        if (target is null)
        {
            ShowNotice(NoticeSeverity.Warning, "Navigate_NotAPathTitle", "Navigate_NotAPath");
        }

        return target;
    }

    // What the session keeps. With RestoreSession off that is the layout only: where the user went
    // isn't written (privacy).
    private SessionState BuildSession() =>
        Settings.RestoreSession
            ? new SessionState(
                SessionState.CurrentSchemaVersion,
                [.. Tabs.Select(tab => tab.ToTabState())],
                Math.Max(Tabs.IndexOf(ActiveTab), 0),
                Layout,
                _pathHistory)
            : new SessionState(SessionState.CurrentSchemaVersion, [], 0, Layout, []);
}
