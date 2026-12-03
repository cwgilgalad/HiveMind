using System.Diagnostics;
using HiveMind.Core.Registry;

namespace HiveMind.Testing.Registry;

/// <summary>
/// An in-memory <see cref="IRegistrySource"/> for tests. The five roots always exist; other keys are
/// added with <see cref="AddKey"/> or <see cref="SetValue"/>. Both views show the same keys. Every
/// <see cref="IRegistrySource"/> call records its path and managed thread ID before it can throw, so
/// a test can check which thread called and how often. Safe to call from several threads at once.
/// </summary>
public sealed class FakeRegistrySource : IRegistrySource
{
    private const int NotFoundError = 2;
    private const int AccessDeniedError = 5;

    // One fixed time for every key, so tests are deterministic.
    private static readonly DateTimeOffset _lastWriteTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyList<RootKey> _roots = Array.AsReadOnly(Enum.GetValues<RootKey>());

    private static readonly KeySecuritySummary _securitySummary = new(
        OwnerSid: "S-1-5-32-544",
        OwnerName: @"BUILTIN\Administrators",
        CurrentUserAccess: KeyAccess.ReadWrite,
        AceCount: 4,
        HasExplicitAces: false,
        InheritanceProtected: false,
        IntegrityLabel: null);

    private readonly Lock _gate = new();
    private readonly SortedDictionary<RegistryPath, FakeKey> _keys = new(PathComparer.Instance);
    private readonly List<(RegistryPath Path, int ThreadId)> _calls = [];
    private readonly List<Subscription> _watches = [];
    private TimeSpan _enumerateDelayPerKey;

    /// <summary>Creates a source that holds only the five empty roots.</summary>
    public FakeRegistrySource()
    {
        foreach (var root in _roots)
        {
            _keys.Add(RegistryPath.ForRoot(root), new FakeKey());
        }
    }

    /// <inheritdoc/>
    public string DisplayName => "Fake";

    /// <inheritdoc/>
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Read | SourceCapabilities.Watch | SourceCapabilities.LastWriteTime | SourceCapabilities.Security;

    /// <inheritdoc/>
    public IReadOnlyList<RootKey> Roots => _roots;

    /// <summary>
    /// How long <see cref="EnumerateSubKeys"/> waits after each key it yields. Delays under a
    /// millisecond take effect too. Zero by default.
    /// </summary>
    public TimeSpan EnumerateDelayPerKey
    {
        get
        {
            lock (_gate)
            {
                return _enumerateDelayPerKey;
            }
        }

        set
        {
            lock (_gate)
            {
                _enumerateDelayPerKey = value;
            }
        }
    }

