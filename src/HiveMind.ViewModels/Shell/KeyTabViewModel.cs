using System.Collections.Specialized;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Address;
using HiveMind.ViewModels.Details;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Tree;
using HiveMind.ViewModels.Values;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// One key tab (NAV-05, NAV-06): a tree, a value list and an address bar showing one key in one
/// registry view, with its own back and forward history.
/// </summary>
/// <remarks>
/// Call every member on the UI thread. The tree and value list read the registry on the thread pool
/// (R72); the tab changes what the view binds only on the UI thread, through the dispatcher. A newer
/// navigation ends an older one quietly. The tab watches the keys it shows and reads a key again
/// in place when something outside HiveMind changes it (NAV-09).
/// </remarks>
public sealed class KeyTabViewModel : ObservableObject, IDisposable
{
    private readonly ShellServices _services;
    private TreeViewModel _tree;
    private RegistryBitness _bitness;
    private RegistryPath? _currentKey;
    private string _title;
    private bool _canGoBack;
    private bool _canGoForward;

    // Which navigation is the newest; an older one leaves the tab alone. UI thread only.
    private int _navigation;

    // Cancels the newest navigation's search of the tree when a newer one starts. UI thread only.
    private CancellationTokenSource? _navigationCancellation;

    // Where the navigation in progress is going, so a change of view can go there too. UI thread only.
    private Target? _pending;

    // Watches the keys the tab shows, for changes made outside HiveMind (NAV-09).
    private readonly WatchCoordinator _watches;

    // The saved tab this one stands for until its key and value are shown. UI thread only.
    private TabState? _saved;

    // What Apply last got, for the tree of another view. UI thread only.
    private HiveMindSettings _settings;

    // Whether Dispose ran. UI thread only.
    private bool _disposed;

    // Whether an UpdateVisible is posted already, so a burst of row changes costs one. UI thread only.
    private bool _visiblePending;

    // The keys whose reload after a change is running; true when one more is wanted. UI thread only.
    private readonly Dictionary<RegistryPath, bool> _changes = [];

    /// <summary>Creates a tab that shows This PC: the root keys, and no key yet.</summary>
    /// <param name="services">What the tab reads the registry, settings and journal through.</param>
    /// <param name="bitness">The registry view the tab starts in.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bitness"/> is not a view.</exception>
    /// <exception cref="IOException">The settings file couldn't be read.</exception>
    public KeyTabViewModel(ShellServices services, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(services);
        ThrowIfNotAView(bitness);
        _services = services;
        _bitness = bitness;

        _settings = services.Settings.Current;
        _tree = NewTree(bitness);
        Values = new ValueListViewModel(services.Source, services.Dispatcher, services.Resolver, services.Localize);
        Address = new AddressBarViewModel(services.Source, services.Host.UserSid);
        Details = new KeyDetailsViewModel(services.Source, services.Dispatcher, services.Localize);
        _watches = new WatchCoordinator(services.Source, services.Dispatcher);
        _title = services.Localize("Tab_ThisPC");
        Apply(_settings);
        _watches.KeyChanged += OnKeyChanged;
        _tree.Rows.CollectionChanged += OnRowsChanged;
    }

    /// <summary>The key tree, in <see cref="Bitness"/>'s view. A change of view replaces it.</summary>
    public TreeViewModel Tree
    {
        get => _tree;
        private set => SetProperty(ref _tree, value);
    }

    /// <summary>The values of <see cref="CurrentKey"/>.</summary>
    public ValueListViewModel Values { get; }

    /// <summary>The address bar.</summary>
    public AddressBarViewModel Address { get; }

    /// <summary>The details of <see cref="CurrentKey"/> (VIEW-04), loaded with each key.</summary>
    public KeyDetailsViewModel Details { get; }

    /// <summary>The keys this tab went to, for Back and Forward.</summary>
    public NavigationHistory History { get; } = new();

