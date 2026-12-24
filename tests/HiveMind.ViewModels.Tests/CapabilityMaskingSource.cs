using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Hides some of another source's capabilities and passes every call to it, so a test can show
/// what a caller does with a source that can't watch keys or read their security.
/// </summary>
internal sealed class CapabilityMaskingSource(IRegistrySource inner, SourceCapabilities hidden) : IRegistrySource
{
    public string DisplayName => inner.DisplayName;

    public SourceCapabilities Capabilities => inner.Capabilities & ~hidden;

    public IReadOnlyList<RootKey> Roots => inner.Roots;

    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness) => inner.QueryKey(path, bitness);

    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default) =>
        inner.EnumerateSubKeys(path, bitness, cancellationToken);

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
