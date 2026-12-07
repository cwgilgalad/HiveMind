namespace HiveMind.Core.Registry;

/// <summary>
/// A registry that HiveMind browses: the live registry, or a fake in tests. Every call is for one key
/// in one view (<see cref="RegistryBitness"/>) and may block, so the UI thread never makes one. A call
/// that fails throws <see cref="RegistrySourceException"/>.
/// </summary>
public interface IRegistrySource
{
    /// <summary>The source's name, as the UI shows it.</summary>
    string DisplayName { get; }

    /// <summary>What the source can do.</summary>
    SourceCapabilities Capabilities { get; }

    /// <summary>The root keys the source offers, in the order the tree shows them.</summary>
    IReadOnlyList<RootKey> Roots { get; }

    /// <summary>Reads a key's details.</summary>
    /// <exception cref="RegistrySourceException">The key can't be opened or read.</exception>
    KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness);

    /// <summary>
    /// Lists the subkeys directly below a key. The list streams: the key is opened at the first
    /// <see cref="System.Collections.IEnumerator.MoveNext"/>, not when this method returns, and a failure
    /// to open it throws from there.
    /// </summary>
    /// <exception cref="RegistrySourceException">The key can't be opened or listed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    IEnumerable<KeyEntry> EnumerateSubKeys(RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists a key's values with the start of their data: at most <see cref="ValueEntry.PreviewLimit"/>
    /// bytes each. <see cref="ReadValueData"/> reads all of a value.
    /// </summary>
    /// <exception cref="RegistrySourceException">The key can't be opened or read.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    IReadOnlyList<ValueEntry> ReadValues(RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default);

    /// <summary>Reads all of one value's data.</summary>
    /// <param name="path">The key that holds the value.</param>
    /// <param name="valueName">The value's name: the empty string for the default value.</param>
    /// <param name="bitness">The view to read.</param>
    /// <exception cref="RegistrySourceException">The key can't be opened, or the value doesn't exist.</exception>
    byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness);

    /// <summary>Reads a summary of a key's security descriptor.</summary>
    /// <exception cref="RegistrySourceException">The key can't be opened or its descriptor read.</exception>
    KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness);

    /// <summary>
    /// Calls <paramref name="changed"/> when the key changes, until the returned object is disposed.
    /// The callback may run on any thread.
    /// </summary>
    /// <exception cref="RegistrySourceException">The key can't be opened.</exception>
    IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed);
}
