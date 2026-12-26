using System.Diagnostics;
using HiveMind.Core.Registry;

namespace HiveMind.Testing.Registry;

/// <summary>
/// An in-memory <see cref="IRegistrySource"/> for tests. The five roots always exist; other keys are
/// added with <see cref="AddKey"/> or <see cref="SetValue"/>, and symbolic links with
/// <see cref="AddLink"/>. Both views show the same keys. Every <see cref="IRegistrySource"/> call
/// records its path and managed thread ID before it can throw, so a test can check which thread
/// called and how often. <see cref="IRegistrySource.QueryKey"/> reports a key's kernel name as
/// <see cref="KeyDetails.NativePath"/>: <c>\REGISTRY\MACHINE\...</c> under HKLM,
/// <c>\REGISTRY\USER\...</c> under HKU, <c>\REGISTRY\USER\</c> plus <see cref="CurrentUserSid"/>
/// under HKCU, and null under HKCR and HKCC. Safe to call from several threads at once.
/// </summary>
public sealed class FakeRegistrySource : IRegistrySource
{
    /// <summary>The user SID the fake's HKCU stands for in a key's kernel name.</summary>
    public const string CurrentUserSid = "S-1-5-21-1000-1000-1000-1001";

    private const int NotFoundError = 2;
    private const int AccessDeniedError = 5;

    // ERROR_CANT_RESOLVE_FILENAME: what a path that runs through too many links fails with.
    private const int LinkLoopError = 1921;

    // The most links one path may run through before a call on it fails (R151).
    private const int MaxLinkHops = 32;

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
    private readonly List<Call> _calls = [];
    private readonly List<Subscription> _watches = [];
    private readonly List<(RegistryPath Path, TaskCompletionSource Opened)> _watchWaiters = [];
    private readonly Dictionary<RegistryPath, KeySecuritySummary> _security = [];
    private TimeSpan _enumerateDelayPerKey;