    /// <summary>The registry view the tab reads.</summary>
    public RegistryBitness Bitness
    {
        get => _bitness;
        private set => SetProperty(ref _bitness, value);
    }

    /// <summary>The key the tab shows, or <see langword="null"/> for This PC.</summary>
    public RegistryPath? CurrentKey
    {
        get => _currentKey;
        private set => SetProperty(ref _currentKey, value);
    }

    /// <summary>The tab's header: the key's name, a root's full name, or <c>Tab_ThisPC</c>.</summary>
    public string Title
    {
        get => _title;
        private set => SetProperty(ref _title, value);
    }

    /// <summary>Whether Back has somewhere to go. The tab raises its change, as <see cref="History"/> does not.</summary>
    public bool CanGoBack
    {
        get => _canGoBack;
        private set => SetProperty(ref _canGoBack, value);
    }

    /// <summary>Whether Forward has somewhere to go. The tab raises its change, as <see cref="History"/> does not.</summary>
    public bool CanGoForward
    {
        get => _canGoForward;
        private set => SetProperty(ref _canGoForward, value);
    }

    /// <summary>
    /// Shows a key: reveals it in the tree, loads its values and, if asked, selects one, updates the
    /// address bar and the title, and records the navigation (the journal keeps it only in Verbose
    /// audit mode). A key that is missing or can't be opened shows the nearest one that can, with a
    /// Warning notice that offers to go there; the tree stops at SAM and SECURITY without one, as
    /// the value list says those hives are locked (SEC-06).
    /// </summary>
    /// <param name="path">The key to show.</param>
    /// <param name="valueName">
    /// The value to select, matched ignoring case, or <see langword="null"/>. A value that isn't
    /// there selects nothing and says nothing.
    /// </param>
    /// <param name="addToHistory">
    /// Whether the key reached goes into <see cref="History"/> and the address bar's path history;
    /// Back and Forward pass <see langword="false"/>.
    /// </param>
    /// <returns>A task that completes when the key and its values are shown, or a newer navigation took over.</returns>
    public async Task NavigateAsync(RegistryPath path, string? valueName = null, bool addToHistory = true)
    {
        ArgumentNullException.ThrowIfNull(path);

        // The user chose another place than the session's.
        _saved = null;
        await GoAsync(path, valueName, addToHistory ? Arrival.New : Arrival.MissingNotice).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows the key and the selected value a session saved, in the view this tab has now. Unlike
    /// <see cref="NavigateAsync"/> it shows no notice for a missing key, and the address bar's path
    /// history stays as it is. A tab saved at This PC goes nowhere.
    /// </summary>
    /// <param name="state">The saved tab.</param>
    /// <returns>
    /// <see langword="false"/> when the key is missing or can't be opened, so the tab shows the nearest
    /// one that can; <see langword="true"/> otherwise, also when a newer navigation took over.
    /// </returns>
    public async Task<bool> RestoreAsync(TabState state)
    {
        PrepareRestore(state);
        if (_saved is null)
        {
            return true;
        }

        if (PathParser.ParseSaved(state.Path, _services.Host.UserSid) is not { } parsed)
        {
            _saved = null;
            return false;
        }

        return await GoAsync(parsed.Key, state.SelectedValue, Arrival.History).ConfigureAwait(false);
    }

    /// <summary>
    /// What a session keeps of the tab: its key's full form, or an empty path at This PC, its view and
    /// its selected value. A tab still to be restored gives what it was saved as.
    /// </summary>
    /// <returns>The tab's state.</returns>
    public TabState ToTabState() =>
        _saved is { } saved
            ? saved with { Bitness = _bitness }
            : new TabState(_currentKey?.ToString() ?? string.Empty, _bitness, Values.Selected?.Entry?.Name);

    /// <summary>
    /// Makes the tab follow the settings: the value list's mode, the form of paths, the tree's
    /// timestamps and its expand-all limit. A tree made later for another view follows them too.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public void Apply(HiveMindSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        Values.Mode = settings.Mode;
        Address.DisplayFormat = settings.UseAbbreviations ? PathFormat.Abbreviated : PathFormat.Full;
        ApplyTo(_tree);
    }

