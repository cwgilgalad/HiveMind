using System.Globalization;
using HiveMind.Core.Audit;
using HiveMind.Core.Export;
using HiveMind.Core.Journal;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Export;

/// <summary>
/// Exports a key to a file the user picks (IO-01, IO-02): it asks where, runs the export with
/// progress and Cancel (UX-06), journals it as data leaving the registry (spec 7.10) and tells the
/// user what was written and what was left out. The file appears only once it is complete.
/// </summary>
public sealed class ExportViewModel
{
    private const int MaxNameLength = 100;
    private const int MaxSkippedLines = 1_000;

    private readonly ShellServices _services;

    /// <summary>Creates the export flow.</summary>
    /// <param name="services">The registry, the dialogs, the runner, the journal and the notices.</param>
    public ExportViewModel(ShellServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>
    /// Asks for a file and exports to it. Call it on the UI thread. A failed export shows an error
    /// notice; a cancelled one shows nothing. Neither leaves a file behind or touches an old one.
    /// </summary>
    /// <param name="scope">What to export.</param>
    /// <param name="kind">The format to write.</param>
    /// <returns>
    /// What was written and left out, or <see langword="null"/> when the user cancelled the dialog or
    /// the export, or when it failed.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is undefined.</exception>
    /// <exception cref="IOException">The file is complete, but the journal couldn't record the export.</exception>
    public Task<ExportResult?> ExportAsync(ExportScope scope, ExportKind kind)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return ExportAsync(scope, FormatOf(kind));
    }

    private async Task<ExportResult?> ExportAsync(ExportScope scope, Format format)
    {
        // Looked up here, on the UI thread: the work below runs on the thread pool.
        var fullPath = PathFormatter.Format(scope.Key, PathFormat.Full);
        var shownPath = RegistryNames.ForDisplay(fullPath);
        var title = Text("Export_Running_Title", shownPath);
        var detail = _services.Localize("Export_Progress_Detail");
        var type = new FileType(_services.Localize(format.LabelKey), format.Extension);

        var destination = await _services.FileDialogs
            .PickSaveFileAsync(SafeFileName(scope.Key.Leaf) + format.Extension, [type]).ConfigureAwait(false);
        if (destination is null)
        {
            return null;
        }

        ExportResult result;
        try
        {
            result = await _services.Operations.RunAsync(
                title,
                (progress, token) => PartialFile.Write(destination, stream =>
                {
                    var written = format.Export(_services.Source, scope, stream, new KeyProgress(progress, title, detail), token);

                    // A cancel that came after the exporter's last check still leaves no file.
                    token.ThrowIfCancellationRequested();
                    return written;
                }),
                toastWhenDone: false).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or RegistrySourceException)
        {
            await _services.Dispatcher.RunAsync(() => _services.Notices.Show(new Notice(
                NoticeSeverity.Error, _services.Localize("Export_Failed_Title"), Text("Export_Failed_Message", shownPath), ex.Message)))
                .ConfigureAwait(false);
            return null;
        }

        var body = new JournalBody(format.JournalKind, Details: JournalDetails(scope, fullPath, format, destination, result));
        await Task.Run(() => _services.Audit.Record(JournalAction.DataMovement, body)).ConfigureAwait(false);
        await _services.Dispatcher.RunAsync(() => ToastResult(result, shownPath, destination)).ConfigureAwait(false);
        return result;
    }

    private void ToastResult(ExportResult result, string shownPath, string destination)
    {
        var title = _services.Localize("Export_Done_Title");
        var skipped = result.Skipped;
        _services.Notices.Toast(skipped.Count == 0
            ? new Notice(
                NoticeSeverity.Success, title, Text("Export_Done_Message", result.KeysWritten, result.ValuesWritten, destination))
            : new Notice(
                NoticeSeverity.Warning,
                title,
                Text("Export_DoneSkipped_Message", result.KeysWritten, result.ValuesWritten, skipped.Count, destination),
                ActionLabel: _services.Localize("Export_ShowSkipped_Label"),
                Action: () => ShowSkipped(skipped, shownPath)));
    }

    private void ShowSkipped(IReadOnlyList<SkippedItem> skipped, string shownPath)
    {
        var lines = skipped.Take(MaxSkippedLines).Select(SkippedLine).ToList();
        if (skipped.Count > MaxSkippedLines)
        {
            lines.Add(Text("Export_SkippedMore_Line", skipped.Count - MaxSkippedLines));
        }

        _services.Notices.Show(new Notice(
            NoticeSeverity.Warning,
            _services.Localize("Export_Skipped_Title"),
            Text("Export_Skipped_Message", shownPath, skipped.Count),
            string.Join(Environment.NewLine, lines)));
    }

