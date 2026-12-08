using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Lists every key's subkeys in reverse order and passes everything else to another source. The
/// fake lists names sorted, so a test that wraps it can show the tree sorts what it is given.
/// </summary>
internal sealed class ReverseOrderSource(IRegistrySource inner) : IRegistrySource
{
    public string DisplayName => inner.DisplayName;

    public SourceCapabilities Capabilities => inner.Capabilities;

    public IReadOnlyList<RootKey> Roots => inner.Roots;

    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness) => inner.QueryKey(path, bitness);

    // Reverse is lazy, so the inner source is still called at the first MoveNext, on the caller's thread.
    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
        inner.EnumerateSubKeys(path, bitness, cancellationToken).Reverse();

    public IReadOnlyList<ValueEntry> ReadValues(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
        inner.ReadValues(path, bitness, cancellationToken);

    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness) =>
        inner.ReadValueData(path, valueName, bitness);

    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness) =>
        inner.GetSecuritySummary(path, bitness);

    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed) =>
        inner.Watch(path, bitness, changed);
}
