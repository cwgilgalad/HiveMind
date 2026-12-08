using System.Runtime.InteropServices;
using HiveMind.Core.Registry;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;
using FileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace HiveMind.Interop.Registry;

/// <summary>
/// The registry of this PC, read through the native APIs (spec section 7.3). Every key opens with
/// <c>KEY_READ</c> plus the tab's WOW64 view, and nothing here writes. Names that hold NULs open with
/// <c>NtOpenKeyEx</c>; under HKCR every read goes through the Win32 functions on the merged handle
/// (R130). SAM and SECURITY are refused before any native call (spec 8.4).
/// </summary>
public sealed class LiveSource : IRegistrySource
{
    private const uint View64 = 0x0100;
    private const uint View32 = 0x0200;

    // REG_OPTION_OPEN_LINK: open a symbolic link key itself rather than its target.
    private const uint OpenLinkOption = 0x8;

    // RegOpenKeyEx opens at most 32 names in one call, and in the 32-bit view it refuses a path past
    // about 1,000 characters, so a longer path opens in parts, each relative to the last.
    private const int MaxNamesPerOpen = 32;
    private const int MaxCharsPerOpen = 32_767;
    private const int MaxCharsPerBits32Open = 512;

    private const int ErrorFileNotFound = 2;
    private const int ErrorPathNotFound = 3;
    private const int ErrorAccessDenied = 5;
    private const int ErrorMoreData = 234;
    private const int ErrorNoMoreItems = 259;
    private const int ErrorKeyDeleted = 1018;

    private const string LinkValueName = "SymbolicLinkValue";
    private const string ProtectedMessage = "SAM and SECURITY are locked: HiveMind never opens them.";

    // The largest FILETIME a DateTime can hold.
    private const long MaxFileTime = 0x24C8_5A5E_D1C0_3FFF;

    // KEY_FULL_INFORMATION and KEY_BASIC_INFORMATION field offsets.
    private const int FullClassOffset = 12;
    private const int FullClassLength = 16;
    private const int FullSubKeys = 20;
    private const int FullValues = 32;
    private const int FullMaxValueDataLength = 40;
    private const int BasicNameLength = 12;
    private const int BasicName = 16;

    // KEY_VALUE_BASIC_INFORMATION and KEY_VALUE_PARTIAL_INFORMATION field offsets.
    private const int ValueBasicNameLength = 8;
    private const int ValueBasicName = 12;
    private const int PartialType = 4;
    private const int PartialDataLength = 8;

    private const uint RegFlagVolatile = 0x1;
    private const uint RegFlagLink = 0x2;
    private const int VirtualizationBits = 0x1F;
    private const int VirtualizationShift = 3;

    private readonly Dictionary<RootKey, SafeRegistryHandle> _roots;
    private readonly Lazy<HashSet<string>>? _hiveList;

    private LiveSource(string displayName, Dictionary<RootKey, SafeRegistryHandle> roots, bool readsHiveList)
    {
        DisplayName = displayName;
        _roots = roots;
        Roots = [.. roots.Keys.Order()];
        _hiveList = readsHiveList ? new Lazy<HashSet<string>>(ReadHiveList) : null;
    }

    /// <inheritdoc/>
    public string DisplayName { get; }

    /// <inheritdoc/>
    public SourceCapabilities Capabilities =>
        SourceCapabilities.Read | SourceCapabilities.Watch | SourceCapabilities.LastWriteTime
        | SourceCapabilities.Security;

    /// <inheritdoc/>
    public IReadOnlyList<RootKey> Roots { get; }

    /// <summary>The live registry: the five predefined root keys of this PC.</summary>
    /// <returns>A source named "This PC".</returns>
    public static LiveSource Create() => new(
        "This PC",
        new Dictionary<RootKey, SafeRegistryHandle>
        {
            [RootKey.ClassesRoot] = Predefined(HKEY.HKEY_CLASSES_ROOT),
            [RootKey.CurrentUser] = Predefined(HKEY.HKEY_CURRENT_USER),
            [RootKey.LocalMachine] = Predefined(HKEY.HKEY_LOCAL_MACHINE),
            [RootKey.Users] = Predefined(HKEY.HKEY_USERS),
            [RootKey.CurrentConfig] = Predefined(HKEY.HKEY_CURRENT_CONFIG),
        },
        readsHiveList: true);

