using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace HiveMind.Benchmarks;

/// <summary>What one walk of a registry tree found.</summary>
/// <param name="Keys">The keys below the roots that the walk opened and read. The roots aren't counted.</param>
/// <param name="Values">The values the walk listed, in the roots and in every key it opened.</param>
/// <param name="Inaccessible">
/// The keys whose contents the walk couldn't read in full: keys it listed but couldn't open (access
/// denied, or deleted since the listing), and keys whose listing failed part way. Keys that never
/// opened aren't in <see cref="Keys"/>.
/// </param>
/// <param name="Elapsed">How long the walk took.</param>
/// <param name="FirstMatch">
/// The time from the start of the walk to the first key name, value name or <c>REG_SZ</c> data that
/// contained the match token; null if there was no token or nothing matched.
/// </param>
/// <param name="PeakOpenKeys">The most keys the walk had open at once, not counting the roots.</param>
public sealed record WalkResult(long Keys, long Values, long Inaccessible, TimeSpan Elapsed, TimeSpan? FirstMatch, long PeakOpenKeys);

/// <summary>
/// Walks a registry tree depth first with <c>RegEnumKeyExW</c> and <c>RegEnumValueW</c>, and only
/// reads. Every subkey is opened with <c>KEY_QUERY_VALUE | KEY_ENUMERATE_SUB_KEYS</c> and
/// <c>REG_OPTION_OPEN_LINK</c>, so a symbolic link counts as one key with one value and is never
/// followed. No failure on a single key throws: the registry can change while the walk runs.
/// </summary>
/// <remarks>
/// The keys a walk opens are raw handles that the walk itself closes, so a handle it failed to close
/// stays open and the self-check's handle count sees it; no finalizer tidies up after the walk.
/// </remarks>
public static class Win32RegistryWalker
{
    private const uint OpenLink = (uint)REG_OPEN_CREATE_OPTIONS.REG_OPTION_OPEN_LINK;

    // Least privilege: list values and subkeys, nothing else. KEY_READ would add READ_CONTROL and KEY_NOTIFY.
    private const REG_SAM_FLAGS ReadAccess = REG_SAM_FLAGS.KEY_QUERY_VALUE | REG_SAM_FLAGS.KEY_ENUMERATE_SUB_KEYS;

    // The documented limits, in characters, plus the terminating null.
    private const int MaxKeyNameBuffer = 255 + 1;
    private const int MaxValueNameBuffer = 16_383 + 1;

    private const int InitialValueNameBuffer = 256;
    private const int InitialDataBuffer = 1024;

    // ERROR_MORE_DATA retries for one index. Another process can keep growing a value, so this ends the loop.
    private const int MaxAttempts = 8;

    /// <summary>
    /// Walks every key and value below <paramref name="root"/> on the calling thread. The match is a
    /// case-insensitive ordinal search of key names, value names and <c>REG_SZ</c> data. With no
    /// <paramref name="matchToken"/>, the walk reads no value data at all.
    /// </summary>
    /// <param name="root">The key to walk. The walk never closes it.</param>
    /// <param name="matchToken">The text to search for, or null to only count.</param>
    /// <param name="cancellationToken">Checked between keys.</param>
    /// <returns>The counts, the time taken and the time to the first match.</returns>
    /// <exception cref="OperationCanceledException">The walk was cancelled. Every key it opened is closed.</exception>
    public static WalkResult Walk(SafeRegistryHandle root, string? matchToken, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(root);
        var held = false;
        try
        {
            // Keeps the root's handle valid for the walk, which uses it raw.
            root.DangerousAddRef(ref held);
            var start = Stopwatch.GetTimestamp();
            var open = new OpenKeyCounter();
            var walker = new Walker(matchToken, start, open, pool: null);
            walker.Run(new Frame(new HKEY(root.DangerousGetHandle()), owner: null), cancellationToken);
            return new WalkResult(walker.Keys, walker.Values, walker.Inaccessible, Stopwatch.GetElapsedTime(start), walker.FirstMatch, open.Peak);
        }
        finally
        {
            if (held)
            {
                root.DangerousRelease();
            }
        }
    }

