using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.System.Registry;

namespace HiveMind.Benchmarks;

/// <summary>
/// The Phase 0 budget check (spec section 12.1). It walks the live registry, reading only: every
/// top-level key of <c>HKLM</c> except <c>SAM</c> and <c>SECURITY</c>, and every top-level key of
/// <c>HKU</c>, one walk per key, in parallel. The result is informational: the command exits 0
/// whether or not the budgets are met.
/// </summary>
internal static class BudgetCheck
{
    private const string MatchToken = "tls";
    private const int FullScanBudgetSeconds = 20;
    private const int FirstResultBudgetMilliseconds = 250;

    // Account and policy secrets. The check never opens them.
    private static readonly string[] _skippedMachineKeys = ["SAM", "SECURITY"];

    public static int Run(string? outputPath)
    {
        var stopwatch = Stopwatch.StartNew();
        var roots = new List<SafeRegistryHandle>();
        try
        {
            // The predefined keys are not real handles, so these never close anything.
            using var machine = new SafeRegistryHandle(HKEY.HKEY_LOCAL_MACHINE, ownsHandle: false);
            using var users = new SafeRegistryHandle(HKEY.HKEY_USERS, ownsHandle: false);
            var unopened = OpenTopLevelKeys(machine, _skippedMachineKeys, roots) + OpenTopLevelKeys(users, [], roots);

            var walks = new WalkResult[roots.Count];
            var starts = new TimeSpan[roots.Count];
            var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };
            // No buffering hands out one subtree at a time, so one big subtree doesn't hold up others.
            var indexes = Partitioner.Create(Enumerable.Range(0, roots.Count), EnumerablePartitionerOptions.NoBuffering);
            Parallel.ForEach(indexes, options, i =>
            {
                starts[i] = stopwatch.Elapsed;
                walks[i] = Win32RegistryWalker.Walk(roots[i], MatchToken, CancellationToken.None);
            });
            var fullScan = stopwatch.Elapsed;

            // Each walk leaves out its own root, so the top-level keys are added here.
            var keys = roots.Count + walks.Sum(w => w.Keys);
            var values = walks.Sum(w => w.Values);
            var inaccessible = unopened + walks.Sum(w => w.Inaccessible);
            var firstResult = Enumerable.Range(0, walks.Length)
                .Where(i => walks[i].FirstMatch is not null)
                .Select(i => (TimeSpan?)(starts[i] + walks[i].FirstMatch!.Value))
                .Min();

            var fullScanSeconds = Math.Round(fullScan.TotalSeconds, 3);
            double? firstResultMilliseconds = firstResult is { } first ? Math.Round(first.TotalMilliseconds, 1) : null;
            var pass = fullScanSeconds <= FullScanBudgetSeconds && firstResultMilliseconds <= FirstResultBudgetMilliseconds;

            var json = ToJson(keys, values, inaccessible, fullScanSeconds, firstResultMilliseconds, pass);
            if (outputPath is null)
            {
                Console.WriteLine(json);
            }
            else
            {
                var fullPath = Path.GetFullPath(outputPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, json + Environment.NewLine);
                Console.WriteLine($"Wrote {fullPath}");
            }

            var firstResultText = firstResultMilliseconds is { } ms
                ? string.Create(CultureInfo.InvariantCulture, $"{ms} ms")
                : "none";
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"keys {keys}, values {values}, inaccessible {inaccessible}, " +
                $"full scan {fullScanSeconds} s (budget {FullScanBudgetSeconds} s), " +
                $"first result {firstResultText} (budget {FirstResultBudgetMilliseconds} ms)"));
            Console.WriteLine(pass ? "PASS" : "FAIL");
            return 0;
        }
        finally
        {
            foreach (var root in roots)
            {
                root.Dispose();
            }
        }
    }

    /// <summary>
    /// Opens every subkey of <paramref name="parent"/> except <paramref name="skipped"/> for reading
    /// and adds it to <paramref name="roots"/>.
    /// </summary>
    /// <returns>The number of subkeys that would not open.</returns>
    private static int OpenTopLevelKeys(SafeRegistryHandle parent, string[] skipped, List<SafeRegistryHandle> roots)
    {
        var unopened = 0;
        foreach (var name in Win32RegistryWalker.ReadSubKeyNames(parent))
        {
            if (skipped.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Win32RegistryWalker.TryOpenSubKey(parent, name) is { } key)
            {
                roots.Add(key);
            }
            else
            {
                unopened++;
            }
        }

        return unopened;
    }

    private static string ToJson(long keys, long values, long inaccessible, double fullScanSeconds, double? firstResultMilliseconds, bool pass)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("machine", Environment.MachineName);
            writer.WriteString("osVersion", Environment.OSVersion.Version.ToString());
            writer.WriteNumber("processorCount", Environment.ProcessorCount);
            writer.WriteNumber("keys", keys);
            writer.WriteNumber("values", values);
            writer.WriteNumber("inaccessible", inaccessible);
            writer.WriteNumber("fullScanSeconds", fullScanSeconds);
            if (firstResultMilliseconds is { } ms)
            {
                writer.WriteNumber("firstResultMilliseconds", ms);
            }
            else
            {
                writer.WriteNull("firstResultMilliseconds");
            }

            writer.WriteStartObject("budgets");
            writer.WriteNumber("fullScanSeconds", FullScanBudgetSeconds);
            writer.WriteNumber("firstResultMilliseconds", FirstResultBudgetMilliseconds);
            writer.WriteEndObject();
            writer.WriteBoolean("pass", pass);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