    // Set by the first AddLink, so a source without links never resolves a path.
    private bool _hasLinks;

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
    /// its subkeys and values and takes the new flags and class name. Like every setup member, it
    /// follows links in the names above the last one; the last name is the key itself.
    /// </summary>
    public void AddKey(RegistryPath path, KeyAttributes flags = KeyAttributes.None, string? className = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            var key = EnsureKey(ResolveForSetup(path));
            key.Flags = flags;
            key.ClassName = className;
        }
    }

    /// <summary>
    /// Adds a symbolic link at <paramref name="path"/>, and any missing keys above it, that leads to
    /// <paramref name="target"/>, which need not exist (R151). Its parent lists it like any subkey.
    /// Every <see cref="IRegistrySource"/> call resolves links in its path left to right, putting the
    /// target in place of the link's part of the path, and fails with
    /// <see cref="RegistrySourceFailure.Unavailable"/> past 32 links. <see cref="IRegistrySource.QueryKey"/>
    /// on the link itself gives the target's details with <see cref="KeyAttributes.SymbolicLink"/>
    /// added, or the link key's own when the target is missing, denied or in SAM or SECURITY, which it
    /// never resolves, as <c>LiveSource</c> doesn't.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="path"/> is a root.</exception>
    public void AddLink(RegistryPath path, RegistryPath target)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(target);
        if (path.IsRoot)
        {
            throw new ArgumentException("A root can't be a link.", nameof(path));
        }

        lock (_gate)
        {
            EnsureKey(ResolveForSetup(path)).LinkTarget = target;
            _hasLinks = true;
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
            var values = EnsureKey(ResolveForSetup(path)).Values;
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
            EnsureKey(ResolveForSetup(path)).Denied = true;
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
            var resolved = ResolveForSetup(path);
            if (!_keys.ContainsKey(resolved))
            {
                return;
            }

            foreach (var doomed in _keys.Keys.Where(k => k.IsSameOrDescendantOf(resolved)).ToList())
            {
                _keys.Remove(doomed);
            }

            _keys[resolved.Parent!].SubKeyNames.Remove(resolved.Leaf);
        }
    }

    /// <summary>
    /// Makes <see cref="GetSecuritySummary"/> return this summary for exactly this path. Other keys
    /// keep the fixed summary: owned by <c>BUILTIN\Administrators</c>, read and write access, every
    /// entry inherited.
    /// </summary>
    public void SetSecurity(RegistryPath path, KeySecuritySummary summary)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(summary);
        lock (_gate)
        {
            _security[path] = summary;
        }
    }

    /// <summary>How many <see cref="Watch"/> subscriptions for exactly this path are not yet disposed.</summary>
    public int WatchesOn(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return _watches.Count(w => w.Path == path);
        }
    }

    /// <summary>
    /// Completes at once when a live <see cref="Watch"/> is on exactly this path, otherwise when one
    /// opens there.
    /// </summary>
    public Task WhenWatchedAsync(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            if (_watches.Any(w => w.Path == path))
            {
                return Task.CompletedTask;
            }

            var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _watchWaiters.Add((path, opened));
            return opened.Task;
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
    /// it, including calls that threw. A call through a symbolic link counts for the path it was
    /// made on and for the key the link led it to.
    /// </summary>
    public int CallsFor(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return _calls.Count(c => c.Path.IsSameOrDescendantOf(path) || (c.Resolved?.IsSameOrDescendantOf(path) ?? false));
        }
    }

    /// <inheritdoc/>
    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            // The key itself, not what it links to, as REG_OPTION_OPEN_LINK opens it.
            var call = Record(path);
            var key = Find(path, call, followLast: false, out var resolved);
            if (key.LinkTarget is not { } target)
            {
                return Describe(path, key, key.Flags, linkTarget: null, NativeOf(resolved));
            }

            // As LiveSource, a target in SAM or SECURITY is never resolved, and one that is missing,
            // denied or unreachable leaves the link describing itself.
            var linkTarget = NativeOf(target) ?? target.ToString();
            if (!ProtectedHives.IsProtected(target)
                && TryResolve(target, followLast: true, out var followed)
                && _keys.TryGetValue(followed, out var targetKey)
                && !targetKey.Denied)
            {
                _calls[call] = _calls[call] with { Resolved = followed };
                return Describe(path, targetKey, targetKey.Flags | KeyAttributes.SymbolicLink, linkTarget, NativeOf(followed));
            }

            return Describe(path, key, key.Flags | KeyAttributes.SymbolicLink, linkTarget, NativeOf(resolved));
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
            return _security.TryGetValue(path, out var summary) ? summary : _securitySummary;
        }
    }

    /// <inheritdoc/>
    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(changed);
        Subscription subscription;
        TaskCompletionSource[] waiters;
        lock (_gate)
        {
            Open(path);
            subscription = new Subscription(this, path, changed);
            _watches.Add(subscription);
            waiters = [.. _watchWaiters.Where(w => w.Path == path).Select(w => w.Opened)];
            _watchWaiters.RemoveAll(w => w.Path == path);
        }

        foreach (var waiter in waiters)
        {
            waiter.TrySetResult();
        }

        return subscription;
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

    // Records the call, then finds the key, following every link in the path. Call it holding the
    // lock.
    private FakeKey Open(RegistryPath path) => Find(path, Record(path), followLast: true, out _);

    // Records a call before anything can throw and returns its index. Call it holding the lock.
    private int Record(RegistryPath path)
    {
        _calls.Add(new Call(path, null, Environment.CurrentManagedThreadId));
        return _calls.Count - 1;
    }

    // Resolves the path's links, notes where the call landed, then finds the key. Errors name the path
    // the caller gave. Call it holding the lock.
    private FakeKey Find(RegistryPath path, int call, bool followLast, out RegistryPath resolved)
    {
        if (!TryResolve(path, followLast, out resolved))
        {
            throw new RegistrySourceException(path, RegistrySourceFailure.Unavailable, LinkLoopError,
                $"{path} runs through more than {MaxLinkHops} symbolic links.");
        }

        _calls[call] = _calls[call] with { Resolved = resolved };
        if (!_keys.TryGetValue(resolved, out var key))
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

    // Puts each link's target in place of its part of the path, left to right, starting over after
    // each one. The last name is followed only when followLast is set. False past MaxLinkHops links.
    // Call it holding the lock.
    private bool TryResolve(RegistryPath path, bool followLast, out RegistryPath resolved)
    {
        resolved = path;
        if (!_hasLinks)
        {
            return true;
        }

        var hops = 0;
        var restart = true;
        while (restart)
        {
            restart = false;
            var names = resolved.Segments;
            var limit = followLast ? names.Count : names.Count - 1;
            var prefix = RegistryPath.ForRoot(resolved.Root);
            for (var i = 0; i < limit; i++)
            {
                prefix = prefix.Child(names[i]);
                if (_keys.TryGetValue(prefix, out var key) && key.LinkTarget is { } target)
                {
                    if (++hops > MaxLinkHops)
                    {
                        return false;
                    }

                    resolved = RegistryPath.Create(target.Root, target.Segments.Concat(names.Skip(i + 1)));
                    restart = true;
                    break;
                }
            }
        }

        return true;
    }

    // Setup members follow links in the names above the last one, so a link key itself can be set
    // up. Call it holding the lock.
    private RegistryPath ResolveForSetup(RegistryPath path) =>
        TryResolve(path, followLast: false, out var resolved)
            ? resolved
            : throw new ArgumentException($"{path} runs through more than {MaxLinkHops} symbolic links.", nameof(path));

    // A key's kernel name, or null under HKCR and HKCC, which have none of their own.
    private static string? NativeOf(RegistryPath path)
    {
        var prefix = path.Root switch
        {
            RootKey.LocalMachine => @"\REGISTRY\MACHINE",
            RootKey.Users => @"\REGISTRY\USER",
            RootKey.CurrentUser => @"\REGISTRY\USER\" + CurrentUserSid,
            _ => null,
        };
        return prefix is null || path.IsRoot ? prefix : prefix + @"\" + string.Join(@"\", path.Segments);
    }

    private static KeyDetails Describe(
        RegistryPath path, FakeKey key, KeyAttributes flags, string? linkTarget, string? nativePath)
    {
        var maxDataLength = key.Values.Count == 0 ? 0 : key.Values.Max(v => v.Data.Length);
        return new KeyDetails(path, key.ClassName, key.SubKeyNames.Count, key.Values.Count,
            _lastWriteTime, maxDataLength, flags, linkTarget, nativePath);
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

        // Where a symbolic link leads, or null for a plain key.
        public RegistryPath? LinkTarget { get; set; }
    }

    // Data is never changed after the value is set, so previews can share it.
    private sealed record FakeValue(string Name, RegValueType Type, byte[] Data);

    // One IRegistrySource call: the path it was made on, the key its links led it to once resolved,
    // and the managed thread that made it.
    private readonly record struct Call(RegistryPath Path, RegistryPath? Resolved, int ThreadId);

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
