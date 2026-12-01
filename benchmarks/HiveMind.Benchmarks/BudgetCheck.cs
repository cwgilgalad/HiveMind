using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.System.Registry;

namespace HiveMind.Benchmarks;

/// <summary>
/// The Phase 0 budget check (spec section 12.1). It walks the live registry, reading only: every
/// top-level key of <c>HKLM</c> except <c>SAM</c> and <c>SECURITY</c>, and every top-level key of
/// <c>HKU</c>, in one <see cref="Win32RegistryWalker.WalkParallel"/> with a worker per processor.
/// The result is informational: the command exits 0 whether or not the budgets are met.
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

            // One walk over every root, so the workers share the big subtrees (Task 19).
            var workers = Environment.ProcessorCount;
            var walkStart = stopwatch.Elapsed;
            var walk = Win32RegistryWalker.WalkParallel(roots, MatchToken, workers, CancellationToken.None);
            var fullScan = stopwatch.Elapsed;

            // The walk leaves out its roots, so the top-level keys are added here.
            var keys = roots.Count + walk.Keys;
            var values = walk.Values;
            var inaccessible = unopened + walk.Inaccessible;
            var firstResult = walk.FirstMatch is { } match ? walkStart + match : (TimeSpan?)null;

            var fullScanSeconds = Math.Round(fullScan.TotalSeconds, 3);
            double? firstResultMilliseconds = firstResult is { } first ? Math.Round(first.TotalMilliseconds, 1) : null;
            var pass = fullScanSeconds <= FullScanBudgetSeconds && firstResultMilliseconds <= FirstResultBudgetMilliseconds;

            var json = ToJson(keys, values, inaccessible, workers, walk.PeakOpenKeys, fullScanSeconds, firstResultMilliseconds, pass);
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
                $"keys {keys}, values {values}, inaccessible {inaccessible}, workers {workers}, peak open keys {walk.PeakOpenKeys}, " +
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

    private static string ToJson(long keys, long values, long inaccessible, int workers, long peakOpenKeys, double fullScanSeconds, double? firstResultMilliseconds, bool pass)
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
            writer.WriteNumber("workers", workers);
            writer.WriteNumber("peakOpenKeys", peakOpenKeys);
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