    /// <summary>Whether the tab still stands for a saved tab, which <see cref="RestoreAsync"/> has not shown yet.</summary>
    internal bool IsWaitingToRestore => _saved is not null;

    /// <summary>The key the tab is going to, or else the one it shows. UI thread only.</summary>
    internal RegistryPath? Destination => _pending?.Path ?? _currentKey;

    /// <summary>
    /// Ends the navigation in progress if it hasn't shown its key yet: the user selected another row
    /// meanwhile, and it must not take the selection back. UI thread only.
    /// </summary>
    internal void StopNavigation()
    {
        if (_pending is { } pending && pending.Path != _currentKey)
        {
            _navigation++;
            CancelQuietly(_navigationCancellation);
            _navigationCancellation = null;
            _pending = null;
            History.Revert();
            UpdateCanGo();
        }
    }

    /// <summary>Makes the tab stand for a saved one until <see cref="RestoreAsync"/> shows it or the user navigates.</summary>
    /// <param name="state">The saved tab.</param>
    internal void PrepareRestore(TabState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _saved = state.Path.Length == 0 ? null : state;
    }

    /// <summary>
    /// Goes to the key a text names, in any form <see cref="PathParser"/> reads, selecting the value
    /// it names, if any. Text that is not a registry path shows a Warning notice listing the forms.
    /// </summary>
    /// <param name="text">What the user typed or pasted.</param>
    /// <returns>
    /// <see langword="true"/> when the text was a path, even when the key was missing (the notice
    /// says so); <see langword="false"/> when it was not, and the tab is unchanged.
    /// </returns>
    public Task<bool> NavigateToTextAsync(string text) =>
        NavigateToParsedAsync(PathParser.Parse(text, _services.Host.UserSid));

    /// <summary>
    /// Goes to the key a path names that HiveMind saved or listed: a favorite, a path in the address
    /// bar's history, or one of its suggestions. As <see cref="NavigateToTextAsync"/>, but white space
    /// at the end belongs to the key's name.
    /// </summary>
    /// <param name="path">The saved path.</param>
    /// <returns>As <see cref="NavigateToTextAsync"/>.</returns>
    public Task<bool> NavigateToSavedPathAsync(string path) =>
        NavigateToParsedAsync(PathParser.ParseSaved(path, _services.Host.UserSid));