    /// <summary>
    /// Adds a key, and any missing keys above it, as <c>RegCreateKeyEx</c> does. An existing key keeps
    /// its subkeys and values and takes the new flags and class name.
    /// </summary>
    public void AddKey(RegistryPath path, KeyAttributes flags = KeyAttributes.None, string? className = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            var key = EnsureKey(path);
            key.Flags = flags;
            key.ClassName = className;
        }
    }

    /// <summary>
    /// Sets a value, adding the key and any missing keys above it. A value whose name matches, ignoring
    /// case, is replaced in its place and keeps its name; a new value goes last.
    /// </summary>
    public void SetValue(RegistryPath path, string name, RegValueType type, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(data);
        lock (_gate)
        {
            var values = EnsureKey(path).Values;
            var index = values.FindIndex(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                values.Add(new FakeValue(name, type, [.. data]));
            }
            else
            {
                values[index] = new FakeValue(values[index].Name, type, [.. data]);
            }
        }
    }

    /// <summary>
    /// Denies the current user access to exactly this key, adding it if it is missing: every
    /// <see cref="IRegistrySource"/> call on it throws <see cref="RegistrySourceFailure.AccessDenied"/>
    /// (native error 5). Its parent still lists it and its subkeys stay readable.
    /// </summary>
    public void Deny(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            EnsureKey(path).Denied = true;
        }
    }

    /// <summary>
    /// Deletes a key with its values and everything below it; later calls on them throw
    /// <see cref="RegistrySourceFailure.NotFound"/> (native error 2). A missing key is ignored.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> is a root, and the roots always exist.</exception>
    public void Remove(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.IsRoot)
        {
            throw new ArgumentException("The roots always exist.", nameof(path));
        }

        lock (_gate)
        {
            if (!_keys.ContainsKey(path))
            {
                return;
            }

            foreach (var doomed in _keys.Keys.Where(k => k.IsSameOrDescendantOf(path)).ToList())
            {
                _keys.Remove(doomed);
            }

            _keys[path.Parent!].SubKeyNames.Remove(path.Leaf);
        }
    }

    /// <summary>
    /// Calls, on this thread, every callback that a live <see cref="Watch"/> registered for exactly
    /// this path.
    /// </summary>
    public void RaiseChanged(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        Action[] callbacks;
        lock (_gate)
        {
            callbacks = [.. _watches.Where(w => w.Path == path).Select(w => w.Changed)];
        }

        foreach (var callback in callbacks)
        {
            callback();
        }
    }

    /// <summary>How many <see cref="IRegistrySource"/> calls the thread with this managed thread ID made.</summary>
    public int CallsOnThread(int managedThreadId)
    {
        lock (_gate)
        {
            return _calls.Count(c => c.ThreadId == managedThreadId);
        }
    }

    /// <summary>
    /// How many <see cref="IRegistrySource"/> calls were made on <paramref name="path"/> or a key below
    /// it, including calls that threw.
    /// </summary>
    public int CallsFor(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return _calls.Count(c => c.Path.IsSameOrDescendantOf(path));
        }
    }

    /// <inheritdoc/>
    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            var key = Open(path);
            var maxDataLength = key.Values.Count == 0 ? 0 : key.Values.Max(v => v.Data.Length);
            return new KeyDetails(path, key.ClassName, key.SubKeyNames.Count, key.Values.Count,
                _lastWriteTime, maxDataLength, key.Flags, LinkTarget: null);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Enumerate(path, cancellationToken);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ValueEntry> ReadValues(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            var key = Open(path);
            cancellationToken.ThrowIfCancellationRequested();
            return
            [
                .. key.Values.Select(v => new ValueEntry(
                    v.Name, v.Type, v.Data.Length, v.Data.AsMemory(0, Math.Min(v.Data.Length, ValueEntry.PreviewLimit)))),
            ];
        }
    }

    /// <inheritdoc/>
    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(valueName);
        lock (_gate)
        {
            var key = Open(path);
            var value = key.Values.Find(v => string.Equals(v.Name, valueName, StringComparison.OrdinalIgnoreCase))
                ?? throw new RegistrySourceException(path, RegistrySourceFailure.NotFound, NotFoundError,
                    $"{path} has no value named \"{valueName}\".");
            return [.. value.Data];
        }
    }

    /// <inheritdoc/>
    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            Open(path);
            return _securitySummary;
        }
    }

    /// <inheritdoc/>
    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(changed);
        lock (_gate)
        {
            Open(path);
            var subscription = new Subscription(this, path, changed);
            _watches.Add(subscription);
            return subscription;
        }
    }

    // The open happens at the first MoveNext: that is where the call is recorded and the key list is
    // copied. The wait after each key happens outside the lock.
    private IEnumerable<KeyEntry> Enumerate(RegistryPath path, CancellationToken cancellationToken)
    {
        string[] names;
        TimeSpan delay;
        lock (_gate)
        {
            names = [.. Open(path).SubKeyNames];
            delay = _enumerateDelayPerKey;
        }

        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return new KeyEntry(name, _lastWriteTime);
            Wait(delay);
        }
    }

    // Records the call, then finds the key. Call it holding the lock.
    private FakeKey Open(RegistryPath path)
    {
        _calls.Add((path, Environment.CurrentManagedThreadId));
        if (!_keys.TryGetValue(path, out var key))
        {
            throw new RegistrySourceException(path, RegistrySourceFailure.NotFound, NotFoundError,
                $"{path} was not found.");
        }

        if (key.Denied)
        {
            throw new RegistrySourceException(path, RegistrySourceFailure.AccessDenied, AccessDeniedError,
                $"Access to {path} is denied.");
        }

        return key;
    }

    // Finds the key, adding it and any missing keys above it. Call it holding the lock.
    private FakeKey EnsureKey(RegistryPath path)
    {
        if (_keys.TryGetValue(path, out var key))
        {
            return key;
        }

        EnsureKey(path.Parent!).SubKeyNames.Add(path.Leaf);
        key = new FakeKey();
        _keys.Add(path, key);
        return key;
    }

    // Thread.Sleep rounds a delay under a millisecond down to nothing, so the rest is spun out.
    private static void Wait(TimeSpan delay)
    {
        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        var wholeMilliseconds = (int)delay.TotalMilliseconds;
        if (wholeMilliseconds > 0)
        {
            Thread.Sleep(wholeMilliseconds);
        }

        while (stopwatch.Elapsed < delay)
        {
            Thread.SpinWait(20);
        }
    }

    private void Unwatch(Subscription subscription)
    {
        lock (_gate)
        {
            _watches.Remove(subscription);
        }
    }

    private sealed class FakeKey
    {
        // Sorted as the key dictionary sorts siblings.
        public SortedSet<string> SubKeyNames { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<FakeValue> Values { get; } = [];

        public KeyAttributes Flags { get; set; }

        public string? ClassName { get; set; }

        public bool Denied { get; set; }
    }

    // Data is never changed after the value is set, so previews can share it.
    private sealed record FakeValue(string Name, RegValueType Type, byte[] Data);

    private sealed class Subscription(FakeRegistrySource owner, RegistryPath path, Action changed) : IDisposable
    {
        public RegistryPath Path { get; } = path;

        public Action Changed { get; } = changed;

        public void Dispose() => owner.Unwatch(this);
    }

    // Root first, then the names one by one ignoring case, so a parent sorts before its children.
    private sealed class PathComparer : IComparer<RegistryPath>
    {
        public static readonly PathComparer Instance = new();

        public int Compare(RegistryPath? x, RegistryPath? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null)
            {
                return -1;
            }

            if (y is null)
            {
                return 1;
            }

            var byRoot = ((int)x.Root).CompareTo((int)y.Root);
            if (byRoot != 0)
            {
                return byRoot;
            }

            var common = Math.Min(x.Depth, y.Depth);
            for (var i = 0; i < common; i++)
            {
                var byName = StringComparer.OrdinalIgnoreCase.Compare(x.Segments[i], y.Segments[i]);
                if (byName != 0)
                {
                    return byName;
                }
            }

            return x.Depth.CompareTo(y.Depth);
        }
    }
}