    /// <summary>
    /// Walks every key and value below each of <paramref name="roots"/> with up to
    /// <paramref name="maxDegreeOfParallelism"/> workers, and adds up what they found. It counts
    /// exactly what <see cref="Walk"/> would count for each root, and matches the same way.
    /// </summary>
    /// <remarks>
    /// The roots go on a shared pile. Each worker takes a key from the pile and walks it depth first,
    /// as <see cref="Walk"/> does. While other workers are waiting, it hands them the next unvisited
    /// subkeys of the shallowest key on its stack, already opened, so a big subtree splits near its
    /// top instead of running on one thread. The pile only holds as many keys as there are waiting
    /// workers, so the keys open at once stay within one stack per worker plus one key per worker.
    /// The lock guards only the pile; no registry call runs under it.
    /// </remarks>
    /// <param name="roots">The keys to walk. The walk never closes them.</param>
    /// <param name="matchToken">The text to search for, or null to only count.</param>
    /// <param name="maxDegreeOfParallelism">The number of workers, one of them the calling thread.</param>
    /// <param name="cancellationToken">Checked between keys.</param>
    /// <returns>The totals. <see cref="WalkResult.FirstMatch"/> is timed from the start of this call.</returns>
    /// <exception cref="OperationCanceledException">
    /// The walk was cancelled before it finished. Every key it opened is closed.
    /// </exception>
    public static WalkResult WalkParallel(IReadOnlyList<SafeRegistryHandle> roots, string? matchToken, int maxDegreeOfParallelism, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDegreeOfParallelism, 1);
        foreach (var root in roots)
        {
            ArgumentNullException.ThrowIfNull(root, nameof(roots));
        }

