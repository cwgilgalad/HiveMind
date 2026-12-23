using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.ExceptionServices;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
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
    private readonly int _expandAllLimit;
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

        // The tab reads the settings once: the shell makes new tabs when they change (Task 16).
        var settings = services.Settings.Load();
        _expandAllLimit = settings.ExpandAllLimit;
        _tree = NewTree(bitness);
        Values = new ValueListViewModel(services.Source, services.Dispatcher, services.Resolver, services.Localize);
        Address = new AddressBarViewModel(services.Source, services.Host.UserSid)
        {
            DisplayFormat = settings.UseAbbreviations ? PathFormat.Abbreviated : PathFormat.Full,
        };
        Details = new KeyDetailsViewModel(services.Source, services.Dispatcher, services.Localize);
        _watches = new WatchCoordinator(services.Source, services.Dispatcher);
        _title = services.Localize("Tab_ThisPC");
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
    /// <exception cref="IOException">The journal couldn't record the navigation; the tab is unchanged.</exception>
    public async Task NavigateAsync(RegistryPath path, string? valueName = null, bool addToHistory = true)
    {
        ArgumentNullException.ThrowIfNull(path);

        // UI thread: this navigation supersedes any in progress.
        var navigation = ++_navigation;
        var previous = _navigationCancellation;
        using var cancellation = new CancellationTokenSource();
        _navigationCancellation = cancellation;
        CancelQuietly(previous);
        _pending = new Target(path, valueName);
        var tree = _tree;
        var bitness = _bitness;
        var token = cancellation.Token;
        try
        {
            // The journal writes through to disk, so it records off the UI thread. A navigation is
            // recorded as asked for; the sink drops it unless Verbose audit is on.
            var target = PathFormatter.Format(path, PathFormat.Full, _services.Host.UserSid);
            await Task.Run(
                () => _services.Audit.Record(JournalAction.Navigation, new JournalBody(AuditKinds.Navigate, Target: target)),
                CancellationToken.None).ConfigureAwait(false);

            var row = await tree.RevealAsync(path, token).ConfigureAwait(false);
            var load = await OnUiAsync(() => navigation == _navigation ? Show(path, row, addToHistory) : null).ConfigureAwait(false);
            if (load is null)
            {
                return;
            }

            await load.ConfigureAwait(false);
            if (valueName is not null)
            {
                await OnUiAsync(() => navigation == _navigation && SelectValue(valueName)).ConfigureAwait(false);
            }

            var details = await OnUiAsync(
                () => navigation == _navigation ? Details.LoadAsync(_currentKey!, Bitness, Values.Entries, token) : null)
                .ConfigureAwait(false);
            if (details is not null)
            {
                await details.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer navigation cancelled this one; that one owns the tab now.
        }
        finally
        {
            await OnUiAsync(() =>
            {
                if (ReferenceEquals(_navigationCancellation, cancellation))
                {
                    _navigationCancellation = null;
                    _pending = null;
                }

                return true;
            }).ConfigureAwait(false);
        }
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
    public async Task<bool> NavigateToTextAsync(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (PathParser.Parse(text, _services.Host.UserSid) is not { } parsed)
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
        return again is null ? Task.CompletedTask : NavigateAsync(again.Path, again.ValueName, addToHistory: false);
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
        var load = await OnUiAsync(() => StillShows(navigation, key) ? Values.LoadAsync(key, bitness, row?.LastWriteTime) : null)
            .ConfigureAwait(false);
        if (load is null)
        {
            return;
        }

        await load.ConfigureAwait(false);
        if (valueName is not null)
        {
            await OnUiAsync(() => StillShows(navigation, key) && SelectValue(valueName)).ConfigureAwait(false);
        }

        var details = await OnUiAsync(() => StillShows(navigation, key) ? Details.LoadAsync(key, bitness, Values.Entries) : null)
            .ConfigureAwait(false);
        if (details is not null)
        {
            await details.ConfigureAwait(false);
        }

        await OnUiAsync(() =>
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
    /// arrives later does nothing. Task 16 calls it when a tab closes. Call it on the UI thread; a
    /// second call does nothing.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
    private TreeViewModel NewTree(RegistryBitness bitness) =>
        new(_services.Source, _services.Dispatcher, bitness, _expandAllLimit, _services.Localize);

    private Task GoThroughHistoryAsync(RegistryPath? path)
    {
        UpdateCanGo();
        return path is null ? Task.CompletedTask : NavigateAsync(path, addToHistory: false);
    }

    // UI thread. Shows the key the tree reached and starts loading its values; null when there is
    // nothing to load because the source has no such root.
    private Task? Show(RegistryPath requested, TreeRowViewModel? row, bool addToHistory)
    {
        if (row is null)
        {
            ShowMissing(requested, null);
            return null;
        }

        var reached = row.Path;
        Tree.Selected = row;
        CurrentKey = reached;
        Address.Show(reached);
        Title = TitleFor(reached);
        if (addToHistory)
        {
            History.Push(reached);
            Address.Remember(reached);
            UpdateCanGo();
        }

        // SEC-06: the tree never opens SAM or SECURITY, so stopping there is not a missing key; the
        // value list says the hive is locked.
        if (reached != requested && !ProtectedHives.IsProtected(reached))
        {
            ShowMissing(requested, reached);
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
        Observe(RefreshChangedAsync(key));
    }

    private async Task RefreshChangedAsync(RegistryPath key)
    {
        do
        {
            await RefreshOnceAsync(key).ConfigureAwait(false);
        }
        while (await OnUiAsync(() => TakeAgain(key)).ConfigureAwait(false));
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
        var start = await OnUiAsync(() =>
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
            var values = await OnUiAsync(
                () => StillShows(start.Navigation, key)
                    ? Values.ReloadAsync(key, start.Bitness, start.Row?.LastWriteTime)
                    : null).ConfigureAwait(false);
            if (values is not null)
            {
                await values.ConfigureAwait(false);
            }

            var details = await OnUiAsync(
                () => StillShows(start.Navigation, key)
                    ? Details.LoadAsync(key, start.Bitness, Values.Entries)
                    : null).ConfigureAwait(false);
            if (details is not null)
            {
                await details.ConfigureAwait(false);
            }
        }

        // It also adds back a key the coordinator dropped after a failed reopen (R153).
        await OnUiAsync(() =>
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

    // Starts work the tab doesn't await and hands any fault to the UI thread, where a test's
    // DrainAsync rethrows it and the app's unhandled-exception handler sees it (Task 17). Not async
    // void: its throw after a test's dispatcher is disposed would end the test host.
    private void Observe(Task task) =>
        _ = task.ContinueWith(
            static (faulted, state) =>
            {
                var failure = ExceptionDispatchInfo.Capture(faulted.Exception!.InnerExceptions[0]);
                ((IUiDispatcher)state!).Post(failure.Throw);
            },
            _services.Dispatcher,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    // UI thread. The Warning notice for a key that is missing or can't be opened, offering the
    // nearest one that can.
    private void ShowMissing(RegistryPath requested, RegistryPath? nearest)
    {
        _services.Notices.Show(new Notice(
            NoticeSeverity.Warning,
            _services.Localize("Navigate_KeyMissingTitle"),
            Format("Navigate_KeyMissing", Address.FormatForDisplay(requested)),
            ActionLabel: nearest is null ? null : Format("Navigate_GoToParent", Address.FormatForDisplay(nearest)),
            Action: nearest is null ? null : () => _ = NavigateAsync(nearest)));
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

    // Runs a read or change on the UI thread: at once when called there, else posted.
    private Task<T> OnUiAsync<T>(Func<T> action)
    {
        if (_services.Dispatcher.HasThreadAccess)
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

        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _services.Dispatcher.Post(() =>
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

    // A key to show, and the value to select there.
    private sealed record Target(RegistryPath Path, string? ValueName);

    // What a reload after a change captured on the UI thread: the newest navigation then, the view,
    // whether the key was the current one, its row, and the row's refresh, started.
    private sealed record Reload(int Navigation, RegistryBitness Bitness, bool IsCurrent, TreeRowViewModel? Row, Task TreeRefresh);
}
