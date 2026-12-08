using System.Collections.Concurrent;
using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Records the view each call asks for and passes the call to another source. The fake shows the
/// same keys in both views, so a test that wraps it can show which view a caller read.
/// </summary>
internal sealed class BitnessRecordingSource(IRegistrySource inner) : IRegistrySource
{
    private readonly ConcurrentQueue<RegistryBitness> _calls = new();

    /// <summary>The view of every call so far, in order.</summary>
    public IReadOnlyList<RegistryBitness> Calls => [.. _calls];

    public string DisplayName => inner.DisplayName;

    public SourceCapabilities Capabilities => inner.Capabilities;

    public IReadOnlyList<RootKey> Roots => inner.Roots;

    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        _calls.Enqueue(bitness);
        return inner.QueryKey(path, bitness);
    }

    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        _calls.Enqueue(bitness);
        return inner.EnumerateSubKeys(path, bitness, cancellationToken);
    }

    public IReadOnlyList<ValueEntry> ReadValues(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        _calls.Enqueue(bitness);
        return inner.ReadValues(path, bitness, cancellationToken);
    }

    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness)
    {
        _calls.Enqueue(bitness);
        return inner.ReadValueData(path, valueName, bitness);
    }

    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness)
    {
        _calls.Enqueue(bitness);
        return inner.GetSecuritySummary(path, bitness);
    }

    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed)
    {
        _calls.Enqueue(bitness);
        return inner.Watch(path, bitness, changed);
    }
}
