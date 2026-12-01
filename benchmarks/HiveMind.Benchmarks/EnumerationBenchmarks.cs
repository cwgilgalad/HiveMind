using BenchmarkDotNet.Attributes;
using HiveMind.TestKit;

namespace HiveMind.Benchmarks;

/// <summary>
/// Walks a throwaway 10,000-key test hive, on one thread and on a worker per processor. With no
/// match token the walk only lists names; with <c>tls</c> it also reads every value's data and
/// searches it.
/// </summary>
public class EnumerationBenchmarks
{
    private TempHive? _hive;

    public static IEnumerable<string?> MatchTokens() => [null, "tls"];

    [GlobalSetup]
    public void Setup() => _hive = Program.CreateFixtureHive();

    [GlobalCleanup]
    public void Cleanup() => _hive?.Dispose();

    [Benchmark]
    [ArgumentsSource(nameof(MatchTokens))]
    public WalkResult Walk_Fixture(string? matchToken) =>
        Win32RegistryWalker.Walk(_hive!.Root, matchToken, CancellationToken.None);

    [Benchmark]
    [ArgumentsSource(nameof(MatchTokens))]
    public WalkResult WalkParallel_Fixture(string? matchToken) =>
        Win32RegistryWalker.WalkParallel([_hive!.Root], matchToken, Environment.ProcessorCount, CancellationToken.None);
}