        // Keeps each root's handle valid for the walk, which uses them raw.
        var raw = new HKEY[roots.Count];
        var held = 0;
        try
        {
            while (held < roots.Count)
            {
                var added = false;
                roots[held].DangerousAddRef(ref added);
                raw[held] = new HKEY(roots[held].DangerousGetHandle());
                held++;
            }

            return new WorkPool(matchToken, maxDegreeOfParallelism).Run(raw, cancellationToken);
        }
        finally
        {
            for (var i = 0; i < held; i++)
            {
                roots[i].DangerousRelease();
            }
        }
    }

    /// <summary>Lists the names of a key's subkeys.</summary>
    /// <exception cref="Win32Exception">The listing failed.</exception>
    internal static List<string> ReadSubKeyNames(SafeRegistryHandle key) => [.. EnumerateSubKeyNames(key)];

    /// <summary>
    /// Lists the names of a key's subkeys one at a time, as a tree view expanding the key would,
    /// so a caller can time the first names separately from the rest.
    /// </summary>
    /// <exception cref="Win32Exception">The listing failed.</exception>
    internal static IEnumerable<string> EnumerateSubKeyNames(SafeRegistryHandle key)
    {
        var buffer = new char[MaxKeyNameBuffer];
        for (uint index = 0; ; index++)
        {
            var length = (uint)buffer.Length;
            var status = PInvoke.RegEnumKeyEx(key, index, buffer, ref length, default);
            if (status == WIN32_ERROR.ERROR_NO_MORE_ITEMS)
            {
                yield break;
            }

            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                throw new Win32Exception((int)status, $"RegEnumKeyExW failed at index {index} ({status}).");
            }

            yield return new string(buffer, 0, (int)length);
        }
    }

    /// <summary>
    /// Opens a subkey for reading. A symbolic link opens as the link itself, never its target.
    /// </summary>
    /// <returns>The open key, or null if it wouldn't open for any reason.</returns>
    internal static SafeRegistryHandle? TryOpenSubKey(SafeRegistryHandle parent, string name)
    {
        var status = PInvoke.RegOpenKeyEx(parent, name, OpenLink, ReadAccess, out var key);
        if (status == WIN32_ERROR.ERROR_SUCCESS)
        {
            return key;
        }

        key.Dispose();
        return null;
    }

    /// <summary>
    /// The shared side of <see cref="WalkParallel"/>: the pile of keys waiting for a worker, and the
    /// bookkeeping that tells a worker when to hand work over and when the walk is over.
    /// </summary>
    private sealed class WorkPool(string? matchToken, int workers)
    {
        private readonly object _gate = new();
        private readonly Stack<Frame> _pile = new();
        private readonly OpenKeyCounter _open = new();

        // Guarded by _gate.
        private int _busy;
        private int _waiting;
        private bool _finished;
        private bool _aborted;
        private ExceptionDispatchInfo? _failure;

        // Waiting workers minus keys on the pile. Written under _gate, read without it on every key.
        private volatile int _demand;

        /// <summary>True while a worker is waiting with nothing on the pile for it.</summary>
        public bool WantsWork => _demand > 0;

        public WalkResult Run(HKEY[] roots, CancellationToken cancellationToken)
        {
            var start = Stopwatch.GetTimestamp();

            // Pushed in reverse, so the first root comes off the pile first.
            for (var i = roots.Length - 1; i >= 0; i--)
            {
                _pile.Push(new Frame(roots[i], owner: null));
            }

            var walkers = new Walker[workers];
            for (var i = 0; i < walkers.Length; i++)
            {
                walkers[i] = new Walker(matchToken, start, _open, this);
            }

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            using var wake = stop.Token.Register(WakeAll);
            var threads = new List<Thread>(workers - 1);
            try
            {
                for (var i = 1; i < walkers.Length; i++)
                {
                    var walker = walkers[i];
                    var thread = new Thread(() => Work(walker, stop)) { IsBackground = true, Name = "HiveMind walk worker" };
                    thread.Start();
                    threads.Add(thread);
                }

                Work(walkers[0], stop);
            }
            catch
            {
                // Only starting a thread can get here. Stop the ones already running.
                stop.Cancel();
                throw;
            }
            finally
            {
                foreach (var thread in threads)
                {
                    thread.Join();
                }

                // Keys handed over but never walked, after a cancellation or a failure.
                while (_pile.TryPop(out var frame))
                {
                    frame.Close();
                }
            }

            _failure?.Throw();
            if (_aborted || !_finished)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            var firstMatch = walkers.Select(w => w.FirstMatch).Where(m => m is not null).Min();
            return new WalkResult(
                walkers.Sum(w => w.Keys),
                walkers.Sum(w => w.Values),
                walkers.Sum(w => w.Inaccessible),
                Stopwatch.GetElapsedTime(start),
                firstMatch,
                _open.Peak);
        }

        /// <summary>Puts an opened key on the pile for a waiting worker.</summary>
        public void Give(Frame frame)
        {
            lock (_gate)
            {
                _pile.Push(frame);
                UpdateDemand();
                Monitor.Pulse(_gate);
            }
        }

        // Never throws: a failure is recorded and stops the other workers.
        private void Work(Walker walker, CancellationTokenSource stop)
        {
            try
            {
                while (TryTake(stop.Token, out var frame))
                {
                    try
                    {
                        walker.Run(frame, stop.Token);
                    }
                    finally
                    {
                        Release();
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                lock (_gate)
                {
                    _aborted = true;
                }
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _failure ??= ExceptionDispatchInfo.Capture(ex);
                    _aborted = true;
                }

                stop.Cancel();
            }
        }

        /// <summary>Waits for a key to walk.</summary>
        /// <returns>False once the walk is over or cancelled.</returns>
        private bool TryTake(CancellationToken cancellationToken, [NotNullWhen(true)] out Frame? frame)
        {
            lock (_gate)
            {
                while (!_finished && !cancellationToken.IsCancellationRequested)
                {
                    if (_pile.TryPop(out frame))
                    {
                        _busy++;
                        UpdateDemand();
                        return true;
                    }

                    if (_busy == 0)
                    {
                        // Nothing on the pile and nobody left to put anything there: the walk is done.
                        _finished = true;
                        Monitor.PulseAll(_gate);
                        break;
                    }

                    _waiting++;
                    UpdateDemand();
                    Monitor.Wait(_gate);
                    _waiting--;
                    UpdateDemand();
                }
            }

            frame = null;
            return false;
        }

        private void Release()
        {
            lock (_gate)
            {
                _busy--;
                if (_busy == 0 && _pile.Count == 0)
                {
                    _finished = true;
                    Monitor.PulseAll(_gate);
                }

                UpdateDemand();
            }
        }

        private void WakeAll()
        {
            lock (_gate)
            {
                Monitor.PulseAll(_gate);
            }
        }

        private void UpdateDemand() => _demand = _waiting - _pile.Count;
    }

    /// <summary>
    /// One worker's state. The buffers live on the heap and only grow, so deep trees cost no stack.
    /// With a <see cref="WorkPool"/>, the worker hands subkeys to it whenever another worker waits.
    /// </summary>
    private sealed unsafe class Walker(string? matchToken, long start, OpenKeyCounter open, WorkPool? pool)
    {
        private readonly string? _matchToken = matchToken;
        private readonly SearchValues<string>? _match = matchToken is null ? null : SearchValues.Create([matchToken], StringComparison.OrdinalIgnoreCase);
        private readonly List<Frame> _stack = [];
        private char[] _keyName = new char[MaxKeyNameBuffer];
        private char[] _valueName = new char[InitialValueNameBuffer];
        private byte[] _data = new byte[matchToken is null ? 0 : InitialDataBuffer];

        public long Keys { get; private set; }

        public long Values { get; private set; }

        public long Inaccessible { get; private set; }

        public TimeSpan? FirstMatch { get; private set; }

        /// <summary>Walks <paramref name="root"/> and everything below it, and closes it if it owns it.</summary>
        public void Run(Frame root, CancellationToken cancellationToken)
        {
            // An explicit stack instead of recursion: the registry nests up to 512 levels.
            try
            {
                Enter(root);
                while (_stack.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (pool is { WantsWork: true })
                    {
                        Share();
                    }

                    var frame = _stack[^1];
                    if (!Next(frame, out var child))
                    {
                        Leave();
                        continue;
                    }

                    if (child is not null)
                    {
                        Enter(child);
                    }
                }
            }
            finally
            {
                // On cancellation, close whatever is still open. A root the caller owns stays open.
                for (var i = _stack.Count - 1; i >= 0; i--)
                {
                    _stack[i].Close();
                }

                _stack.Clear();
            }
        }

        /// <summary>
        /// Hands opened subkeys to the pool while a worker waits, starting from the shallowest key
        /// on the stack: it heads the biggest part of the tree this worker hasn't reached.
        /// </summary>
        private void Share()
        {
            for (var i = 0; i < _stack.Count && pool!.WantsWork; i++)
            {
                var frame = _stack[i];
                while (pool.WantsWork && Next(frame, out var child))
                {
                    if (child is null)
                    {
                        continue;
                    }

                    try
                    {
                        pool.Give(child);
                    }
                    catch
                    {
                        child.Close();
                        throw;
                    }
                }
            }
        }

        // Pushes the key first, so it's closed even if reading its values goes wrong.
        private void Enter(Frame frame)
        {
            _stack.Add(frame);
            if (!QueryKey(frame.Handle, out var subKeys, out var values))
            {
                // Unknown counts: list both, exactly as if the key had some of each.
                frame.Incomplete |= !ReadValues(frame.Handle);
                return;
            }

            // A listing that would only return ERROR_NO_MORE_ITEMS is skipped; nothing is left uncounted.
            if (values > 0)
            {
                frame.Incomplete |= !ReadValues(frame.Handle);
            }

            frame.Listed = subKeys == 0;
        }

        private void Leave()
        {
            var frame = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            if (frame.Incomplete)
            {
                Inaccessible++;
            }

            frame.Close();
        }

        /// <summary>
        /// Lists the next subkey of <paramref name="frame"/>, checks its name for a match and opens
        /// it. A subkey that won't open is counted as inaccessible and comes back as a null child.
        /// </summary>
        /// <returns>False once the key has no more subkeys, or its listing failed.</returns>
        private bool Next(Frame frame, out Frame? child)
        {
            child = null;
            if (frame.Listed)
            {
                return false;
            }

            var status = EnumKey(frame.Handle, frame.NextSubKey, out var nameLength);
            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                // ERROR_NO_MORE_ITEMS is the normal end. Anything else (ERROR_KEY_DELETED, say) ends it early.
                frame.Incomplete |= status != WIN32_ERROR.ERROR_NO_MORE_ITEMS;
                frame.Listed = true;
                return false;
            }

            frame.NextSubKey++;
            CheckMatch(_keyName.AsSpan(0, nameLength));

            // Access denied, or deleted since the listing (ERROR_FILE_NOT_FOUND): counted, not followed.
            if (!OpenSubKey(frame.Handle, nameLength, out var key))
            {
                Inaccessible++;
                return true;
            }

            Keys++;
            open.Opened();
            child = new Frame(key, open);
            return true;
        }

        /// <summary>
        /// Opens the subkey whose name <see cref="EnumKey"/> just put in the name buffer, straight
        /// from the buffer: no string is made for it. A symbolic link opens as the link itself.
        /// </summary>
        private bool OpenSubKey(HKEY parent, int nameLength, out HKEY key)
        {
            // A successful listing leaves room for the null and writes one; this makes sure of it.
            _keyName[nameLength] = '\0';
            HKEY opened;
            WIN32_ERROR status;
            fixed (char* name = _keyName)
            {
                status = PInvoke.RegOpenKeyEx(parent, name, OpenLink, ReadAccess, &opened);
            }

            key = opened;
            return status == WIN32_ERROR.ERROR_SUCCESS;
        }

        /// <summary>
        /// Reads a key's subkey and value counts, and sizes the buffers from its longest names and
        /// data. The sizes are a first guess only: another process can lengthen a name or a value
        /// before the listing reaches it.
        /// </summary>
        /// <returns>False if the query failed; the counts are then unknown.</returns>
        private bool QueryKey(HKEY key, out uint subKeys, out uint values)
        {
            uint keyCount, maxSubKeyName, valueCount, maxValueName, maxData;
            var status = PInvoke.RegQueryInfoKey(key, default, null, null, &keyCount, &maxSubKeyName, null, &valueCount, &maxValueName, &maxData, null, null);
            subKeys = keyCount;
            values = valueCount;
            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                return false;
            }

            Grow(ref _keyName, maxSubKeyName + 1L, MaxKeyNameBuffer);
            Grow(ref _valueName, maxValueName + 1L, MaxValueNameBuffer);
            if (_matchToken is not null)
            {
                Grow(ref _data, maxData, Array.MaxLength);
            }

            return true;
        }

        /// <returns>False if the listing stopped early on an error.</returns>
        private bool ReadValues(HKEY key)
        {
            for (uint index = 0; ; index++)
            {
                var status = EnumValue(key, index, out var nameLength, out var type, out var dataLength);
                if (status == WIN32_ERROR.ERROR_NO_MORE_ITEMS)
                {
                    return true;
                }

                if (status != WIN32_ERROR.ERROR_SUCCESS)
                {
                    return false;
                }

                Values++;
                if (_matchToken is null)
                {
                    continue;
                }

                CheckMatch(_valueName.AsSpan(0, nameLength));
                if (type == (uint)REG_VALUE_TYPE.REG_SZ)
                {
                    // REG_SZ data may lack its terminating null or carry extra ones.
                    CheckMatch(MemoryMarshal.Cast<byte, char>(_data.AsSpan(0, dataLength & ~1)).TrimEnd('\0'));
                }
            }
        }

        private WIN32_ERROR EnumKey(HKEY key, uint index, out int nameLength)
        {
            for (var attempt = 1; ; attempt++)
            {
                var length = (uint)_keyName.Length;
                WIN32_ERROR status;
                fixed (char* name = _keyName)
                {
                    status = PInvoke.RegEnumKeyEx(key, index, name, &length, null, default, null, null);
                }

                if (status == WIN32_ERROR.ERROR_MORE_DATA && attempt < MaxAttempts && Grow(ref _keyName, _keyName.Length * 2L, MaxKeyNameBuffer))
                {
                    continue;
                }

                nameLength = (int)length;
                return status;
            }
        }

        private WIN32_ERROR EnumValue(HKEY key, uint index, out int nameLength, out uint type, out int dataLength)
        {
            for (var attempt = 1; ; attempt++)
            {
                var nameCapacity = (uint)_valueName.Length;
                var dataSize = 0u;
                var valueType = 0u;
                WIN32_ERROR status;
                fixed (char* name = _valueName)
                {
                    if (_matchToken is null)
                    {
                        // Counting only: null type and data pointers, so no value data is read.
                        status = PInvoke.RegEnumValue(key, index, name, &nameCapacity, null, null, null, null);
                    }
                    else
                    {
                        dataSize = (uint)_data.Length;
                        fixed (byte* data = _data)
                        {
                            status = PInvoke.RegEnumValue(key, index, name, &nameCapacity, null, &valueType, data, &dataSize);
                        }
                    }
                }

                type = valueType;

                if (status == WIN32_ERROR.ERROR_MORE_DATA && attempt < MaxAttempts)
                {
                    // The data size comes back exact; the name size doesn't, so the name buffer doubles.
                    var grown = (_matchToken is not null && dataSize > _data.Length)
                        ? Grow(ref _data, dataSize, Array.MaxLength)
                        : Grow(ref _valueName, _valueName.Length * 2L, MaxValueNameBuffer);
                    if (grown)
                    {
                        continue;
                    }
                }

                nameLength = (int)nameCapacity;
                dataLength = (int)Math.Min(dataSize, (uint)_data.Length);
                return status;
            }
        }

        private void CheckMatch(ReadOnlySpan<char> text)
        {
            if (_match is not null && text.ContainsAny(_match))
            {
                FirstMatch ??= Stopwatch.GetElapsedTime(start);
            }
        }

        /// <returns>False if the buffer is already at its limit or big enough.</returns>
        private static bool Grow<T>(ref T[] buffer, long wanted, int limit)
        {
            var size = (int)Math.Min(wanted, limit);
            if (size <= buffer.Length)
            {
                return false;
            }

            buffer = new T[size];
            return true;
        }
    }

    /// <summary>Counts the keys a walk has open, and the most it has had open at once.</summary>
    private sealed class OpenKeyCounter
    {
        private long _open;
        private long _peak;

        public long Peak => Interlocked.Read(ref _peak);

        public void Opened()
        {
            var now = Interlocked.Increment(ref _open);
            var peak = Interlocked.Read(ref _peak);
            while (now > peak)
            {
                var seen = Interlocked.CompareExchange(ref _peak, now, peak);
                if (seen == peak)
                {
                    return;
                }

                peak = seen;
            }
        }

        public void Closed() => Interlocked.Decrement(ref _open);
    }

    /// <summary>An open key on a walk's stack or pile, and how far its subkey listing has got.</summary>
    /// <param name="handle">The key.</param>
    /// <param name="owner">The walk's counter if the walk opened the key and must close it; null for a root.</param>
    private sealed class Frame(HKEY handle, OpenKeyCounter? owner)
    {
        public HKEY Handle { get; } = handle;

        public uint NextSubKey { get; set; }

        /// <summary>True once the subkey listing has ended, normally or not.</summary>
        public bool Listed { get; set; }

        /// <summary>True once a listing in this key has failed.</summary>
        public bool Incomplete { get; set; }

        public void Close()
        {
            if (owner is not null)
            {
                _ = PInvoke.RegCloseKey(Handle);
                owner.Closed();
            }
        }
    }
}
