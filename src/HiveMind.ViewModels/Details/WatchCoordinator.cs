using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Details;

/// <summary>
/// Watches the keys a tab shows for changes (NAV-09): at most <see cref="MaxWatchedKeys"/> of them,
/// never SAM or SECURITY, and only when the source can watch. Watches open on the thread pool, and
/// <see cref="KeyChanged"/> is raised on the UI thread, once for any number of changes that arrive
/// before it runs. After each change the key's watch is opened again, so a key that was deleted and
/// re-created is watched again, and one that is gone is dropped.
/// </summary>
public sealed class WatchCoordinator : IDisposable
{
    /// <summary>The most keys watched at once.</summary>
    public const int MaxWatchedKeys = 64;

    private readonly IRegistrySource _source;
    private readonly IUiDispatcher _dispatcher;

    // Guards everything below. Watches are opened and disposed outside it.
    private readonly Lock _gate = new();
    private readonly Dictionary<RegistryPath, Entry> _entries = [];
    private readonly List<Task> _opens = [];
    private RegistryBitness? _bitness;
    private bool _disposed;

    /// <summary>Creates a coordinator that watches nothing yet.</summary>
    /// <param name="source">The source whose keys to watch.</param>
    /// <param name="dispatcher">The UI thread, where <see cref="KeyChanged"/> is raised.</param>
    public WatchCoordinator(IRegistrySource source, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _source = source;
        _dispatcher = dispatcher;
    }

    /// <summary>Raised on the UI thread when a watched key changed.</summary>
    public event Action<RegistryPath>? KeyChanged;

    /// <summary>
    /// How many keys are watched, or being opened to be watched. A key whose watch couldn't be
    /// opened leaves the count.
    /// </summary>
    public int WatchedCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Watches these keys in place of the last call's: the first <see cref="MaxWatchedKeys"/>
    /// distinct ones, leaving out SAM, SECURITY and the keys below them. A key that was already
    /// watched in the same view keeps its watch. May be called on any thread.
    /// </summary>
    /// <param name="keys">The keys the tab shows, most important first.</param>
    /// <param name="bitness">The view the tab reads.</param>
    /// <exception cref="ObjectDisposedException">The coordinator was disposed.</exception>
    public void SetVisible(IReadOnlyList<RegistryPath> keys, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var canWatch = (_source.Capabilities & SourceCapabilities.Watch) != 0;
        var wanted = new List<RegistryPath>();
        var distinct = new HashSet<RegistryPath>();
        foreach (var key in keys)
        {
            if (key is null)
            {
                throw new ArgumentException("The list holds a null key.", nameof(keys));
            }

            if (canWatch && wanted.Count < MaxWatchedKeys && !ProtectedHives.IsProtected(key) && distinct.Add(key))
            {
                wanted.Add(key);
            }
        }

        var doomed = new List<IDisposable>();
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // A watch belongs to one view, so a new view replaces every watch.
            if (_bitness != bitness)
            {
                _bitness = bitness;
                RemoveWhere(_ => true, doomed);
            }
            else
            {
                RemoveWhere(key => !distinct.Contains(key), doomed);
            }

            foreach (var key in wanted)
            {
                if (!_entries.ContainsKey(key))
                {
                    var entry = new Entry(key, bitness);
                    _entries.Add(key, entry);
                    StartOpen(entry);
                }
            }
        }

        DisposeAll(doomed);
    }

    /// <summary>
    /// Completes once every watch open started so far has finished, including the opens started
    /// meanwhile. Opens run on the thread pool; this lets a caller wait for them.
    /// </summary>
    /// <returns>A task that throws if an open failed for a reason other than the key itself.</returns>
    public async Task WhenOpenedAsync()
    {
        while (true)
        {
            Task[] pending;
            lock (_gate)
            {
                _opens.RemoveAll(open => open.IsCompletedSuccessfully);
                pending = [.. _opens];
            }

            if (pending.Length == 0)
            {
                return;
            }

            await Task.WhenAll(pending).ConfigureAwait(false);
        }
    }

    /// <summary>Stops watching every key. Changes that arrive later are dropped.</summary>
    public void Dispose()
    {
        var doomed = new List<IDisposable>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            RemoveWhere(_ => true, doomed);
        }

        DisposeAll(doomed);
    }

    private static void DisposeAll(List<IDisposable> watches)
    {
        foreach (var watch in watches)
        {
            watch.Dispose();
        }
    }

    // Takes the matching entries out of the set and collects their watches. Call it holding the lock.
    private void RemoveWhere(Func<RegistryPath, bool> match, List<IDisposable> doomed)
    {
        foreach (var key in _entries.Keys.Where(match).ToList())
        {
            var entry = _entries[key];
            _entries.Remove(key);
            if (entry.Watch is { } watch)
            {
                doomed.Add(watch);
                entry.Watch = null;
            }
        }
    }

    // Opens a watch for the entry on the thread pool (R72). Call it holding the lock.
    private void StartOpen(Entry entry)
    {
        _opens.RemoveAll(open => open.IsCompletedSuccessfully);
        _opens.Add(Task.Run(() => Open(entry)));
    }

    // Thread pool. Opens a new watch and puts it in place of the entry's old one, then disposes the
    // old one. A key that can't be opened leaves the set.
    private void Open(Entry entry)
    {
        IDisposable opened;
        try
        {
            opened = _source.Watch(entry.Key, entry.Bitness, () => OnChanged(entry));
        }
        catch (RegistrySourceException)
        {
            // The key is gone or locked now. The tab adds it again when it shows it again.
            IDisposable? old = null;
            lock (_gate)
            {
                if (IsCurrent(entry))
                {
                    _entries.Remove(entry.Key);
                    old = entry.Watch;
                    entry.Watch = null;
                }
            }

            old?.Dispose();
            return;
        }

        IDisposable? replaced;
        lock (_gate)
        {
            if (IsCurrent(entry))
            {
                replaced = entry.Watch;
                entry.Watch = opened;
            }
            else
            {
                // Removed, replaced or disposed while it opened.
                replaced = opened;
            }
        }

        replaced?.Dispose();
    }

    // Any thread. Records the change and posts it, unless a post for the key is already waiting.
    // Nothing may escape: an exception on a watch's thread would end the process (R134).
    private void OnChanged(Entry entry)
    {
        try
        {
            lock (_gate)
            {
                if (entry.Pending || !IsCurrent(entry))
                {
                    return;
                }

                entry.Pending = true;
            }

            _dispatcher.Post(() => Deliver(entry));
        }
        catch (Exception)
        {
            // The dispatcher is shutting down with the window; the change no longer matters.
        }
    }

    // UI thread. Opens the key's watch again, then tells the tab.
    private void Deliver(Entry entry)
    {
        lock (_gate)
        {
            entry.Pending = false;
            if (!IsCurrent(entry))
            {
                return;
            }

            StartOpen(entry);
        }

        KeyChanged?.Invoke(entry.Key);
    }

    // Whether the entry is still in the set. Call it holding the lock.
    private bool IsCurrent(Entry entry) =>
        !_disposed && _entries.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry);

    // One watched key. Its fields are guarded by the coordinator's lock.
    private sealed class Entry(RegistryPath key, RegistryBitness bitness)
    {
        public RegistryPath Key { get; } = key;

        public RegistryBitness Bitness { get; } = bitness;

        public IDisposable? Watch { get; set; }

        public bool Pending { get; set; }
    }
}
