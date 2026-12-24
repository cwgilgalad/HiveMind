using System.Collections.Concurrent;
using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Passes every call to another source, with two things a test can set up: a fixed list of values
/// that <see cref="ReadValues"/> returns for a key, and gates that hold a key's next
/// <see cref="ReadValues"/>, <see cref="QueryKey"/> or <see cref="EnumerateSubKeys"/> until the
/// test opens them. A gate ignores cancellation, so a load that has been given up on still gets
/// its answer, late.
/// </summary>
internal sealed class ScriptedValuesSource(IRegistrySource inner) : IRegistrySource
{
    private readonly ConcurrentDictionary<RegistryPath, IReadOnlyList<ValueEntry>> _values = new();
    private readonly ConcurrentDictionary<RegistryPath, Gate> _gates = new();
    private readonly ConcurrentDictionary<RegistryPath, Gate> _queryGates = new();
    private readonly ConcurrentDictionary<RegistryPath, Gate> _subKeyGates = new();
    private readonly ConcurrentDictionary<RegistryPath, int> _reads = new();

    public string DisplayName => inner.DisplayName;

    public SourceCapabilities Capabilities => inner.Capabilities;

    public IReadOnlyList<RootKey> Roots => inner.Roots;

    /// <summary>
    /// Makes <see cref="ReadValues"/> return these values for the key, without asking the inner
    /// source. The key need not exist there, so its other calls still fail as the inner source fails.
    /// </summary>
    public void SetValues(RegistryPath path, IReadOnlyList<ValueEntry> values) => _values[path] = values;

    /// <summary>Holds the key's next <see cref="ReadValues"/> until the gate opens.</summary>
    public Gate Hold(RegistryPath path)
    {
        var gate = new Gate();
        _gates[path] = gate;
        return gate;
    }

    /// <summary>Holds the key's next <see cref="QueryKey"/> until the gate opens.</summary>
    public Gate HoldQuery(RegistryPath path)
    {
        var gate = new Gate();
        _queryGates[path] = gate;
        return gate;
    }

    /// <summary>Holds the key's next <see cref="EnumerateSubKeys"/> until the gate opens.</summary>
    public Gate HoldSubKeys(RegistryPath path)
    {
        var gate = new Gate();
        _subKeyGates[path] = gate;
        return gate;
    }

    /// <summary>
    /// How many <see cref="ReadValues"/> calls asked for exactly this key, counted as each call
    /// starts, before any gate.
    /// </summary>
    public int Reads(RegistryPath path) => _reads.TryGetValue(path, out var reads) ? reads : 0;

    public KeyDetails QueryKey(RegistryPath path, RegistryBitness bitness)
    {
        if (_queryGates.TryRemove(path, out var gate))
        {
            gate.Pass();
        }

        return inner.QueryKey(path, bitness);
    }

    public IEnumerable<KeyEntry> EnumerateSubKeys(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        if (_subKeyGates.TryRemove(path, out var gate))
        {
            gate.Pass();
        }

        return inner.EnumerateSubKeys(path, bitness, cancellationToken);
    }

    public IReadOnlyList<ValueEntry> ReadValues(
        RegistryPath path, RegistryBitness bitness, CancellationToken cancellationToken = default)
    {
        _reads.AddOrUpdate(path, 1, static (_, reads) => reads + 1);
        if (_gates.TryRemove(path, out var gate))
        {
            gate.Pass();
        }

        return _values.TryGetValue(path, out var values) ? values : inner.ReadValues(path, bitness, cancellationToken);
    }

    public byte[] ReadValueData(RegistryPath path, string valueName, RegistryBitness bitness) =>
        inner.ReadValueData(path, valueName, bitness);

    public KeySecuritySummary GetSecuritySummary(RegistryPath path, RegistryBitness bitness) =>
        inner.GetSecuritySummary(path, bitness);

    public IDisposable Watch(RegistryPath path, RegistryBitness bitness, Action changed) =>
        inner.Watch(path, bitness, changed);

    /// <summary>Holds one read until the test opens it.</summary>
    internal sealed class Gate
    {
        // A bound, so a gate the test never opens fails the load instead of hanging the run.
        private static readonly TimeSpan _limit = TimeSpan.FromSeconds(30);

        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes once the held read has started.</summary>
        public Task Entered => _entered.Task;

        /// <summary>Lets the held read go on.</summary>
        public void Open() => _open.TrySetResult();

        internal void Pass()
        {
            _entered.TrySetResult();
            // The read runs on the thread pool, so waiting here blocks only the held load.
            if (!_open.Task.Wait(_limit))
            {
                throw new TimeoutException("The test never opened the gate.");
            }
        }
    }
}
