using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Windows.Win32.System.Registry;

namespace HiveMind.Benchmarks;

/// <summary>
/// The Phase 0 budget checks (spec section 12.1). Both are informational: they exit 0 whether or
/// not the budgets are met.
/// <list type="bullet">
/// <item><see cref="Run"/> walks the live registry, reading only: every top-level key of
/// <c>HKLM</c> except <c>SAM</c> and <c>SECURITY</c>, and every top-level key of <c>HKU</c>, in one
/// <see cref="Win32RegistryWalker.WalkParallel"/> with a worker per processor. It then times
/// expanding a key with 10,000 subkeys in a throwaway app hive, never the live registry.</item>
/// <item><see cref="RunStartup"/> starts the published app and times it to its first window, then
/// samples its working set.</item>
/// </list>
/// </summary>
internal static class BudgetCheck
{
    private const string MatchToken = "tls";
    private const int FullScanBudgetSeconds = 20;
    private const int FirstResultBudgetMilliseconds = 250;

    // Expanding a key: the first screenful of names, then all of them.
    private const int ExpandFirstRows = 100;
    private const int ExpandFirstRowsBudgetMilliseconds = 150;
    private const int ExpandCompleteBudgetMilliseconds = 500;
    private const int ExpandRuns = 5;

    // Cold start (ReadyToRun) and memory.
    private const int ColdStartBudgetMilliseconds = 1500;
    private const int WorkingSetBudgetMegabytes = 300;
    private const double BytesPerMegabyte = 1024 * 1024;
    private static readonly TimeSpan _windowTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _settleTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan _exitGrace = TimeSpan.FromSeconds(10);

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

            // After the scan, so building the fixture never overlaps the timed walk.
            var expand = MeasureExpand();