    private async Task<bool> NavigateToParsedAsync(PathParseResult? target)
    {
        if (target is not { } parsed)
        {
            _services.Notices.Show(new Notice(
                NoticeSeverity.Warning,
                _services.Localize("Navigate_NotAPathTitle"),
                _services.Localize("Navigate_NotAPath")));
            return false;
        }

        await NavigateAsync(parsed.Key, parsed.ValueName).ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes back to the previous key in <see cref="History"/>; with none, does nothing.</summary>
    /// <returns>A task that completes when the key is shown.</returns>
    public Task GoBackAsync() => GoThroughHistoryAsync(History.Back());

    /// <summary>Goes forward to the next key in <see cref="History"/>; with none, does nothing.</summary>
    /// <returns>A task that completes when the key is shown.</returns>
    public Task GoForwardAsync() => GoThroughHistoryAsync(History.Forward());

    /// <summary>Goes to the parent of <see cref="CurrentKey"/>; at a root key or This PC, does nothing.</summary>
    /// <returns>A task that completes when the key is shown.</returns>
    public Task GoToParentAsync() =>
        _currentKey?.Parent is { } parent ? NavigateAsync(parent) : Task.CompletedTask;

    /// <summary>
    /// Changes the registry view: a new tree in that view replaces <see cref="Tree"/>, and the key the
    /// tab shows, or is going to, is shown again in it with its values and its selected value. The
    /// view the tab is in already changes nothing.
    /// </summary>
    /// <param name="bitness">The view to read.</param>
    /// <returns>A task that completes when the key is shown again.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="bitness"/> is not a view.</exception>
    public Task SetBitnessAsync(RegistryBitness bitness)
    {
        ThrowIfNotAView(bitness);
        if (bitness == _bitness)
        {
            return Task.CompletedTask;
        }

        var again = _pending
            ?? (_currentKey is { } key ? new Target(key, Values.Selected?.Entry?.Name) : null);

        // An older navigation, in the old tree, must not change the tab now.
        _navigation++;
        CancelQuietly(_navigationCancellation);
        _navigationCancellation = null;
        _pending = null;

        // A new tree has no badges, and the old view's watches go at once.
        _tree.Rows.CollectionChanged -= OnRowsChanged;
        Tree = NewTree(bitness);
        _tree.Rows.CollectionChanged += OnRowsChanged;
        Bitness = bitness;
        UpdateVisible();
        if (again is null)
        {
            return Task.CompletedTask;
        }

        // A tab whose restore this interrupts still has its key to add to the history.
        return GoAsync(again.Path, again.ValueName, _saved is null ? Arrival.MissingNotice : Arrival.MissingNotice | Arrival.History);
    }

    /// <summary>
    /// Reads <see cref="CurrentKey"/> again: its tree row and subkeys, and its values, keeping the
    /// selected value when it is still there. At This PC, does nothing.
    /// </summary>
    /// <returns>A task that completes when the key is shown again.</returns>
    public async Task RefreshAsync()
    {
        if (_currentKey is not { } key)
        {
            return;
        }

        // UI thread: what to read again, before anything runs.
        var navigation = _navigation;
        var tree = _tree;
        var bitness = _bitness;
        var row = tree.Selected is { } selected && selected.Path == key ? selected : null;
        var valueName = Values.Selected?.Entry?.Name;

        if (row is not null)
        {
            row.ChangedExternally = false;
            await tree.RefreshAsync(row).ConfigureAwait(false);
        }

        // A navigation that started meanwhile, or one already under way that has shown another key,
        // owns the value list now.
        var load = await _services.Dispatcher.RunAsync(() => StillShows(navigation, key) ? Values.LoadAsync(key, bitness, row?.LastWriteTime) : null)
            .ConfigureAwait(false);
        if (load is null)
        {
            return;
        }

        await load.ConfigureAwait(false);
        if (valueName is not null)
        {
            await _services.Dispatcher.RunAsync(() => StillShows(navigation, key) && SelectValue(valueName)).ConfigureAwait(false);
        }

        var details = await _services.Dispatcher.RunAsync(() => StillShows(navigation, key) ? Details.LoadAsync(key, bitness, Values.Entries) : null)
            .ConfigureAwait(false);
        if (details is not null)
        {
            await details.ConfigureAwait(false);
        }

        await _services.Dispatcher.RunAsync(() =>
        {
            if (navigation == _navigation)
            {
                UpdateVisible();
            }

            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Stops watching the keys the tab shows and ends the navigation in progress; a change that
    /// arrives later does nothing. The shell calls it when a tab closes. Call it on the UI thread; a
    /// second call does nothing.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // What the navigation in progress would still show is for nobody.
        _navigation++;
        _watches.KeyChanged -= OnKeyChanged;
        _tree.Rows.CollectionChanged -= OnRowsChanged;
        _watches.Dispose();
        CancelQuietly(_navigationCancellation);
    }

    /// <summary>
    /// Copies <see cref="CurrentKey"/>'s path to the clipboard in a format, by default the address
    /// bar's (NAV-07). It copies nothing at This PC, or when a name in the path holds a NUL: nothing
    /// with a NUL goes to the clipboard (R133). A key's path is not value data, so the copy is not
    /// journaled.
    /// </summary>
    /// <param name="format">The format, or <see langword="null"/> for the address bar's.</param>
    public void CopyPath(PathFormat? format = null)
    {
        if (_currentKey is not { } key || key.Segments.Any(segment => segment.Contains('\0', StringComparison.Ordinal)))
        {
            return;
        }

        _services.Clipboard.SetText(PathFormatter.Format(key, format ?? Address.DisplayFormat, _services.Host.UserSid));
    }

    private static void ThrowIfNotAView(RegistryBitness bitness)
    {
        if (bitness is not (RegistryBitness.Bits64 or RegistryBitness.Bits32))
        {
            throw new ArgumentOutOfRangeException(nameof(bitness), bitness, "The registry view is 64-bit or 32-bit.");
        }
    }

    private static void CancelQuietly(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Its navigation already ended and disposed it.
        }
    }

    // R122, R147, R149: the tree's text comes from the .resw, and its expand-all limit from the
    // settings, where a value below 1 means the default.
    private TreeViewModel NewTree(RegistryBitness bitness)
    {
        var tree = new TreeViewModel(
            _services.Source, _services.Dispatcher, bitness, _settings.ExpandAllLimit, _services.Localize);
        ApplyTo(tree);
        return tree;
    }

    private void ApplyTo(TreeViewModel tree)
    {
        tree.ShowTimestamps = _settings.ShowTreeTimestamps;
        tree.ExpandAllLimit = _settings.ExpandAllLimit;
    }

    // UI thread. Shows a key, for NavigateAsync, a restored tab and a change of view. Returns false when
    // it is missing or can't be opened, so the tab stopped short of it, and true otherwise, also when a
    // newer navigation took over.
    private async Task<bool> GoAsync(RegistryPath path, string? valueName, Arrival arrival)
    {
        // The action on a notice outlives the tab.
        if (_disposed)
        {
            return true;
        }

        // This navigation supersedes any in progress.
        var navigation = ++_navigation;
        var previous = _navigationCancellation;
        using var cancellation = new CancellationTokenSource();
        _navigationCancellation = cancellation;
        CancelQuietly(previous);
        _pending = new Target(path, valueName);
        var tree = _tree;
        var token = cancellation.Token;
        try
        {
            // A navigation is recorded as asked for. The App passes a QueuedReadAudit, which drops the
            // record unless Verbose audit is on, writes it off this thread, and never fails here (R154).
            var target = PathFormatter.Format(path, PathFormat.Full, _services.Host.UserSid);
            _services.Audit.Record(JournalAction.Navigation, new JournalBody(AuditKinds.Navigate, Target: target));

            var row = await tree.RevealAsync(path, token).ConfigureAwait(false);

            // SEC-06: the tree never opens SAM or SECURITY, so stopping there is not a missing key; the
            // value list says the hive is locked.
            var missing = row is null || (row.Path != path && !ProtectedHives.IsProtected(row.Path));
            var superseded = false;
            var load = await _services.Dispatcher.RunAsync(() =>
            {
                superseded = navigation != _navigation;
                return superseded ? null : Show(path, row, missing, arrival);
            }).ConfigureAwait(false);
            if (load is null)
            {
                return superseded || !missing;
            }

            await load.ConfigureAwait(false);
            var details = await _services.Dispatcher.RunAsync(() =>
            {
                if (navigation != _navigation)
                {
                    return null;
                }

                if (valueName is not null)
                {
                    SelectValue(valueName);
                }

                _saved = null;
                return Details.LoadAsync(_currentKey!, Bitness, Values.Entries, token);
            }).ConfigureAwait(false);
            if (details is not null)
            {
                await details.ConfigureAwait(false);
            }

            return !missing;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer navigation cancelled this one; that one owns the tab now.
            return true;
        }
        finally
        {
            await _services.Dispatcher.RunAsync(() =>
            {
                if (ReferenceEquals(_navigationCancellation, cancellation))
                {
                    _navigationCancellation = null;
                    _pending = null;
                }
            }).ConfigureAwait(false);
        }
    }

    private Task GoThroughHistoryAsync(RegistryPath? path)
    {
        UpdateCanGo();
        return path is null ? Task.CompletedTask : NavigateAsync(path, addToHistory: false);
    }

    // UI thread. Shows the key the tree reached and starts loading its values; null when there is
    // nothing to load because the source has no such root.
    private Task? Show(RegistryPath requested, TreeRowViewModel? row, bool missing, Arrival arrival)
    {
        if (missing)
        {
            // The saved key can't be shown, so the session keeps what the tab shows now.
            _saved = null;
        }

        if (missing && arrival.HasFlag(Arrival.MissingNotice))
        {
            ShowMissing(requested, row?.Path);
        }

        if (row is null)
        {
            return null;
        }

        var reached = row.Path;
        Tree.Selected = row;
        CurrentKey = reached;
        Address.Show(reached);
        Title = TitleFor(reached);
        if (arrival.HasFlag(Arrival.History))
        {
            // The new key follows the one shown until now, not one that Back was still going to.
            History.Revert();
            History.Push(reached);
            UpdateCanGo();
        }

        History.Confirm();

        if (arrival.HasFlag(Arrival.PathHistory))
        {
            Address.Remember(reached);
        }

        // Selecting a key again means its change has been seen.
        row.ChangedExternally = false;
        UpdateVisible();
        return Values.LoadAsync(reached, Bitness, row.LastWriteTime);
    }

    // UI thread. Watches the current key and the expanded rows, nearest the selected row first.
    private void UpdateVisible()
    {
        _visiblePending = false;
        if (_disposed)
        {
            return;
        }

        var keys = new List<RegistryPath>();
        if (_currentKey is { } current)
        {
            keys.Add(current);
        }

        var rows = Tree.Rows;
        var origin = Tree.Selected is { } selected ? rows.IndexOf(selected) : 0;
        keys.AddRange(rows
            .Select((row, index) => (row, index))
            .Where(item => item.row.IsExpanded && item.row.Path != _currentKey)
            .OrderBy(item => Math.Abs(item.index - origin))
            .ThenBy(item => item.index)
            .Select(item => item.row.Path));
        _watches.SetVisible(keys, _bitness);
    }

    // UI thread. Recomputes the watched keys once for a burst of row changes.
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (!_visiblePending && !_disposed)
        {
            _visiblePending = true;
            _services.Dispatcher.Post(UpdateVisible);
        }
    }

    // UI thread: the coordinator raises KeyChanged there.
    private void OnKeyChanged(RegistryPath key)
    {
        if (_disposed)
        {
            return;
        }

        if (Tree.Rows.FirstOrDefault(row => row.Path == key) is { } shown)
        {
            shown.ChangedExternally = true;
        }

        if (_changes.ContainsKey(key))
        {
            _changes[key] = true;
            return;
        }

        _changes[key] = false;
        _services.Dispatcher.Observe(RefreshChangedAsync(key));
    }

    private async Task RefreshChangedAsync(RegistryPath key)
    {
        do
        {
            await RefreshOnceAsync(key).ConfigureAwait(false);
        }
        while (await _services.Dispatcher.RunAsync(() => TakeAgain(key)).ConfigureAwait(false));
    }

    // UI thread. Whether a change arrived while the key reloaded; forgets the key when none did.
    private bool TakeAgain(RegistryPath key)
    {
        if (!_disposed && _changes.TryGetValue(key, out var again) && again)
        {
            _changes[key] = false;
            return true;
        }

        _changes.Remove(key);
        return false;
    }

    // Any thread. Reads a changed key again in place: its tree row and, for the current key, its
    // values and details. No audit record, notice, history, address or focus change (NAV-09).
    private async Task RefreshOnceAsync(RegistryPath key)
    {
        var start = await _services.Dispatcher.RunAsync(() =>
        {
            if (_disposed)
            {
                return null;
            }

            var tree = _tree;
            var row = tree.Rows.FirstOrDefault(r => r.Path == key);
            return new Reload(_navigation, _bitness, key == _currentKey, row, row is null ? Task.CompletedTask : tree.RefreshAsync(row));
        }).ConfigureAwait(false);
        if (start is null)
        {
            return;
        }

        await start.TreeRefresh.ConfigureAwait(false);
        if (start.IsCurrent)
        {
            // The row's last write time is read here, after the tree refresh.
            var values = await _services.Dispatcher.RunAsync(
                () => StillShows(start.Navigation, key)
                    ? Values.ReloadAsync(key, start.Bitness, start.Row?.LastWriteTime)
                    : null).ConfigureAwait(false);
            if (values is not null)
            {
                await values.ConfigureAwait(false);
            }

            var details = await _services.Dispatcher.RunAsync(
                () => StillShows(start.Navigation, key)
                    ? Details.LoadAsync(key, start.Bitness, Values.Entries)
                    : null).ConfigureAwait(false);
            if (details is not null)
            {
                await details.ConfigureAwait(false);
            }
        }

        // It also adds back a key the coordinator dropped after a failed reopen (R153).
        await _services.Dispatcher.RunAsync(() =>
        {
            UpdateVisible();
            return true;
        }).ConfigureAwait(false);
    }

    // UI thread. Whether work begun for a key may still show it: the tab isn't disposed, no
    // navigation began since, and the key is still the current one. A navigation already under way
    // when the work began has the same number until it shows its key, so the key is compared too.
    private bool StillShows(int navigation, RegistryPath key) =>
        !_disposed && navigation == _navigation && key == _currentKey;

    // UI thread. The Warning notice for a key that is missing or can't be opened, offering the
    // nearest one that can.
    private void ShowMissing(RegistryPath requested, RegistryPath? nearest)
    {
        _services.Notices.Show(new Notice(
            NoticeSeverity.Warning,
            _services.Localize("Navigate_KeyMissingTitle"),
            Format("Navigate_KeyMissing", Address.FormatForDisplay(requested)),
            ActionLabel: nearest is null ? null : Format("Navigate_GoToParent", Address.FormatForDisplay(nearest)),
            Action: nearest is null ? null : () => _services.Dispatcher.Observe(NavigateAsync(nearest))));
    }

    // UI thread. Selects the value with that name, ignoring case; a value that isn't there selects
    // nothing (M2's ghost rows will show it).
    private bool SelectValue(string valueName)
    {
        Values.Selected = Values.Rows.FirstOrDefault(
            row => row.Entry is { } entry && string.Equals(entry.Name, valueName, StringComparison.OrdinalIgnoreCase));
        return Values.Selected is not null;
    }

    private void UpdateCanGo()
    {
        CanGoBack = History.CanGoBack;
        CanGoForward = History.CanGoForward;
    }

    private string TitleFor(RegistryPath? key) => key switch
    {
        null => _services.Localize("Tab_ThisPC"),
        { IsRoot: true } => RegistryNames.RootFullName(key.Root),
        _ => RegistryNames.ForDisplay(key.Leaf),
    };

    private string Format(string key, string argument) =>
        string.Format(CultureInfo.CurrentCulture, _services.Localize(key), argument);

    // What reaching a key does besides showing it.
    [Flags]
    private enum Arrival
    {
        None = 0,

        // It goes into the tab's Back and Forward history.
        History = 1,

        // It goes into the address bar's path history.
        PathHistory = 2,

        // A key that is missing or can't be opened shows a notice.
        MissingNotice = 4,

        // The user went there.
        New = History | PathHistory | MissingNotice,
    }

    // A key to show, and the value to select there.
    private sealed record Target(RegistryPath Path, string? ValueName);

    // What a reload after a change captured on the UI thread: the newest navigation then, the view,
    // whether the key was the current one, its row, and the row's refresh, started.
    private sealed record Reload(int Navigation, RegistryBitness Bitness, bool IsCurrent, TreeRowViewModel? Row, Task TreeRefresh);
}
