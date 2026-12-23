using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Values;

/// <summary>
/// The value list (VIEW-01): the selected key's values, decoded (VIEW-03), filtered as the user
/// types (VIEW-02) and sorted by any column, with the columns of Simple or Expert mode (VIEW-06).
/// Values are read and decoded on the thread pool, and their rows arrive at most
/// <see cref="BatchSize"/> at a time, so a key of tens of thousands of values never blocks the UI
/// thread (R72, R150).
/// </summary>
/// <remarks>
/// Call every member on the UI thread. The source and the resolver are only ever called on the
/// thread pool, and every change to <see cref="Rows"/> and to a property during a load is posted to
/// the UI thread through <see cref="IUiDispatcher"/>. Every text the list shows comes through the
/// localize function, which it calls on the UI thread only (R122, R128). SAM and SECURITY are never
/// read (SEC-06).
/// </remarks>
public sealed class ValueListViewModel : ObservableObject
{
    /// <summary>The most rows one UI-thread action adds to <see cref="Rows"/> (R150).</summary>
    public const int BatchSize = 256;

    /// <summary>
    /// The most characters a Data or Decoded cell shows (R150 as amended). Longer text is cut there
    /// and worded with <c>Values_Shortened</c>; the filter still matches the whole text. A 64 KiB
    /// binary preview is about 196,000 characters of hex, far wider than any column, and a row's
    /// screen-reader name would speak all of it.
    /// </summary>
    public const int CellTextLimit = 1_024;

    private static readonly ReadOnlyCollection<ValueColumn> _simpleColumns =
        Array.AsReadOnly([ValueColumn.Name, ValueColumn.Type, ValueColumn.Data]);

    // The Note column waits for the guide's notes (GUIDE-07, M4), so no mode shows it in M1.
    private static readonly ReadOnlyCollection<ValueColumn> _expertColumns = Array.AsReadOnly(
        [ValueColumn.Name, ValueColumn.Type, ValueColumn.Data, ValueColumn.Decoded, ValueColumn.Size, ValueColumn.LastWrite]);

    private readonly IRegistrySource _source;
    private readonly IUiDispatcher _dispatcher;
    private readonly IIndirectStringResolver? _resolver;
    private readonly Func<string, string> _localize;

    // Guards the load generation and its cancellation, which a load reads after its awaits.
    private readonly Lock _gate = new();
    private int _generation;
    private CancellationTokenSource? _cancellation;

    // The rest is read and written on the UI thread only. _all is every row in sort order and _view
    // the rows the filter lets through; both are replaced, never changed in place.
    private IReadOnlyList<ValueEntry> _entries = [];
    private List<ValueRowViewModel> _all = [];
    private List<ValueRowViewModel> _view = [];
    private int _shown;
    private int _viewVersion;
    private bool _loaded;
    private string? _noValuesText;
    private string _filterText = string.Empty;
    private ValueColumn _sortColumn = ValueColumn.Name;
    private bool _sortDescending;
    private UiMode _mode = UiMode.Simple;
    private ValueRowViewModel? _selected;
    private string? _emptyStateText;
    private Notice? _loadProblem;

