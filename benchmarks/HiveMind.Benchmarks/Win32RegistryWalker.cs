using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;

namespace HiveMind.Benchmarks;

/// <summary>What one walk of a registry tree found.</summary>
/// <param name="Keys">The keys below the root that the walk opened and read. The root isn't counted.</param>
/// <param name="Values">The values the walk listed, in the root and in every key it opened.</param>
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
public sealed record WalkResult(long Keys, long Values, long Inaccessible, TimeSpan Elapsed, TimeSpan? FirstMatch);

/// <summary>
/// Walks a registry tree depth first with <c>RegEnumKeyExW</c> and <c>RegEnumValueW</c>, and only
/// reads. Every subkey is opened with <c>KEY_READ</c> and <c>REG_OPTION_OPEN_LINK</c>, so a symbolic
/// link counts as one key with one value and is never followed. No failure on a single key throws:
/// the registry can change while the walk runs.
/// </summary>
public static class Win32RegistryWalker
{
    private const uint OpenLink = (uint)REG_OPEN_CREATE_OPTIONS.REG_OPTION_OPEN_LINK;

    // The documented limits, in characters, plus the terminating null.
    private const int MaxKeyNameBuffer = 255 + 1;
    private const int MaxValueNameBuffer = 16_383 + 1;

    private const int InitialValueNameBuffer = 256;
    private const int InitialDataBuffer = 1024;

    // ERROR_MORE_DATA retries for one index. Another process can keep growing a value, so this ends the loop.
    private const int MaxAttempts = 8;

