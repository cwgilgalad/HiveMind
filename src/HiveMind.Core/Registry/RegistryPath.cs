using System.Collections.ObjectModel;

namespace HiveMind.Core.Registry;

/// <summary>
/// An immutable path to a registry key: a root key and zero or more key names below it. Each name is
/// kept exactly as given, NULs and spaces included, and is checked with
/// <see cref="RegistryNames.IsValidKeyName"/>. Two paths are equal when their roots match and their
/// names match ordinally, ignoring case, as the registry compares key names.
/// </summary>
public sealed class RegistryPath : IEquatable<RegistryPath>
{
    private readonly string[] _segments;

    private RegistryPath(RootKey root, string[] segments)
    {
        Root = root;
        _segments = segments;
        Segments = new ReadOnlyCollection<string>(segments);
    }

    /// <summary>The root key the path starts at.</summary>
    public RootKey Root { get; }

    /// <summary>The key names below the root, outermost first. Empty for a root.</summary>
    public IReadOnlyList<string> Segments { get; }

    /// <summary>The path one level up, or <see langword="null"/> for a root.</summary>
    public RegistryPath? Parent => IsRoot ? null : new RegistryPath(Root, _segments[..^1]);

    /// <summary>The root's full name for a root, such as <c>HKEY_CURRENT_USER</c>; otherwise the last key name.</summary>
    public string Leaf => IsRoot ? RegistryNames.RootFullName(Root) : _segments[^1];

    /// <summary>Whether the path is a root key itself.</summary>
    public bool IsRoot => _segments.Length == 0;

    /// <summary>The number of key names below the root: 0 for a root.</summary>
    public int Depth => _segments.Length;

    /// <summary>The path of a root key.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="root"/> is not a defined root key.</exception>
    public static RegistryPath ForRoot(RootKey root)
    {
        ThrowIfUndefined(root);
        return new RegistryPath(root, []);
    }

    /// <summary>A path from a root key and the key names below it, outermost first.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="root"/> is not a defined root key.</exception>
    /// <exception cref="ArgumentException">A key name is null or not valid.</exception>
    public static RegistryPath Create(RootKey root, IEnumerable<string> segments)
    {
        ThrowIfUndefined(root);
        ArgumentNullException.ThrowIfNull(segments);

        var names = segments.ToArray();
        foreach (var name in names)
        {
            if (name is null)
            {
                throw new ArgumentException("A key name is null.", nameof(segments));
            }

            if (!RegistryNames.IsValidKeyName(name, out var reason))
            {
                throw new ArgumentException(reason, nameof(segments));
            }
        }

        return new RegistryPath(root, names);
    }

    /// <summary>The path of the subkey <paramref name="name"/> below this path.</summary>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not a valid key name.</exception>
    public RegistryPath Child(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!RegistryNames.IsValidKeyName(name, out var reason))
        {
            throw new ArgumentException(reason, nameof(name));
        }

        var names = new string[_segments.Length + 1];
        _segments.CopyTo(names, 0);
        names[^1] = name;
        return new RegistryPath(Root, names);
    }

    /// <summary>
    /// Whether this path is <paramref name="other"/> or lies below it. Key names are compared whole,
    /// so <c>HKLM\SAMPLE</c> is not below <c>HKLM\SAM</c>.
    /// </summary>
    public bool IsSameOrDescendantOf(RegistryPath other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Root != other.Root || _segments.Length < other._segments.Length)
        {
            return false;
        }

        for (var i = 0; i < other._segments.Length; i++)
        {
            if (!string.Equals(_segments[i], other._segments[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The full form, such as <c>HKEY_LOCAL_MACHINE\SOFTWARE</c>. Key names appear exactly as stored;
    /// use <see cref="RegistryNames.ForDisplay"/> to show them.
    /// </summary>
    public override string ToString() =>
        _segments.Length == 0
            ? RegistryNames.RootFullName(Root)
            : RegistryNames.RootFullName(Root) + "\\" + string.Join('\\', _segments);

    /// <inheritdoc/>
    public bool Equals(RegistryPath? other) =>
        other is not null
        && Root == other.Root
        && _segments.Length == other._segments.Length
        && IsSameOrDescendantOf(other);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as RegistryPath);

    /// <summary>Whether two paths are equal, as <see cref="Equals(RegistryPath?)"/> decides.</summary>
    public static bool operator ==(RegistryPath? left, RegistryPath? right) =>
        left is null ? right is null : left.Equals(right);

    /// <summary>Whether two paths differ, as <see cref="Equals(RegistryPath?)"/> decides.</summary>
    public static bool operator !=(RegistryPath? left, RegistryPath? right) => !(left == right);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Root);
        foreach (var name in _segments)
        {
            hash.Add(name, StringComparer.OrdinalIgnoreCase);
        }

        return hash.ToHashCode();
    }

    private static void ThrowIfUndefined(RootKey root)
    {
        if (!Enum.IsDefined(root))
        {
            throw new ArgumentOutOfRangeException(nameof(root), root, "Not a defined root key.");
        }
    }
}