    /// <summary>
    /// A source over open keys that stand in for root keys, such as throwaway app hives in tests. It
    /// never reads the live hive list, so its keys never carry <see cref="KeyAttributes.HiveRoot"/>.
    /// </summary>
    /// <param name="roots">The handle for each root. The caller keeps them open and disposes them.</param>
    /// <param name="displayName">The source's name.</param>
    /// <returns>A source that offers only the given roots.</returns>
    public static LiveSource ForRoots(
        IReadOnlyDictionary<RootKey, SafeRegistryHandle> roots, string displayName = "Test hives")
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(displayName);
        return new LiveSource(displayName, new Dictionary<RootKey, SafeRegistryHandle>(roots), readsHiveList: false);
    }

    /// <summary>The access every key opens with: <c>KEY_READ</c> plus the view's WOW64 flag.</summary>
    /// <param name="bitness">The tab's view.</param>
    /// <returns><c>KEY_READ | KEY_WOW64_64KEY</c> or <c>KEY_READ | KEY_WOW64_32KEY</c>.</returns>
    public static uint AccessMask(RegistryBitness bitness) => bitness switch
    {
        RegistryBitness.Bits64 => NtRegistry.KeyRead | View64,
        RegistryBitness.Bits32 => NtRegistry.KeyRead | View32,
        _ => throw new ArgumentOutOfRangeException(nameof(bitness), bitness, "Unknown registry view."),
    };

    /// <inheritdoc/>
    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        Guard(path);
        using var link = Open(path, bitness, openLink: true);
        var flags = ReadFlags(link);
        if ((flags & KeyAttributes.SymbolicLink) == 0)
        {
            return Describe(path, link, flags, linkTarget: null);
        }

        var target = ReadLinkTarget(path, link);
        if (target is not null && ProtectedHives.IsProtectedNativePath(target))
        {
            // R151 and SEC-06: a link into SAM or SECURITY is described as itself and never
            // followed, so this call opens nothing in those hives.
            return Describe(path, link, flags, target);
        }

        SafeRegistryHandle followed;
        try
        {
            followed = Open(path, bitness, openLink: false);
        }
        catch (RegistrySourceException)
        {
            // A link whose target is gone: describe the link key itself.
            return Describe(path, link, flags, target);
        }

        using (followed)
        {
            return Describe(path, followed, flags, target);
        }
    }

    /// <inheritdoc/>
    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        Guard(path);
        _ = AccessMask(bitness);
        return IsMerged(path)
            ? EnumerateSubKeysWin32(path, bitness, cancellationToken)
            : EnumerateSubKeysNt(path, bitness, cancellationToken);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ValueEntry> ReadValues(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        Guard(path);
        cancellationToken.ThrowIfCancellationRequested();
        using var key = Open(path, bitness, openLink: false);
        return IsMerged(path)
            ? ReadValuesWin32(path, key, cancellationToken)
            : ReadValuesNt(path, key, cancellationToken);
    }

    /// <inheritdoc/>
    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness)
    {
        Guard(path);
        ArgumentNullException.ThrowIfNull(valueName);
        using var key = Open(path, bitness, openLink: false);
        return IsMerged(path) ? ReadDataWin32(path, key, valueName) : ReadDataNt(path, key, valueName);
    }

    /// <inheritdoc/>
    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness)
    {
        Guard(path);
        using var key = Open(path, bitness, openLink: false);
        return KeySecurityReader.Read(path, key);
    }

    /// <inheritdoc/>
    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed)
    {
        Guard(path);
        ArgumentNullException.ThrowIfNull(changed);
        var key = Open(path, bitness, openLink: false);
        try
        {
            return LiveWatch.Start(path, key, changed);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>Maps a Win32 error code to the exception every method throws.</summary>
    internal static RegistrySourceException Failure(RegistryPath path, int error, string what)
    {
        var failure = error switch
        {
            ErrorFileNotFound or ErrorPathNotFound or ErrorKeyDeleted => RegistrySourceFailure.NotFound,
            ErrorAccessDenied => RegistrySourceFailure.AccessDenied,
            _ => RegistrySourceFailure.Unavailable,
        };
        return new RegistrySourceException(path, failure, error, what + ": " + Marshal.GetPInvokeErrorMessage(error));
    }

    private static SafeRegistryHandle Predefined(HKEY root) => new((nint)root, ownsHandle: false);

    private static void Guard(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (ProtectedHives.IsProtected(path))
        {
            throw new RegistrySourceException(
                path, RegistrySourceFailure.AccessDenied, ErrorAccessDenied, ProtectedMessage);
        }
    }

    private static bool IsMerged(RegistryPath path) => path.Root == RootKey.ClassesRoot;

    private static DateTimeOffset? ToTime(long fileTime) =>
        fileTime is <= 0 or > MaxFileTime
            ? null
            : new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime), TimeSpan.Zero);

    private static DateTimeOffset? ToTime(FileTime fileTime) =>
        ToTime(((long)(uint)fileTime.dwHighDateTime << 32) | (uint)fileTime.dwLowDateTime);

    // A ULONG count or size can pass int.MaxValue; it must not wrap negative.
    private static int ToCount(uint value) => (int)Math.Min(value, int.MaxValue);

    private static int IndexOfNulName(IReadOnlyList<string> names)
    {
        for (var i = 0; i < names.Count; i++)
        {
            if (names[i].Contains('\0', StringComparison.Ordinal))
            {
                return i;
            }
        }

        return names.Count;
    }

    // The end of the run of names, from start, that one RegOpenKeyEx call may open.
    private static int ChunkEnd(IReadOnlyList<string> names, int start, int end, RegistryBitness bitness)
    {
        var limit = bitness == RegistryBitness.Bits32 ? MaxCharsPerBits32Open : MaxCharsPerOpen;
        var chars = names[start].Length;
        var next = start + 1;
        while (next < end && next - start < MaxNamesPerOpen && chars + 1 + names[next].Length <= limit)
        {
            chars += 1 + names[next].Length;
            next++;
        }

        return next;
    }

    private static SafeRegistryHandle OpenWin32(
        RegistryPath path, SafeRegistryHandle parent, string subKey, uint options, uint access)
    {
        var error = PInvoke.RegOpenKeyEx(parent, subKey, options, (REG_SAM_FLAGS)access, out var key);
        if (error != WIN32_ERROR.NO_ERROR)
        {
            key.Dispose();
            throw Failure(path, (int)error, "RegOpenKeyEx could not open the key");
        }

        return key;
    }

    // One name below an open key. A link whose path holds no NUL opens through RegOpenKeyEx, so the
    // view still applies to its name; every name from the first NUL-holding one opens with NtOpenKeyEx.
    private static SafeRegistryHandle OpenName(
        RegistryPath path, SafeRegistryHandle parent, string name, bool win32Link, bool asLink, uint access)
    {
        if (win32Link)
        {
            return OpenWin32(path, parent, name, OpenLinkOption, access);
        }

        return OpenNt(path, parent, name, asLink ? NtRegistry.ObjOpenLink : 0);
    }

    private static SafeRegistryHandle OpenNt(RegistryPath path, SafeRegistryHandle parent, string name, uint attributes)
    {
        var status = NtRegistry.OpenKey(parent, name, attributes, out var key);
        if (status != NtRegistry.StatusSuccess)
        {
            key.Dispose();
            throw Failure(path, NtRegistry.ToWin32Error(status), "NtOpenKeyEx could not open the key");
        }

        return key;
    }

    private SafeRegistryHandle RootHandle(RegistryPath path) =>
        _roots.TryGetValue(path.Root, out var root)
            ? root
            : throw new RegistrySourceException(
                path,
                RegistrySourceFailure.NotFound,
                ErrorFileNotFound,
                DisplayName + " has no " + RegistryNames.RootFullName(path.Root) + ".");

    // Opens a key (R130). The names before the first NUL-holding name open through RegOpenKeyEx, so
    // Windows applies the WOW64 view and the HKCR merge; each name from there on opens with
    // NtOpenKeyEx relative to its parent. With openLink the last name opens as the link itself.
    private SafeRegistryHandle Open(RegistryPath path, RegistryBitness bitness, bool openLink)
    {
        var root = RootHandle(path);
        var access = AccessMask(bitness);
        var names = path.Segments;
        var firstNul = IndexOfNulName(names);
        var win32End = openLink && firstNul == names.Count && firstNul > 0 ? firstNul - 1 : firstNul;

        SafeRegistryHandle? current = null;
        try
        {
            var start = 0;
            while (start < win32End)
            {
                var end = ChunkEnd(names, start, win32End, bitness);
                var subKey = string.Join('\\', names.Skip(start).Take(end - start));
                var next = OpenWin32(path, current ?? root, subKey, 0, access);
                current?.Dispose();
                current = next;
                start = end;
            }

            // A real handle to the root, so NtOpenKeyEx has a parent even for a predefined key.
            current ??= OpenWin32(path, root, string.Empty, 0, access);
            for (var i = win32End; i < names.Count; i++)
            {
                var asLink = openLink && i == names.Count - 1;
                var next = OpenName(path, current, names[i], asLink && i < firstNul, asLink, access);
                current.Dispose();
                current = next;
            }

            var opened = current;
            current = null;
            return opened;
        }
        finally
        {
            current?.Dispose();
        }
    }

    private KeyAttributes ReadFlags(SafeRegistryHandle key)
    {
        var flags = KeyAttributes.None;
        var buffer = new byte[16];
        if (NtRegistry.QueryKey(key, NtRegistry.KeyInformationClass.Flags, ref buffer) == NtRegistry.StatusSuccess)
        {
            var keyFlags = NtRegistry.ReadUInt32(buffer, 4);
            flags |= (keyFlags & RegFlagVolatile) != 0 ? KeyAttributes.Volatile : KeyAttributes.None;
            flags |= (keyFlags & RegFlagLink) != 0 ? KeyAttributes.SymbolicLink : KeyAttributes.None;
        }

        if (NtRegistry.QueryKey(key, NtRegistry.KeyInformationClass.Virtualization, ref buffer)
            == NtRegistry.StatusSuccess)
        {
            var bits = (int)NtRegistry.ReadUInt32(buffer, 0) & VirtualizationBits;
            flags |= (KeyAttributes)(bits << VirtualizationShift);
        }

        if (_hiveList is not null && IsHiveRoot(key))
        {
            flags |= KeyAttributes.HiveRoot;
        }

        return flags;
    }

    private bool IsHiveRoot(SafeRegistryHandle key)
    {
        var hives = _hiveList!.Value;
        var buffer = new byte[256];
        if (hives.Count == 0
            || NtRegistry.QueryKey(key, NtRegistry.KeyInformationClass.Name, ref buffer) != NtRegistry.StatusSuccess)
        {
            return false;
        }

        return hives.Contains(NtRegistry.ReadString(buffer, 4, (int)NtRegistry.ReadUInt32(buffer, 0)));
    }

    // Only Create() sources read the hive list, and only once (R120).
    private HashSet<string> ReadHiveList()
    {
        var hives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = RegistryPath.Create(RootKey.LocalMachine, ["SYSTEM", "CurrentControlSet", "Control", "hivelist"]);
        try
        {
            foreach (var value in ReadValues(path, RegistryBitness.Bits64))
            {
                hives.Add(value.Name);
            }
        }
        catch (RegistrySourceException)
        {
            // No hive list: no key is marked as a hive root.
        }

        return hives;
    }

    private static string? ReadLinkTarget(RegistryPath path, SafeRegistryHandle link)
    {
        try
        {
            var data = IsMerged(path)
                ? ReadDataWin32(path, link, LinkValueName)
                : ReadDataNt(path, link, LinkValueName);
            return new string(MemoryMarshal.Cast<byte, char>(data)).TrimEnd('\0');
        }
        catch (RegistrySourceException)
        {
            return null;
        }
    }

    private static KeyDetails Describe(
        RegistryPath path, SafeRegistryHandle key, KeyAttributes flags, string? linkTarget) =>
        IsMerged(path) ? DescribeWin32(path, key, flags, linkTarget) : DescribeNt(path, key, flags, linkTarget);

    private static KeyDetails DescribeNt(
        RegistryPath path, SafeRegistryHandle key, KeyAttributes flags, string? linkTarget)
    {
        var buffer = new byte[256];
        var status = NtRegistry.QueryKey(key, NtRegistry.KeyInformationClass.Full, ref buffer);
        if (status != NtRegistry.StatusSuccess)
        {
            throw Failure(path, NtRegistry.ToWin32Error(status), "NtQueryKey could not read the key");
        }

        var classLength = (int)NtRegistry.ReadUInt32(buffer, FullClassLength);
        var className = classLength == 0
            ? null
            : NtRegistry.ReadString(buffer, (int)NtRegistry.ReadUInt32(buffer, FullClassOffset), classLength);
        return new KeyDetails(
            path,
            className,
            ToCount(NtRegistry.ReadUInt32(buffer, FullSubKeys)),
            ToCount(NtRegistry.ReadUInt32(buffer, FullValues)),
            ToTime(NtRegistry.ReadInt64(buffer, 0)),
            ToCount(NtRegistry.ReadUInt32(buffer, FullMaxValueDataLength)),
            flags,
            linkTarget,
            ReadNativePath(key));
    }

    // R151: the key's kernel name, which an export compares to tell a link back into itself from a
    // new key. NtQueryKey(KeyNameInformation) answers ULONG NameLength then the name; the buffer
    // grows on the buffer statuses. Any failure gives null and never fails the query.
    private static string? ReadNativePath(SafeRegistryHandle key)
    {
        var buffer = new byte[256];
        if (NtRegistry.QueryKey(key, NtRegistry.KeyInformationClass.Name, ref buffer) != NtRegistry.StatusSuccess)
        {
            return null;
        }

        var length = NtRegistry.ReadUInt32(buffer, 0);
        return length > (uint)(buffer.Length - sizeof(uint)) || length % sizeof(char) != 0
            ? null
            : NtRegistry.ReadString(buffer, sizeof(uint), (int)length);
    }

    private static KeyDetails DescribeWin32(
        RegistryPath path, SafeRegistryHandle key, KeyAttributes flags, string? linkTarget)
    {
        var classChars = new char[256];
        while (true)
        {
            var classLength = (uint)classChars.Length;
            var error = PInvoke.RegQueryInfoKey(
                key,
                classChars,
                ref classLength,
                out var subKeys,
                out _,
                out _,
                out var values,
                out _,
                out var maxValueLength,
                out _,
                out var lastWrite);
            if ((int)error == ErrorMoreData && classChars.Length < MaxCharsPerOpen)
            {
                classChars = new char[classChars.Length * 4];
                continue;
            }

            if (error != WIN32_ERROR.NO_ERROR)
            {
                throw Failure(path, (int)error, "RegQueryInfoKey could not read the key");
            }

            return new KeyDetails(
                path,
                classLength == 0 ? null : new string(classChars, 0, (int)classLength),
                ToCount(subKeys),
                ToCount(values),
                ToTime(lastWrite),
                ToCount(maxValueLength),
                flags,
                linkTarget,
                ReadNativePath(key));
        }
    }

    private IEnumerable<KeyEntry> EnumerateSubKeysNt(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var key = Open(path, bitness, openLink: false);
        var buffer = new byte[BasicName + (RegistryNames.MaxKeyNameLength * sizeof(char))];
        for (uint index = 0; ; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = NtRegistry.EnumerateKey(key, index, NtRegistry.KeyInformationClass.Basic, ref buffer);
            if (status == NtRegistry.StatusNoMoreEntries)
            {
                yield break;
            }

            if (status != NtRegistry.StatusSuccess)
            {
                throw Failure(path, NtRegistry.ToWin32Error(status), "NtEnumerateKey could not list the subkeys");
            }

            yield return ToKeyEntry(buffer);
        }
    }

    private static KeyEntry ToKeyEntry(byte[] basic) => new(
        NtRegistry.ReadString(basic, BasicName, (int)NtRegistry.ReadUInt32(basic, BasicNameLength)),
        ToTime(NtRegistry.ReadInt64(basic, 0)));

    private IEnumerable<KeyEntry> EnumerateSubKeysWin32(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var key = Open(path, bitness, openLink: false);
        var name = new char[RegistryNames.MaxKeyNameLength + 1];
        for (uint index = 0; ; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = NextSubKeyWin32(path, key, index, name);
            if (entry is null)
            {
                yield break;
            }

            yield return entry;
        }
    }

    private static KeyEntry? NextSubKeyWin32(RegistryPath path, SafeRegistryHandle key, uint index, char[] name)
    {
        var nameLength = (uint)name.Length;
        var classLength = 0u;
        var error = PInvoke.RegEnumKeyEx(key, index, name, ref nameLength, default, ref classLength, out var lastWrite);
        if ((int)error == ErrorNoMoreItems)
        {
            return null;
        }

        if (error != WIN32_ERROR.NO_ERROR)
        {
            throw Failure(path, (int)error, "RegEnumKeyEx could not list the subkeys");
        }

        return new KeyEntry(new string(name, 0, (int)nameLength), ToTime(lastWrite));
    }

    // Reads each value's name, then at most PreviewLimit bytes of its data: STATUS_BUFFER_OVERFLOW
    // gives the true length without reading the rest.
    private static List<ValueEntry> ReadValuesNt(
        RegistryPath path, SafeRegistryHandle key, CancellationToken cancellationToken)
    {
        var values = new List<ValueEntry>();
        var names = new byte[ValueBasicName + 512];
        var data = new byte[NtRegistry.PartialHeaderSize + ValueEntry.PreviewLimit];
        for (uint index = 0; ; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = NtRegistry.EnumerateValue(key, index, NtRegistry.KeyValueInformationClass.Basic, ref names);
            if (status == NtRegistry.StatusNoMoreEntries)
            {
                return values;
            }

            if (status != NtRegistry.StatusSuccess)
            {
                throw Failure(path, NtRegistry.ToWin32Error(status), "NtEnumerateValueKey could not list the values");
            }

            var name = NtRegistry.ReadString(
                names, ValueBasicName, (int)NtRegistry.ReadUInt32(names, ValueBasicNameLength));
            status = NtRegistry.QueryValue(
                key, name, NtRegistry.KeyValueInformationClass.Partial, data, out var needed);
            if (status == NtRegistry.StatusObjectNameNotFound)
            {
                continue; // The value went away since the listing.
            }

            if (status != NtRegistry.StatusSuccess && status != NtRegistry.StatusBufferOverflow)
            {
                throw Failure(path, NtRegistry.ToWin32Error(status), "NtQueryValueKey could not read a value");
            }

            long length = status == NtRegistry.StatusSuccess
                ? NtRegistry.ReadUInt32(data, PartialDataLength)
                : (long)needed - NtRegistry.PartialHeaderSize;
            var preview = (int)Math.Min(length, ValueEntry.PreviewLimit);
            values.Add(new ValueEntry(
                name,
                new RegValueType(NtRegistry.ReadUInt32(data, PartialType)),
                length,
                data.AsSpan(NtRegistry.PartialHeaderSize, preview).ToArray()));
        }
    }

    // Under HKCR (R130): a value larger than the preview gets an empty preview and its true length.
    private static List<ValueEntry> ReadValuesWin32(
        RegistryPath path, SafeRegistryHandle key, CancellationToken cancellationToken)
    {
        var values = new List<ValueEntry>();
        var name = new char[RegistryNames.MaxValueNameLength + 1];
        var data = new byte[ValueEntry.PreviewLimit];
        for (uint index = 0; ; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nameLength = (uint)name.Length;
            var dataLength = (uint)data.Length;
            var error = PInvoke.RegEnumValue(key, index, name, ref nameLength, out var type, data, ref dataLength);
            var preview = true;
            if ((int)error == ErrorMoreData)
            {
                nameLength = (uint)name.Length;
                dataLength = 0;
                error = PInvoke.RegEnumValue(key, index, name, ref nameLength, out type, default, ref dataLength);
                preview = false;
            }

            if ((int)error == ErrorNoMoreItems)
            {
                return values;
            }

            if (error != WIN32_ERROR.NO_ERROR)
            {
                throw Failure(path, (int)error, "RegEnumValue could not list the values");
            }

            values.Add(new ValueEntry(
                new string(name, 0, (int)nameLength),
                new RegValueType(type),
                dataLength,
                preview ? data.AsSpan(0, (int)dataLength).ToArray() : ReadOnlyMemory<byte>.Empty));
        }
    }

    private static byte[] ReadDataNt(RegistryPath path, SafeRegistryHandle key, string valueName)
    {
        var buffer = new byte[NtRegistry.PartialHeaderSize + 256];
        while (true)
        {
            var status = NtRegistry.QueryValue(
                key, valueName, NtRegistry.KeyValueInformationClass.Partial, buffer, out var needed);
            if (status == NtRegistry.StatusSuccess)
            {
                var length = (int)NtRegistry.ReadUInt32(buffer, PartialDataLength);
                return buffer.AsSpan(NtRegistry.PartialHeaderSize, length).ToArray();
            }

            if (!NtRegistry.IsBufferStatus(status))
            {
                throw Failure(path, NtRegistry.ToWin32Error(status), "NtQueryValueKey could not read the value");
            }

            buffer = new byte[Math.Max(needed, (uint)buffer.Length + 1)];
        }
    }

    // Under HKCR (R130). RegQueryValueEx takes a NUL-terminated name, so a name that holds a NUL is
    // found by its RegEnumValue index instead.
    private static byte[] ReadDataWin32(RegistryPath path, SafeRegistryHandle key, string valueName)
    {
        if (!valueName.Contains('\0', StringComparison.Ordinal))
        {
            var size = 0u;
            var error = PInvoke.RegQueryValueEx(key, valueName, out _, default, ref size);
            while (error == WIN32_ERROR.NO_ERROR || (int)error == ErrorMoreData)
            {
                var data = new byte[size];
                var read = size;
                error = PInvoke.RegQueryValueEx(key, valueName, out _, data, ref read);
                if (error == WIN32_ERROR.NO_ERROR && read <= size)
                {
                    return read == size ? data : data[..(int)read];
                }

                size = Math.Max(read, size + 1);
            }

            throw Failure(path, (int)error, "RegQueryValueEx could not read the value");
        }

        var name = new char[RegistryNames.MaxValueNameLength + 1];
        for (uint index = 0; ; index++)
        {
            var nameLength = (uint)name.Length;
            var size = 0u;
            var error = PInvoke.RegEnumValue(key, index, name, ref nameLength, out _, default, ref size);
            if ((int)error == ErrorNoMoreItems)
            {
                throw Failure(path, ErrorFileNotFound, "RegEnumValue found no such value");
            }

            if (error != WIN32_ERROR.NO_ERROR)
            {
                throw Failure(path, (int)error, "RegEnumValue could not list the values");
            }

            if (!name.AsSpan(0, (int)nameLength).Equals(valueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var data = new byte[size];
            nameLength = (uint)name.Length;
            var read = size;
            error = PInvoke.RegEnumValue(key, index, name, ref nameLength, out _, data, ref read);
            if (error != WIN32_ERROR.NO_ERROR)
            {
                throw Failure(path, (int)error, "RegEnumValue could not read the value");
            }

            return read == size ? data : data[..(int)read];
        }
    }
}