    private string SkippedLine(SkippedItem item)
    {
        var key = RegistryNames.ForDisplay(PathFormatter.Format(item.Key, PathFormat.Full));
        return item.ValueName switch
        {
            null => Text("Export_SkippedKey_Line", key, item.Reason),
            "" => Text("Export_SkippedValue_Line", key, _services.Localize("Values_DefaultName"), item.Reason),
            var name => Text("Export_SkippedValue_Line", key, RegistryNames.ForDisplay(name), item.Reason),
        };
    }

    private string Text(string key, params object[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, _services.Localize(key), arguments);

    // Journal data, not UI text, so it is fixed English. It names no value and holds no value data.
    private static Dictionary<string, string> JournalDetails(
        ExportScope scope, string fullPath, Format format, string destination, ExportResult result)
    {
        var extent = scope switch
        {
            { ValueNames: not null } => " (selected values)",
            { IncludeSubkeys: true } => " (with subkeys)",
            _ => " (this key only)",
        };
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["scope"] = fullPath + extent,
            ["view"] = scope.Bitness == RegistryBitness.Bits32 ? "32-bit" : "64-bit",
            ["format"] = format.JournalFormat,
            ["destination"] = destination,
            ["keys"] = result.KeysWritten.ToString(CultureInfo.InvariantCulture),
            ["values"] = result.ValuesWritten.ToString(CultureInfo.InvariantCulture),
            ["skipped"] = result.Skipped.Count.ToString(CultureInfo.InvariantCulture),
        };
    }

    // A file name Windows takes, from a key name. The characters are a fixed list, because
    // Path.GetInvalidFileNameChars gives another one on Linux.
    private static string SafeFileName(string keyName)
    {
        var name = Shorten(string.Concat(keyName.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c)));
        if (name.Length == 0)
        {
            return "Export";
        }

        return IsDeviceName(name) ? Shorten("_" + name) : name;
    }

    // Cuts a name to the longest allowed, never through a surrogate pair, and drops the trailing dots
    // and spaces Windows would drop.
    private static string Shorten(string name)
    {
        if (name.Length > MaxNameLength)
        {
            var splitsPair = char.IsSurrogatePair(name[MaxNameLength - 1], name[MaxNameLength]);
            name = name[..(splitsPair ? MaxNameLength - 1 : MaxNameLength)];
        }

        return name.TrimEnd('.', ' ');
    }

    // CON, PRN, AUX, NUL, COM1 to COM9 and LPT1 to LPT9 name devices, whatever follows a dot.
    private static bool IsDeviceName(string name)
    {
        var stem = name.Split('.', 2)[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && stem[..3] is "COM" or "LPT" && stem[3] is >= '1' and <= '9');
    }

    private static Format FormatOf(ExportKind kind) => kind switch
    {
        ExportKind.RegFile5 => RegFile(RegFileFormat.Regedit5, "Export_FileType_RegFile5", "REGEDIT5"),
        ExportKind.RegFile4 => RegFile(RegFileFormat.Regedit4, "Export_FileType_RegFile4", "REGEDIT4"),
        ExportKind.Csv => Tabular(TabularFormat.Csv, ".csv", "Export_FileType_Csv", AuditKinds.ExportCsv, "CSV"),
        ExportKind.Json => Tabular(TabularFormat.Json, ".json", "Export_FileType_Json", AuditKinds.ExportJson, "JSON"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The export kind is not one HiveMind knows."),
    };

    private static Format RegFile(RegFileFormat format, string labelKey, string journalFormat) => new(
        ".reg",
        labelKey,
        AuditKinds.ExportRegFile,
        journalFormat,
        (source, scope, stream, progress, token) => new RegFileExporter(source).Export(scope, format, stream, progress, token));

    private static Format Tabular(TabularFormat format, string extension, string labelKey, string journalKind, string journalFormat) => new(
        extension,
        labelKey,
        journalKind,
        journalFormat,
        (source, scope, stream, progress, token) => new TabularExporter(source).Export(scope, format, stream, progress, token));

    // What a kind stands for: its file type, its journal record and its exporter.
    private sealed record Format(
        string Extension,
        string LabelKey,
        string JournalKind,
        string JournalFormat,
        Func<IRegistrySource, ExportScope, Stream, IProgress<ExportProgress>, CancellationToken, ExportResult> Export);

    // Passes the exporter's progress on at once, on the thread that reports it. Progress<T> would
    // post each report to the thread pool, where they can arrive out of order (R156).
    private sealed class KeyProgress(IProgress<OperationProgress> runner, string title, string detail) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value)
        {
            var key = RegistryNames.ForDisplay(PathFormatter.Format(value.Current, PathFormat.Full));
            runner.Report(new OperationProgress(title, null, string.Format(CultureInfo.CurrentCulture, detail, value.KeysVisited, key)));
        }
    }
}