            var json = ToJson(keys, values, inaccessible, workers, walk.PeakOpenKeys, fullScanSeconds, firstResultMilliseconds, pass, expand);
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
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"expand {expand.SubKeys} subkeys, {ExpandRuns} runs from a freshly opened key: " +
                $"first {ExpandFirstRows} names median {expand.FirstRows.Median} ms, max {expand.FirstRows.Max} ms (budget {ExpandFirstRowsBudgetMilliseconds} ms); " +
                $"all names median {expand.Complete.Median} ms, max {expand.Complete.Max} ms (budget {ExpandCompleteBudgetMilliseconds} ms)"));
            Console.WriteLine(expand.Pass ? "expand PASS" : "expand FAIL");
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
    /// Starts the app at <paramref name="appPath"/> <paramref name="runs"/> times, one after another,
    /// from its own folder. Each run is timed from the start to the moment the app is waiting for
    /// input and has a main window. The working set is sampled <see cref="_settleTime"/> later, then
    /// the window is closed; the app is killed only if it is still running
    /// <see cref="_exitGrace"/> after that.
    /// </summary>
    /// <param name="appPath">The published app, <c>HiveMind.exe</c>.</param>
    /// <param name="runs">How many times to start it.</param>
    /// <param name="outputPath">Where to write the JSON report, or null for the console.</param>
    /// <returns>Always 0: the check is informational.</returns>
    public static int RunStartup(string appPath, int runs, string? outputPath)
    {
        var app = Path.GetFullPath(appPath);
        var samples = new List<StartupSample>(runs);
        if (!File.Exists(app))
        {
            Console.WriteLine($"startup: {app} does not exist; nothing was measured.");
        }
        else
        {
            for (var run = 1; run <= runs; run++)
            {
                if (StartOnce(app, run) is { } sample)
                {
                    samples.Add(sample);
                }
            }
        }

        RunSummary? coldStart = samples.Count > 0 ? RunSummary.Of([.. samples.Select(s => s.Ready.TotalMilliseconds)]) : null;
        RunSummary? workingSet = samples.Count > 0 ? RunSummary.Of([.. samples.Select(s => s.WorkingSet / BytesPerMegabyte)]) : null;
        RunSummary? peakWorkingSet = samples.Count > 0 ? RunSummary.Of([.. samples.Select(s => s.PeakWorkingSet / BytesPerMegabyte)]) : null;
        var closedCleanly = samples.Count(s => s.ClosedCleanly);
        var pass = samples.Count == runs
            && coldStart?.Max <= ColdStartBudgetMilliseconds
            && workingSet?.Max <= WorkingSetBudgetMegabytes;

        var json = StartupJson(app, runs, samples.Count, closedCleanly, coldStart, workingSet, peakWorkingSet, pass);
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

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"startup {samples.Count} of {runs} runs measured, {closedCleanly} closed cleanly; " +
            $"cold start {Describe(coldStart, "ms")} (budget {ColdStartBudgetMilliseconds} ms); " +
            $"working set {Describe(workingSet, "MB")} (budget {WorkingSetBudgetMegabytes} MB)"));
        Console.WriteLine(pass ? "startup PASS" : "startup FAIL");
        return 0;
    }

    private static string Describe(RunSummary? summary, string unit) => summary is { } value
        ? string.Create(CultureInfo.InvariantCulture, $"first {value.First} {unit}, median {value.Median} {unit}, max {value.Max} {unit}")
        : "not measured";

    /// <returns>The run's measurements, or null if the app never showed a window or exited early.</returns>
    private static StartupSample? StartOnce(string app, int run)
    {
        var info = new ProcessStartInfo(app) { WorkingDirectory = Path.GetDirectoryName(app)!, UseShellExecute = false };
        var start = Stopwatch.GetTimestamp();
        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Win32Exception ex)
        {
            Console.WriteLine($"startup run {run}: did not start ({ex.Message})");
            return null;
        }

        if (process is null)
        {
            Console.WriteLine($"startup run {run}: did not start");
            return null;
        }

        using (process)
        {
            var closedCleanly = false;
            try
            {
                if (WaitForWindow(process, start) is not { } ready)
                {
                    Console.WriteLine(process.HasExited
                        ? $"startup run {run}: exited with code 0x{process.ExitCode:X8} before it showed a window"
                        : $"startup run {run}: no main window within {_windowTimeout.TotalSeconds:F0} s");
                    return null;
                }

                Thread.Sleep(_settleTime);
                process.Refresh();
                if (process.HasExited)
                {
                    Console.WriteLine($"startup run {run}: exited with code 0x{process.ExitCode:X8} before its working set was sampled");
                    return null;
                }

                var workingSet = process.WorkingSet64;
                var peakWorkingSet = process.PeakWorkingSet64;
                closedCleanly = Close(process) && process.ExitCode == 0;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"startup run {run}: window after {ready.TotalMilliseconds:F1} ms, working set {workingSet / BytesPerMegabyte:F1} MB " +
                    $"(peak {peakWorkingSet / BytesPerMegabyte:F1} MB), {(closedCleanly ? "closed cleanly" : "did not close cleanly")}"));
                return new StartupSample(ready, workingSet, peakWorkingSet, closedCleanly);
            }
            finally
            {
                if (!closedCleanly)
                {
                    _ = Close(process);
                }
            }
        }
    }

    /// <returns>The time from <paramref name="start"/> to a main window, or null if none came.</returns>
    private static TimeSpan? WaitForWindow(Process process, long start)
    {
        try
        {
            _ = process.WaitForInputIdle(_windowTimeout);
        }
        catch (InvalidOperationException)
        {
            // It has no message loop yet, or it has exited. The poll below tells which.
        }

        while (Stopwatch.GetElapsedTime(start) < _windowTimeout)
        {
            process.Refresh();
            if (process.HasExited)
            {
                return null;
            }

            if (process.MainWindowHandle != IntPtr.Zero)
            {
                return Stopwatch.GetElapsedTime(start);
            }

            Thread.Sleep(10);
        }

        return null;
    }

    /// <summary>
    /// Asks the app to close its window and waits <see cref="_exitGrace"/>; kills it, and anything it
    /// started, only if it is still running then.
    /// </summary>
    /// <returns>True if it exited without being killed.</returns>
    private static bool Close(Process process)
    {
        if (process.HasExited)
        {
            return true;
        }

        _ = process.CloseMainWindow();
        if (process.WaitForExit(_exitGrace))
        {
            return true;
        }

        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return false;
    }

    private static string StartupJson(string app, int runs, int measured, int closedCleanly, RunSummary? coldStart, RunSummary? workingSet, RunSummary? peakWorkingSet, bool pass)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("machine", Environment.MachineName);
            writer.WriteString("osVersion", Environment.OSVersion.Version.ToString());
            writer.WriteNumber("processorCount", Environment.ProcessorCount);
            writer.WriteString("app", app);
            writer.WriteNumber("runs", runs);
            writer.WriteNumber("measured", measured);
            writer.WriteNumber("closedCleanly", closedCleanly);
            WriteSummary(writer, "coldStartMilliseconds", coldStart);
            WriteSummary(writer, "workingSetMegabytes", workingSet);
            WriteSummary(writer, "peakWorkingSetMegabytes", peakWorkingSet);
            writer.WriteStartObject("budgets");
            writer.WriteNumber("coldStartMilliseconds", ColdStartBudgetMilliseconds);
            writer.WriteNumber("workingSetMegabytes", WorkingSetBudgetMegabytes);
            writer.WriteEndObject();
            writer.WriteBoolean("pass", pass);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteSummary(Utf8JsonWriter writer, string propertyName, RunSummary? summary)
    {
        if (summary is { } value)
        {
            value.WriteTo(writer, propertyName);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    /// <summary>The first, median and largest of a set of measurements, rounded to 0.1.</summary>
    internal readonly record struct RunSummary(double First, double Median, double Max)
    {
        public static RunSummary Of(IReadOnlyList<double> runs)
        {
            ArgumentOutOfRangeException.ThrowIfZero(runs.Count);
            var sorted = runs.Order().ToArray();
            var middle = sorted.Length / 2;
            var median = sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
            return new RunSummary(Math.Round(runs[0], 1), Math.Round(median, 1), Math.Round(sorted[^1], 1));
        }

        public void WriteTo(Utf8JsonWriter writer, string propertyName)
        {
            writer.WriteStartObject(propertyName);
            writer.WriteNumber("first", First);
            writer.WriteNumber("median", Median);
            writer.WriteNumber("max", Max);
            writer.WriteEndObject();
        }
    }

    /// <summary>
    /// Times expanding the wide fixture's key, as a tree view would: open the key, then list its
    /// subkey names as strings. Each run is timed from just before the open, to the
    /// <see cref="ExpandFirstRows"/>th name and to the last. Every run opens the key anew. It passes
    /// when every run lists every name within both budgets.
    /// </summary>
    private static ExpandResult MeasureExpand()
    {
        using var hive = Program.CreateWideFixtureHive();
        var firstRows = new List<double>(ExpandRuns);
        var complete = new List<double>(ExpandRuns);
        var fewest = int.MaxValue;
        for (var run = 0; run < ExpandRuns; run++)
        {
            var start = Stopwatch.GetTimestamp();
            using var key = Win32RegistryWalker.TryOpenSubKey(hive.Root, Program.WideKeyName)
                ?? throw new InvalidOperationException("The wide fixture's key would not open.");
            var names = new List<string>();
            TimeSpan? first = null;
            foreach (var name in Win32RegistryWalker.EnumerateSubKeyNames(key))
            {
                names.Add(name);
                if (names.Count == ExpandFirstRows)
                {
                    first = Stopwatch.GetElapsedTime(start);
                }
            }

            var all = Stopwatch.GetElapsedTime(start);
            firstRows.Add((first ?? all).TotalMilliseconds);
            complete.Add(all.TotalMilliseconds);
            fewest = Math.Min(fewest, names.Count);
        }

        var firstSummary = RunSummary.Of(firstRows);
        var completeSummary = RunSummary.Of(complete);
        var pass = fewest == Program.WideSubKeyCount
            && firstSummary.Max <= ExpandFirstRowsBudgetMilliseconds
            && completeSummary.Max <= ExpandCompleteBudgetMilliseconds;
        return new ExpandResult(fewest, firstSummary, completeSummary, pass);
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

    private static string ToJson(long keys, long values, long inaccessible, int workers, long peakOpenKeys, double fullScanSeconds, double? firstResultMilliseconds, bool pass, ExpandResult expand)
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
            writer.WriteNumber("expandFirstRowsMilliseconds", ExpandFirstRowsBudgetMilliseconds);
            writer.WriteNumber("expandCompleteMilliseconds", ExpandCompleteBudgetMilliseconds);
            writer.WriteEndObject();

            // The full scan and first result decide "pass", as before; the expand has its own.
            writer.WriteBoolean("pass", pass);

            writer.WriteStartObject("expand");
            writer.WriteNumber("subKeys", expand.SubKeys);
            writer.WriteNumber("runs", ExpandRuns);
            writer.WriteNumber("firstRows", ExpandFirstRows);
            expand.FirstRows.WriteTo(writer, "firstRowsMilliseconds");
            expand.Complete.WriteTo(writer, "completeMilliseconds");
            writer.WriteBoolean("pass", expand.Pass);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <param name="SubKeys">The fewest names any run listed; the fixture has 10,000.</param>
    /// <param name="FirstRows">Milliseconds to the first 100 names.</param>
    /// <param name="Complete">Milliseconds to the last name.</param>
    /// <param name="Pass">True if every run listed every name within both budgets.</param>
    private sealed record ExpandResult(int SubKeys, RunSummary FirstRows, RunSummary Complete, bool Pass);

    /// <param name="Ready">From the start to a main window, with the app waiting for input.</param>
    /// <param name="WorkingSet">Bytes, sampled two seconds after <paramref name="Ready"/>.</param>
    /// <param name="PeakWorkingSet">The largest working set up to that sample, in bytes.</param>
    /// <param name="ClosedCleanly">True if it exited with code 0 after its window was closed, unkilled.</param>
    private sealed record StartupSample(TimeSpan Ready, long WorkingSet, long PeakWorkingSet, bool ClosedCleanly);
}