    /// <summary>Creates an empty list, in Simple mode, sorted by name.</summary>
    /// <param name="source">Where the values come from.</param>
    /// <param name="dispatcher">The UI thread, the only thread that changes rows.</param>
    /// <param name="resolver">
    /// Resolves indirect strings (those starting with <c>@</c>), on the thread pool; with none, they
    /// are shown raw and noted as not resolved.
    /// </param>
    /// <param name="localize">
    /// Looks a <c>.resw</c> key up; every text the list shows comes through it (R122, R128).
    /// </param>
    public ValueListViewModel(
        IRegistrySource source, IUiDispatcher dispatcher, IIndirectStringResolver? resolver, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localize);
        _source = source;
        _dispatcher = dispatcher;
        _resolver = resolver;
        _localize = localize;
    }

    /// <summary>
    /// The rows shown, in sort order: the default value's row first, always (R150), then the values
    /// the filter lets through.
    /// </summary>
    public ObservableCollection<ValueRowViewModel> Rows { get; } = [];

    /// <summary>
    /// The key's values as the source listed them, without the placeholder row and whatever the
    /// filter: every count the list shows is a count of these (R150).
    /// </summary>
    public IReadOnlyList<ValueEntry> Entries
    {
        get => _entries;
        private set => SetProperty(ref _entries, value);
    }

    /// <summary>
    /// Shows only the rows whose name or data contains this text, ignoring case. Empty shows every row.
    /// </summary>
    public string FilterText
    {
        get => _filterText;
        set
        {
            if (SetProperty(ref _filterText, value ?? string.Empty))
            {
                ShowView();
            }
        }
    }

    /// <summary>The column the rows are sorted by; ties go by name.</summary>
    public ValueColumn SortColumn
    {
        get => _sortColumn;
        set
        {
            if (SetProperty(ref _sortColumn, value))
            {
                Resort();
            }
        }
    }

    /// <summary>Whether the rows are sorted from last to first. The default row stays first either way.</summary>
    public bool SortDescending
    {
        get => _sortDescending;
        set
        {
            if (SetProperty(ref _sortDescending, value))
            {
                Resort();
            }
        }
    }

    /// <summary>
    /// Simple or Expert mode, which picks <see cref="VisibleColumns"/>. A sort by a column the new
    /// mode hides goes back to sorting by name, from first to last.
    /// </summary>
    public UiMode Mode
    {
        get => _mode;
        set
        {
            if (!SetProperty(ref _mode, value))
            {
                return;
            }

            OnPropertyChanged(nameof(VisibleColumns));

            // A sort the user can no longer see or change would leave the rows in an order nothing explains.
            if (!VisibleColumns.Contains(_sortColumn))
            {
                SetProperty(ref _sortColumn, ValueColumn.Name, nameof(SortColumn));
                SetProperty(ref _sortDescending, false, nameof(SortDescending));
                Resort();
            }
        }
    }

    /// <summary>
    /// The columns the view shows, in order: name, type and data in Simple mode, and decoded, size and
    /// last write too in Expert mode (VIEW-06). The Note column is never shown in M1.
    /// </summary>
    public IReadOnlyList<ValueColumn> VisibleColumns => _mode == UiMode.Expert ? _expertColumns : _simpleColumns;

    /// <summary>
    /// The Last write column header's tooltip, which says the time is the key's, since Windows keeps
    /// no time for each value.
    /// </summary>
    public string LastWriteTooltip => _localize("Values_Column_LastWrite_Tooltip");

    /// <summary>
    /// The selected row, or <see langword="null"/> when none is. A filter that hides it, or a new
    /// load, clears it.
    /// </summary>
    public ValueRowViewModel? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>
    /// What the view says in place of, or below, the rows: that the key has no values, or that the
    /// filter hides them all (R150). <see langword="null"/> when there is nothing to say, while a key
    /// loads, and when <see cref="LoadProblem"/> says what went wrong.
    /// </summary>
    public string? EmptyStateText
    {
        get => _emptyStateText;
        private set => SetProperty(ref _emptyStateText, value);
    }

    /// <summary>
    /// Why the key's values aren't shown: it can't be read, it is gone, Windows reported an error, or
    /// it is in SAM or SECURITY. <see langword="null"/> when the values loaded or are loading.
    /// </summary>
    public Notice? LoadProblem
    {
        get => _loadProblem;
        private set => SetProperty(ref _loadProblem, value);
    }

    /// <summary>
    /// Shows the key's values in place of the last key's. The list empties at once, and the rows
    /// arrive once the values are read and decoded. A newer load ends this one quietly. A key that
    /// can't be read sets <see cref="LoadProblem"/> instead of throwing.
    /// </summary>
    /// <param name="key">The key whose values to show.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="keyLastWrite">The key's last write time, which every row shows as its own.</param>
    /// <param name="cancellationToken">Stops the load; the list stays empty.</param>
    /// <returns>A task that completes once every row is shown, or the load ended.</returns>
    public async Task LoadAsync(
        RegistryPath key, RegistryBitness bitness, DateTimeOffset? keyLastWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await LoadCoreAsync(key, bitness, keyLastWrite, quiet: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the key's values again in place, after a change made outside HiveMind (NAV-09). The old
    /// rows stay until the new ones arrive; then the value that was selected is selected again by
    /// name. Otherwise as <see cref="LoadAsync"/>. Call it on the UI thread.
    /// </summary>
    /// <param name="key">The key whose values to read again.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="keyLastWrite">The key's last write time, which every row shows as its own.</param>
    /// <param name="cancellationToken">Stops the reload; the old rows stay.</param>
    /// <returns>A task that completes once every row is shown and the selection is back, or the reload ended.</returns>
    public async Task ReloadAsync(
        RegistryPath key, RegistryBitness bitness, DateTimeOffset? keyLastWrite, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        await LoadCoreAsync(key, bitness, keyLastWrite, quiet: true, cancellationToken).ConfigureAwait(false);
    }

    // UI thread. A load, or with quiet a reload that keeps the old rows and the selection's name.
    private async Task LoadCoreAsync(
        RegistryPath key, RegistryBitness bitness, DateTimeOffset? keyLastWrite, bool quiet, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Every word the load needs is looked up here, on the UI thread, before the thread pool runs.
        var wording = new Wording(_localize);

        CancellationTokenSource cancellation;
        CancellationTokenSource? previous;
        int generation;
        lock (_gate)
        {
            cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            generation = ++_generation;
            previous = _cancellation;
            _cancellation = cancellation;
        }

        Cancel(previous);

        var token = cancellation.Token;
        try
        {
            // SEC-06: SAM and SECURITY are never read, so the source is never asked.
            if (ProtectedHives.IsProtected(key))
            {
                await ShowAsync(generation, () => ShowProblem(wording.Locked)).ConfigureAwait(false);
                return;
            }

            if (!quiet)
            {
                PostIfCurrent(generation, Clear);
            }

            var column = _sortColumn;
            var descending = _sortDescending;
            var loaded = await Task.Run(
                () => Read(key, bitness, keyLastWrite, wording, column, descending, token), token).ConfigureAwait(false);
            if (!quiet)
            {
                await ShowAsync(generation, () => Show(loaded)).ConfigureAwait(false);
                return;
            }

            // The placeholder default row has no entry and stands for the default value, named "".
            string? selectedName = null;
            await ShowAsync(generation, () =>
            {
                selectedName = _selected is null ? null : _selected.Entry?.Name ?? string.Empty;
                LoadProblem = null;
                Show(loaded);
            }).ConfigureAwait(false);
            if (selectedName is not null)
            {
                await ShowAsync(generation, () =>
                {
                    Selected ??= Rows.FirstOrDefault(
                        row => string.Equals(row.Entry?.Name ?? string.Empty, selectedName, StringComparison.OrdinalIgnoreCase));
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // A newer load cancelled this one; that one owns the list now.
        }
        catch (RegistrySourceException ex)
        {
            var problem = ex.Failure switch
            {
                RegistrySourceFailure.AccessDenied => wording.Denied,
                RegistrySourceFailure.NotFound => wording.NotFound,
                _ => wording.Unavailable,
            };
            await ShowAsync(generation, () => ShowProblem(problem)).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_cancellation, cancellation))
                {
                    _cancellation = null;
                }
            }

            cancellation.Dispose();
        }
    }

    // Thread pool. Reads and decodes the values and makes their rows in sort order. A key with no
    // values has its subkeys counted, for the empty state (R150).
    private Loaded Read(
        RegistryPath key,
        RegistryBitness bitness,
        DateTimeOffset? lastWrite,
        Wording wording,
        ValueColumn column,
        bool descending,
        CancellationToken cancellationToken)
    {
        var entries = _source.ReadValues(key, bitness, cancellationToken);
        var rows = new List<ValueRowViewModel>(entries.Count + 1);
        var hasDefault = false;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(RowFor(entry, ValueDecoder.Decode(entry, _resolver), lastWrite, wording));
            hasDefault |= entry.IsDefault;
        }

        // R150: a key with no default value shows a placeholder row, which is not an entry.
        if (!hasDefault)
        {
            rows.Add(new ValueRowViewModel(
                null,
                wording.DefaultName,
                RegValueType.Sz.Name,
                wording.ValueNotSet,
                wording.ValueNotSet,
                null,
                0,
                lastWrite,
                null,
                false,
                wording.RowJoin));
        }

        string? noValuesText = null;
        if (entries.Count == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            noValuesText = NoValuesText(key, bitness, wording);
        }

        rows.Sort(Order(column, descending));
        return new Loaded(entries, rows, noValuesText, column, descending);
    }

    private static ValueRowViewModel RowFor(ValueEntry entry, DecodedValue decoded, DateTimeOffset? lastWrite, Wording wording)
    {
        var typeName = entry.Type.Name;
        return new ValueRowViewModel(
            entry,
            entry.IsDefault ? wording.DefaultName : RegistryNames.ForDisplay(entry.Name),
            typeName,
            Shorten(decoded.Data, wording),
            decoded.Data,
            decoded.Items is { } items ? Shorten(Summary(items, wording), wording) : ShortenOrNull(decoded.Decoded, wording),
            entry.DataLength,
            lastWrite,
            NoteFor(entry, decoded.NoteKind, typeName, wording),
            decoded.IsMalformed,
            wording.RowJoin);
    }

    // R128: the note is worded from its kind, the entry and the type name; Core's English note is
    // never shown. An unknown type code is shown as hex with no note.
    private static string? NoteFor(ValueEntry entry, ValueNoteKind kind, string typeName, Wording wording) => kind switch
    {
        ValueNoteKind.Malformed => entry.DataLength == 1
            ? Format(wording.MalformedOneByte, typeName)
            : Format(wording.Malformed, typeName, entry.DataLength),
        ValueNoteKind.Truncated => Format(
            wording.Truncated, Math.Min(entry.Preview.Length, ValueEntry.PreviewLimit), entry.DataLength),
        ValueNoteKind.NotResolved => wording.NotResolved,
        ValueNoteKind.NotNulTerminated => wording.NotNulTerminated,
        ValueNoteKind.MissingFinalEmptyString => wording.MissingFinalEmptyString,
        _ => null,
    };

    // R150 as amended: a cell shows at most CellTextLimit characters of its text, never half of a
    // surrogate pair, worded as shortened.
    private static string Shorten(string text, Wording wording)
    {
        if (text.Length <= CellTextLimit)
        {
            return text;
        }

        var cut = char.IsHighSurrogate(text[CellTextLimit - 1]) ? CellTextLimit - 1 : CellTextLimit;
        return Format(wording.Shortened, text[..cut]);
    }

    private static string? ShortenOrNull(string? text, Wording wording) => text is null ? null : Shorten(text, wording);

    // A multi-string's summary, in place of Core's English one (R128).
    private static string Summary(IReadOnlyList<string> items, Wording wording) => items.Count switch
    {
        0 => wording.MultiStringSummaryNone,
        1 => Format(wording.MultiStringSummaryOne, items[0]),
        _ => Format(wording.MultiStringSummary, items.Count, string.Join(" | ", items)),
    };

    // Thread pool. A key that can't be counted, because it went away or can't be queried, has no
    // subkeys worth pointing to.
    private string NoValuesText(RegistryPath key, RegistryBitness bitness, Wording wording)
    {
        int subKeys;
        try
        {
            subKeys = _source.QueryKey(key, bitness).SubKeyCount;
        }
        catch (RegistrySourceException)
        {
            return wording.NoValuesOnly;
        }

        return subKeys switch
        {
            0 => wording.NoValuesOnly,
            1 => wording.NoValuesOneSubkey,
            _ => Format(wording.NoValues, subKeys),
        };
    }

    // UI thread. The read ended: its rows replace the list's, sorted again if the sort changed while
    // the values were read.
    private void Show(Loaded loaded)
    {
        Entries = loaded.Entries;
        _all = loaded.SortColumn == _sortColumn && loaded.SortDescending == _sortDescending
            ? loaded.Rows
            : Sorted(loaded.Rows);
        _noValuesText = loaded.NoValuesText;
        _loaded = true;
        ShowView();
    }

    // UI thread. Empties the list while a key loads.
    private void Clear()
    {
        Entries = [];
        _all = [];
        _noValuesText = null;
        _loaded = false;
        LoadProblem = null;
        ShowView();
    }

    private void ShowProblem(Notice problem)
    {
        Clear();
        LoadProblem = problem;
        UpdateEmptyState();
    }

    private void Resort()
    {
        _all = Sorted(_all);
        ShowView();
    }

    private List<ValueRowViewModel> Sorted(List<ValueRowViewModel> rows)
    {
        var sorted = new List<ValueRowViewModel>(rows);
        sorted.Sort(Order(_sortColumn, _sortDescending));
        return sorted;
    }

    // UI thread. Refills the rows from the filter's view: the first batch now, and each later batch
    // in a posted action of its own, so no action adds more than BatchSize rows (R72, R150). A newer
    // view makes the batches still queued for this one do nothing.
    private void ShowView()
    {
        var filter = _filterText;
        _view = filter.Length == 0 ? _all : _all.FindAll(row => Matches(row, filter));
        if (_selected is not null && !_view.Contains(_selected))
        {
            Selected = null;
        }

        var version = ++_viewVersion;
        _shown = 0;
        Rows.Clear();
        UpdateEmptyState();
        ShowMore(version);
        for (var start = BatchSize; start < _view.Count; start += BatchSize)
        {
            _dispatcher.Post(() => ShowMore(version));
        }
    }

    private void ShowMore(int version)
    {
        if (version != _viewVersion)
        {
            return;
        }

        var end = Math.Min(_shown + BatchSize, _view.Count);
        for (; _shown < end; _shown++)
        {
            Rows.Add(_view[_shown]);
        }
    }

    // The whole data, not the shortened cell, so text past CellTextLimit still matches.
    private static bool Matches(ValueRowViewModel row, string filter) =>
        row.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || row.FullData.Contains(filter, StringComparison.OrdinalIgnoreCase);

    // UI thread. R150: the counts are counts of Entries, and a count of one has its own wording.
    private void UpdateEmptyState()
    {
        if (LoadProblem is not null || !_loaded)
        {
            EmptyStateText = null;
        }
        else if (Entries.Count == 0)
        {
            EmptyStateText = _noValuesText;
        }
        else if (_view.Count > 0)
        {
            EmptyStateText = null;
        }
        else
        {
            EmptyStateText = Entries.Count == 1
                ? Format(_localize("Values_NoMatchesOne"), _filterText)
                : Format(_localize("Values_NoMatches"), _filterText, Entries.Count);
        }
    }

    // R150: the default row is first whatever the column and direction. Ties go by name, from first
    // to last, so the order is the same however the rows arrived.
    private static Comparison<ValueRowViewModel> Order(ValueColumn column, bool descending) => (a, b) =>
    {
        if (a.IsDefault != b.IsDefault)
        {
            return a.IsDefault ? -1 : 1;
        }

        var order = column switch
        {
            ValueColumn.Name => ByName(a, b),
            ValueColumn.Type => StringComparer.OrdinalIgnoreCase.Compare(a.TypeName, b.TypeName),
            ValueColumn.Data => StringComparer.OrdinalIgnoreCase.Compare(a.Data, b.Data),
            ValueColumn.Decoded => StringComparer.OrdinalIgnoreCase.Compare(a.Decoded, b.Decoded),
            ValueColumn.Size => a.Size.CompareTo(b.Size),
            ValueColumn.LastWrite => Nullable.Compare(a.LastWrite, b.LastWrite),
            ValueColumn.Note => StringComparer.OrdinalIgnoreCase.Compare(a.Note, b.Note),
            _ => 0,
        };
        if (order != 0)
        {
            return descending ? -Math.Sign(order) : order;
        }

        return ByName(a, b);
    };

    // The tree's order, ignoring case; names that differ only in case, which one key can't hold, by
    // their characters.
    private static int ByName(ValueRowViewModel a, ValueRowViewModel b)
    {
        var order = StringComparer.OrdinalIgnoreCase.Compare(a.RawName, b.RawName);
        return order != 0 ? order : string.CompareOrdinal(a.RawName, b.RawName);
    }

    private static string Format(string format, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);

    // Posts a change that runs only if no newer load came first.
    private void PostIfCurrent(int generation, Action change) =>
        _dispatcher.Post(() =>
        {
            if (IsCurrent(generation))
            {
                change();
            }
        });

    // Posts a change that runs only if no newer load came first, and completes once it and every
    // batch it posted have run, so a load ends once its rows are shown.
    private Task ShowAsync(int generation, Action change)
    {
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            Exception? failure = null;
            try
            {
                if (IsCurrent(generation))
                {
                    change();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            _dispatcher.Post(() =>
            {
                if (failure is null)
                {
                    shown.SetResult();
                }
                else
                {
                    shown.SetException(failure);
                }
            });
        });
        return shown.Task;
    }

    private bool IsCurrent(int generation)
    {
        lock (_gate)
        {
            return _generation == generation;
        }
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Its load already ended and disposed it.
        }
    }

    // What a read found, and the sort its rows are in.
    private sealed record Loaded(
        IReadOnlyList<ValueEntry> Entries,
        List<ValueRowViewModel> Rows,
        string? NoValuesText,
        ValueColumn SortColumn,
        bool SortDescending);

    // Every word a load shows, looked up on the UI thread when the load starts, so the thread pool
    // never calls the localize function.
    private sealed class Wording(Func<string, string> localize)
    {
        public string DefaultName { get; } = localize("Values_DefaultName");

        public string ValueNotSet { get; } = localize("Values_ValueNotSet");

        public string NoValues { get; } = localize("Values_NoValues");

        public string NoValuesOneSubkey { get; } = localize("Values_NoValuesOneSubkey");

        public string NoValuesOnly { get; } = localize("Values_NoValuesOnly");

        public string Malformed { get; } = localize("Values_Note_Malformed");

        public string MalformedOneByte { get; } = localize("Values_Note_MalformedOneByte");

        public string Truncated { get; } = localize("Values_Note_Truncated");

        public string NotResolved { get; } = localize("Values_Note_NotResolved");

        public string NotNulTerminated { get; } = localize("Values_Note_NotNulTerminated");

        public string MissingFinalEmptyString { get; } = localize("Values_Note_MissingFinalEmptyString");

        public string MultiStringSummary { get; } = localize("Values_MultiStringSummary");

        public string MultiStringSummaryOne { get; } = localize("Values_MultiStringSummaryOne");

        public string MultiStringSummaryNone { get; } = localize("Values_MultiStringSummaryNone");

        public string RowJoin { get; } = localize("Values_Row_Join");

        public string Shortened { get; } = localize("Values_Shortened");

        public Notice Denied { get; } = new(
            NoticeSeverity.Warning, localize("Values_Denied_Title"), localize("Values_Denied_Message"));

        public Notice NotFound { get; } = new(
            NoticeSeverity.Warning, localize("Values_NotFound_Title"), localize("Values_NotFound_Message"));

        public Notice Unavailable { get; } = new(
            NoticeSeverity.Warning, localize("Values_Unavailable_Title"), localize("Values_Unavailable_Message"));

        public Notice Locked { get; } = new(
            NoticeSeverity.Warning, localize("Values_Locked_Title"), localize("Values_Locked_Message"));
    }
}
