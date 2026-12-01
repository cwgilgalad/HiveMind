using System.Diagnostics;
using System.Globalization;
using BenchmarkDotNet.Running;
using HiveMind.TestKit;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.Benchmarks;

/// <summary>
/// <list type="bullet">
/// <item><c>self-check</c>: walks two test hives with both walkers and exits 0 only if the counts are right.</item>
/// <item><c>budget [--out &lt;file&gt;]</c>: walks the live registry (read only) and expands a 10,000-subkey test key, against the spec's budgets.</item>
/// <item><c>startup --app &lt;exe&gt; [--runs &lt;n&gt;] [--out &lt;file&gt;]</c>: starts the published app and measures its cold start and working set.</item>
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

    /// <summary>The one key of the wide fixture. Its subkeys are named <c>s00000</c> onwards.</summary>
    internal const string WideKeyName = "wide";

    /// <summary>The number of direct subkeys under <see cref="WideKeyName"/>, each with one value.</summary>
    internal const int WideSubKeyCount = 10_000;

    // The wide key itself plus its subkeys, and one value in each subkey.
    private const long WideExpectedKeys = WideSubKeyCount + 1;
    private const long WideExpectedValues = WideSubKeyCount;

    // The cancellation check's worker count, and how far the process handle count may drift.
    private const int CancelWorkers = 4;
    private const int HandleTolerance = 2;
    private const int CancelAttempts = 8;

    private const int StartupRuns = 5;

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

        if (args.Length > 0 && args[0] == "startup")
        {
            return Startup(args);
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

    /// <summary>
    /// Builds a hive with one key, <see cref="WideKeyName"/>, that has <see cref="WideSubKeyCount"/>
    /// direct subkeys, each holding one <c>REG_DWORD</c> value. No name or data contains <c>tls</c>.
    /// </summary>
    internal static TempHive CreateWideFixtureHive()
    {
        var hive = TempHive.Create();
        try
        {
            using var root = hive.OpenRoot();
            using var wide = root.CreateSubKey(WideKeyName);
            for (var i = 0; i < WideSubKeyCount; i++)
            {
                using var key = wide.CreateSubKey(string.Create(CultureInfo.InvariantCulture, $"s{i:D5}"));
                key.SetValue("v0", i, RegistryValueKind.DWord);
            }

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
        var pass = true;
        TimeSpan parallelWalk;
        using (var hive = CreateFixtureHive())
        {
            pass &= CheckWalks("fixture", hive.Root, "tls", ExpectedKeys, ExpectedValues, out parallelWalk);
            pass &= CheckCancellation(hive.Root, parallelWalk);
        }

        using (var wide = CreateWideFixtureHive())
        {
            // Counting only, so this side covers the walk that reads no value data.
            pass &= CheckWalks("wide", wide.Root, matchToken: null, WideExpectedKeys, WideExpectedValues, out _);
        }

        Console.WriteLine(pass ? "self-check PASS" : "self-check FAIL");
        return pass ? 0 : 1;
    }

    /// <summary>
    /// Walks <paramref name="root"/> with <see cref="Win32RegistryWalker.Walk"/> and with
    /// <see cref="Win32RegistryWalker.WalkParallel"/> on 1 and 4 workers. With a token, each walk
    /// must also find a match. <c>parallelWalk</c> is how long the 4-worker walk took, or zero if it failed.
    /// </summary>
    private static bool CheckWalks(string fixture, SafeRegistryHandle root, string? matchToken, long expectedKeys, long expectedValues, out TimeSpan parallelWalk)
    {
        parallelWalk = TimeSpan.Zero;
        var pass = true;
        foreach (var workers in new int?[] { null, 1, 4 })
        {
            var label = workers is { } n ? $"WalkParallel({n})" : "Walk";
            var result = workers is { } count
                ? Win32RegistryWalker.WalkParallel([root], matchToken, count, CancellationToken.None)
                : Win32RegistryWalker.Walk(root, matchToken, CancellationToken.None);

            var matched = matchToken is null || result.FirstMatch is not null;
            var ok = result.Keys == expectedKeys && result.Values == expectedValues && result.Inaccessible == 0 && matched;
            var firstMatch = result.FirstMatch is { } match
                ? string.Create(CultureInfo.InvariantCulture, $"{match.TotalMilliseconds:F1} ms")
                : "none";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{fixture} {label}: keys {result.Keys} (expected {expectedKeys}), values {result.Values} (expected {expectedValues}), " +
                $"inaccessible {result.Inaccessible} (expected 0), first match {firstMatch} (expected {(matchToken is null ? "any" : "one")}), " +
                $"peak open keys {result.PeakOpenKeys}, elapsed {result.Elapsed.TotalMilliseconds:F1} ms  {(ok ? "ok" : "FAIL")}"));
            pass &= ok;
            if (workers == 4 && ok)
            {
                parallelWalk = result.Elapsed;
            }
        }

        return pass;
    }

    /// <summary>
    /// Cancels a 4-worker walk part way through. It must throw <see cref="OperationCanceledException"/>
    /// and leave the process with no more handles open than before, give or take
    /// <see cref="HandleTolerance"/>. A walk that finishes before the cancel lands is retried with
    /// an earlier cancel.
    /// </summary>
    private static bool CheckCancellation(SafeRegistryHandle root, TimeSpan parallelWalk)
    {
        if (parallelWalk <= TimeSpan.Zero)
        {
            Console.WriteLine("cancellation: skipped, the 4-worker walk failed  FAIL");
            return false;
        }

        // Once unmeasured, so the timer thread and anything else the runtime creates lazily exists before the count.
        _ = CancelPartWay(root, parallelWalk, out _);
        var before = ProcessHandleCount();
        var cancelled = CancelPartWay(root, parallelWalk, out var delay);
        var after = ProcessHandleCount();

        var ok = cancelled && after - before <= HandleTolerance;
        var outcome = cancelled
            ? string.Create(CultureInfo.InvariantCulture, $"cancelled after {delay.TotalMilliseconds:F0} ms, threw OperationCanceledException")
            : "never cancelled part way";
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"cancellation: WalkParallel({CancelWorkers}) {outcome}; process handles {before} before, {after} after " +
            $"(tolerance {HandleTolerance})  {(ok ? "ok" : "FAIL")}"));
        return ok;
    }

    /// <returns>True once a walk threw <see cref="OperationCanceledException"/>.</returns>
    private static bool CancelPartWay(SafeRegistryHandle root, TimeSpan parallelWalk, out TimeSpan delay)
    {
        delay = parallelWalk / 3;
        for (var attempt = 0; attempt < CancelAttempts; attempt++)
        {
            using var cancellation = new CancellationTokenSource(delay);
            try
            {
                _ = Win32RegistryWalker.WalkParallel([root], "tls", CancelWorkers, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return true;
            }

            // The walk finished first. Cancel sooner.
            delay /= 2;
        }

        return false;
    }

    private static int ProcessHandleCount()
    {
        // Finalizers release what the runtime let go of (timers, wait handles). The walk's keys are
        // raw handles with no finalizer, so one it left open still counts here.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    /// <summary>Reads <c>startup --app &lt;exe&gt; [--runs &lt;n&gt;] [--out &lt;file&gt;]</c>.</summary>
    private static int Startup(string[] args)
    {
        string? app = null;
        string? output = null;
        var runs = StartupRuns;
        for (var i = 1; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length)
            {
                return Usage();
            }

            var value = args[i + 1];
            switch (args[i])
            {
                case "--app":
                    app = value;
                    break;
                case "--out":
                    output = value;
                    break;
                case "--runs" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) && count > 0:
                    runs = count;
                    break;
                default:
                    return Usage();
            }
        }

        return app is null ? Usage() : BudgetCheck.RunStartup(app, runs, output);
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            "Usage: HiveMind.Benchmarks self-check | budget [--out <file>] | startup --app <exe> [--runs <n>] [--out <file>] | <BenchmarkDotNet arguments>");
        return 2;
    }
}