    /// <summary>
    /// Walks every key and value below <paramref name="root"/>. The match is a case-insensitive
    /// ordinal search of key names, value names and <c>REG_SZ</c> data. With no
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
        return new Walker(matchToken).Run(root, cancellationToken);
    }

    /// <summary>Lists the names of a key's subkeys.</summary>
    /// <exception cref="Win32Exception">The listing failed.</exception>
    internal static List<string> ReadSubKeyNames(SafeRegistryHandle key)
    {
        var names = new List<string>();
        Span<char> buffer = stackalloc char[MaxKeyNameBuffer];
        for (uint index = 0; ; index++)
        {
            var length = (uint)buffer.Length;
            var status = PInvoke.RegEnumKeyEx(key, index, buffer, ref length, default);
            if (status == WIN32_ERROR.ERROR_NO_MORE_ITEMS)
            {
                return names;
            }

            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                throw new Win32Exception((int)status, $"RegEnumKeyExW failed at index {index} ({status}).");
            }

            names.Add(new string(buffer[..(int)length]));
        }
    }

    /// <summary>
    /// Opens a subkey for reading. A symbolic link opens as the link itself, never its target.
    /// </summary>
    /// <returns>The open key, or null if it wouldn't open for any reason.</returns>
    internal static SafeRegistryHandle? TryOpenSubKey(SafeRegistryHandle parent, string name)
    {
        var status = PInvoke.RegOpenKeyEx(parent, name, OpenLink, REG_SAM_FLAGS.KEY_READ, out var key);
        if (status == WIN32_ERROR.ERROR_SUCCESS)
        {
            return key;
        }

        key.Dispose();
        return null;
    }

    /// <summary>One walk's state. The buffers live on the heap and only grow, so deep trees cost no stack.</summary>
    private sealed class Walker(string? matchToken)
    {
        private readonly string? _matchToken = matchToken;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private char[] _keyName = new char[MaxKeyNameBuffer];
        private char[] _valueName = new char[InitialValueNameBuffer];
        private byte[] _data = new byte[matchToken is null ? 0 : InitialDataBuffer];
        private long _keys;
        private long _values;
        private long _inaccessible;
        private TimeSpan? _firstMatch;

        public WalkResult Run(SafeRegistryHandle root, CancellationToken cancellationToken)
        {
            // An explicit stack instead of recursion: the registry nests up to 512 levels.
            var stack = new Stack<Frame>();
            try
            {
                Enter(stack, new Frame(root, owned: false));
                while (stack.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var frame = stack.Peek();
                    var status = EnumKey(frame.Handle, frame.NextSubKey, out var nameLength);
                    if (status != WIN32_ERROR.ERROR_SUCCESS)
                    {
                        // ERROR_NO_MORE_ITEMS is the normal end. Anything else (ERROR_KEY_DELETED, say) ends it early.
                        frame.Incomplete |= status != WIN32_ERROR.ERROR_NO_MORE_ITEMS;
                        Leave(stack);
                        continue;
                    }

                    frame.NextSubKey++;
                    var name = _keyName.AsSpan(0, nameLength);
                    CheckMatch(name);

                    // Access denied, or deleted since the listing (ERROR_FILE_NOT_FOUND): counted, not followed.
                    if (TryOpenSubKey(frame.Handle, new string(name)) is not { } child)
                    {
                        _inaccessible++;
                        continue;
                    }

                    _keys++;
                    Enter(stack, new Frame(child, owned: true));
                }
            }
            finally
            {
                // On cancellation, close whatever is still open. The root is never closed here.
                while (stack.Count > 0)
                {
                    stack.Pop().Close();
                }
            }

            return new WalkResult(_keys, _values, _inaccessible, _stopwatch.Elapsed, _firstMatch);
        }

        // Pushes the key first, so it's closed even if reading its values goes wrong.
        private void Enter(Stack<Frame> stack, Frame frame)
        {
            stack.Push(frame);
            SizeBuffers(frame.Handle);
            frame.Incomplete |= !ReadValues(frame.Handle);
        }

        private void Leave(Stack<Frame> stack)
        {
            var frame = stack.Pop();
            if (frame.Incomplete)
            {
                _inaccessible++;
            }

            frame.Close();
        }

        // A first guess only: another process can lengthen a name or a value before the listing reaches it.
        private void SizeBuffers(SafeRegistryHandle key)
        {
            uint classLength = 0;
            var status = PInvoke.RegQueryInfoKey(key, default, ref classLength, out _, out var maxSubKeyName, out _, out _, out var maxValueName, out var maxData, out _, out _);
            if (status != WIN32_ERROR.ERROR_SUCCESS)
            {
                return;
            }

            Grow(ref _keyName, maxSubKeyName + 1L, MaxKeyNameBuffer);
            Grow(ref _valueName, maxValueName + 1L, MaxValueNameBuffer);
            if (_matchToken is not null)
            {
                Grow(ref _data, maxData, Array.MaxLength);
            }
        }

        /// <returns>False if the listing stopped early on an error.</returns>
        private bool ReadValues(SafeRegistryHandle key)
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

                _values++;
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

        private WIN32_ERROR EnumKey(SafeRegistryHandle key, uint index, out int nameLength)
        {
            for (var attempt = 1; ; attempt++)
            {
                var length = (uint)_keyName.Length;
                var status = PInvoke.RegEnumKeyEx(key, index, _keyName, ref length, default);
                if (status == WIN32_ERROR.ERROR_MORE_DATA && attempt < MaxAttempts && Grow(ref _keyName, _keyName.Length * 2L, MaxKeyNameBuffer))
                {
                    continue;
                }

                nameLength = (int)length;
                return status;
            }
        }

        private WIN32_ERROR EnumValue(SafeRegistryHandle key, uint index, out int nameLength, out uint type, out int dataLength)
        {
            for (var attempt = 1; ; attempt++)
            {
                var nameCapacity = (uint)_valueName.Length;
                var dataSize = 0u;
                type = 0;
                WIN32_ERROR status;
                if (_matchToken is null)
                {
                    // Counting only: null type and data pointers, so no value data is read.
                    status = PInvoke.RegEnumValue(key, index, _valueName, ref nameCapacity, default);
                }
                else
                {
                    dataSize = (uint)_data.Length;
                    status = PInvoke.RegEnumValue(key, index, _valueName, ref nameCapacity, out type, _data, ref dataSize);
                }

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
            if (_matchToken is not null && text.Contains(_matchToken, StringComparison.OrdinalIgnoreCase))
            {
                _firstMatch ??= _stopwatch.Elapsed;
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

    /// <summary>An open key on the walk's stack and how far its subkey listing has got.</summary>
    private sealed class Frame(SafeRegistryHandle handle, bool owned)
    {
        public SafeRegistryHandle Handle { get; } = handle;

        public uint NextSubKey { get; set; }

        /// <summary>True once a listing in this key has failed.</summary>
        public bool Incomplete { get; set; }

        public void Close()
        {
            if (owned)
            {
                Handle.Dispose();
            }
        }
    }
}
