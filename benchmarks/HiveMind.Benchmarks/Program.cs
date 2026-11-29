using System.Globalization;
using BenchmarkDotNet.Running;
using HiveMind.TestKit;

namespace HiveMind.Benchmarks;

/// <summary>
/// <list type="bullet">
/// <item><c>self-check</c>: walks a 10,000-key test hive and exits 0 only if the counts are right.</item>
/// <item><c>budget [--out &lt;file&gt;]</c>: walks the live registry (read only) against the spec's budgets.</item>
/// <item>anything else: the BenchmarkDotNet switcher.</item>
/// </list>
/// </summary>
internal static class Program
{
    private const int FixtureKeyCount = 10_000;
    private const int FixtureValuesPerKey = 3;
    private const int FixtureSeed = 42;

    // HiveFixtureBuilder adds one group key per 100 leaf keys (decision R9).
    private const long ExpectedKeys = FixtureKeyCount + (FixtureKeyCount / 100);
    private const long ExpectedValues = FixtureKeyCount * FixtureValuesPerKey;

    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "self-check")
        {
            return args.Length == 1 ? SelfCheck() : Usage();
        }

        if (args.Length > 0 && args[0] == "budget")
        {
            if (args.Length == 1)
            {
                return BudgetCheck.Run(outputPath: null);
            }

            return args.Length == 3 && args[1] == "--out" ? BudgetCheck.Run(args[2]) : Usage();
        }

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        return 0;
    }

    /// <summary>Builds the fixture <see cref="EnumerationBenchmarks"/> walks.</summary>
    internal static TempHive CreateFixtureHive()
    {
        var hive = TempHive.Create();
        try
        {
            using var root = hive.OpenRoot();
            HiveFixtureBuilder.Populate(root, FixtureKeyCount, FixtureValuesPerKey, FixtureSeed);
            return hive;
        }
        catch
        {
            hive.Dispose();
            throw;
        }
    }

    private static int SelfCheck()
    {
        using var hive = CreateFixtureHive();
        var result = Win32RegistryWalker.Walk(hive.Root, "tls", CancellationToken.None);

        var firstMatch = result.FirstMatch is { } match
            ? string.Create(CultureInfo.InvariantCulture, $"{match.TotalMilliseconds:F1} ms")
            : "none";
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"keys {result.Keys} (expected {ExpectedKeys}), values {result.Values} (expected {ExpectedValues}), " +
            $"inaccessible {result.Inaccessible} (expected 0), first match {firstMatch} (expected one), " +
            $"elapsed {result.Elapsed.TotalMilliseconds:F1} ms"));

        var pass = result.Keys == ExpectedKeys && result.Values == ExpectedValues && result.Inaccessible == 0 && result.FirstMatch is not null;
        Console.WriteLine(pass ? "self-check PASS" : "self-check FAIL");
        return pass ? 0 : 1;
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: HiveMind.Benchmarks self-check | budget [--out <file>] | <BenchmarkDotNet arguments>");
        return 2;
    }
}
