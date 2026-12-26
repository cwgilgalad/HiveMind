using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tree;

/// <summary>
/// The registry tree (NAV-01): a flat list of the visible rows, which a virtualized view draws.
/// Keys are listed lazily, on the thread pool, and arrive in sorted batches, so expanding never
/// blocks the UI thread (R72). Only rows the view shows are queried for flags and badges.
/// </summary>
/// <remarks>
/// Call every member on the UI thread, except <see cref="RevealAsync"/>, which any thread may call.
/// The source is only ever called on the thread pool, and every
/// change to <see cref="Rows"/> and to a row is posted to the UI thread through
/// <see cref="IUiDispatcher"/> (R72). SAM and SECURITY are never listed or queried (SEC-06).
/// </remarks>
public sealed class TreeViewModel : ObservableObject
{
    /// <summary>How many rows are posted to the UI thread at a time while a key is listed.</summary>
    public const int BatchSize = 256;

    /// <summary>The most keys expand-all-below lists when the setting is below 1 (R147).</summary>
    public const int DefaultExpandAllLimit = 10_000;

    private readonly IRegistrySource _source;
    private readonly IUiDispatcher _dispatcher;
    private readonly RegistryBitness _bitness;
    private readonly Func<string, string> _localize;

    // Guards each row's Generation, Cancellation and Listed, which the thread pool reads too.
    private readonly Lock _gate = new();
    private TreeRowViewModel? _selected;
    private bool _showTimestamps;
    private int _expandAllLimit;

    /// <summary>Creates the tree, with one collapsed row for each of the source's roots.</summary>
    /// <param name="source">Where the keys come from.</param>
    /// <param name="dispatcher">The UI thread, the only thread that changes rows.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="expandAllLimit">
    /// The most keys expand-all-below lists; below 1 means <see cref="DefaultExpandAllLimit"/> (R147).
    /// </param>
    /// <param name="localize">
    /// Looks a <c>.resw</c> key up; every text the tree shows comes through it (R122, R149).
    /// </param>
    public TreeViewModel(
        IRegistrySource source, IUiDispatcher dispatcher, RegistryBitness bitness, int expandAllLimit, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localize);
        _source = source;
        _dispatcher = dispatcher;
        _bitness = bitness;
        _localize = localize;
        ExpandAllLimit = expandAllLimit;

        // Roots is the source's fixed list of root keys: reading it does not touch the registry.
        Rows = new ObservableCollection<TreeRowViewModel>(
            source.Roots.Select(root => new TreeRowViewModel(RegistryPath.ForRoot(root), null, localize)));
    }

    /// <summary>The visible rows, in order: each expanded key is followed by its subkeys' rows.</summary>
    public ObservableCollection<TreeRowViewModel> Rows { get; }

    /// <summary>
    /// The most keys <see cref="ExpandAllBelowAsync"/> lists; setting it below 1 means
    /// <see cref="DefaultExpandAllLimit"/> (R147). A walk under way keeps the limit it started with.
    /// </summary>
    public int ExpandAllLimit
    {
        get => _expandAllLimit;
        set => _expandAllLimit = value < 1 ? DefaultExpandAllLimit : value;
    }

    /// <summary>The selected row, or <see langword="null"/> when none is.</summary>
    public TreeRowViewModel? Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value);
    }

    /// <summary>Whether the view shows each key's last write time beside it (VIEW-08).</summary>
    public bool ShowTimestamps
    {
        get => _showTimestamps;
        set => SetProperty(ref _showTimestamps, value);
    }

    /// <summary>
    /// Lists the key's subkeys below its row. Rows arrive <see cref="BatchSize"/> at a time, sorted
    /// with <see cref="StringComparer.OrdinalIgnoreCase"/>. A key that can't be read shows a lock; a
    /// key that is gone is removed. A newer expand or collapse of the same row ends this one quietly.
    /// </summary>
    /// <param name="row">The row to expand.</param>
    /// <param name="cancellationToken">Stops the listing; the row collapses again.</param>
    /// <returns>A task that completes when the listing ends.</returns>
    public Task ExpandAsync(TreeRowViewModel row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ListAsync(row, refresh: false, cancellationToken);
    }

    /// <summary>Removes the rows below the key's row, and stops any listing of it.</summary>
    /// <param name="row">The row to collapse.</param>
    public void Collapse(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Supersede(row);
        _dispatcher.Post(() => ShowCollapsed(row));
    }

    /// <summary>
    /// Expands the path's ancestors and selects its row. If part of the path is missing or can't be
    /// read, the nearest row that exists is selected instead. Any thread may call it: the tab calls
    /// it after the audit record, off the UI thread.
    /// </summary>
    /// <param name="path">The key to show.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The selected row, or <see langword="null"/> when the source has no such root.</returns>
    public async Task<TreeRowViewModel?> RevealAsync(RegistryPath path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        var row = await OnUiAsync(() => Rows.FirstOrDefault(r => r.Depth == 0 && r.Path.Root == path.Root)).ConfigureAwait(false);
        if (row is null)
        {
            return null;
        }

        var trail = new List<TreeRowViewModel> { row };
        foreach (var segment in path.Segments)
        {
            if (!await ListAsync(row, refresh: false, cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            var parent = row;
            var child = await OnUiAsync(() => ChildrenOf(parent)?.Find(
                c => string.Equals(c.Path.Leaf, segment, StringComparison.OrdinalIgnoreCase))).ConfigureAwait(false);
            if (child is null)
            {
                break;
            }

            row = child;
            trail.Add(row);
        }

        // A row can vanish on the way, when its key is deleted: the nearest one left is selected.
        return await OnUiAsync(() =>
        {
            var found = trail.FindLast(Rows.Contains);
            if (found is not null)
            {
                Selected = found;
            }

            return found;
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Expands the row and every key below it, depth first, until <see cref="ExpandAllLimit"/> keys are
    /// listed. Keys that are locked or can't be read are skipped.
    /// </summary>
    /// <param name="row">The row to start from.</param>
    /// <param name="progress">Told how many keys are expanded so far, or <see langword="null"/>.</param>
    /// <param name="cancellationToken">Stops the walk; no row is left loading.</param>
    /// <returns>How many keys were expanded, the row's own key included.</returns>
    public async Task<int> ExpandAllBelowAsync(
        TreeRowViewModel row, IProgress<OperationProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        var title = _localize("Tree_ExpandAll_Title");
        var detail = _localize("Tree_ExpandAll_Detail");
        var limit = ExpandAllLimit;
        var expanded = 0;
        var pending = new Stack<TreeRowViewModel>();
        pending.Push(row);
        while (pending.Count > 0 && expanded < limit)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var next = pending.Pop();
            if (!await ListAsync(next, refresh: false, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            expanded++;
            progress?.Report(new OperationProgress(title, null, string.Format(CultureInfo.CurrentCulture, detail, expanded, next.Path)));
            // Rows are read on the UI thread, the only thread that changes them.
            var children = await OnUiAsync(() => ChildrenOf(next)?.FindAll(
                child => child.Access is not (KeyAccess.Locked or KeyAccess.Denied))).ConfigureAwait(false);
            if (children is null)
            {
                continue;
            }

            // Pushed last to first, so the first child is expanded next.
            for (var i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }

        return expanded;
    }

    /// <summary>
    /// Reads the key's details again and, if it is expanded, lists its subkeys again: new ones are
    /// added, gone ones removed, and rows that stay keep their state.
    /// </summary>
    /// <param name="row">The row to refresh.</param>
    /// <returns>A task that completes when the refresh ends.</returns>
    public async Task RefreshAsync(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (ProtectedHives.IsProtected(row.Path))
        {
            return;
        }

        row.Queried = true;
        if (!await QueryAsync(row).ConfigureAwait(false))
        {
            return;
        }

        bool expanded;
        lock (_gate)
        {
            expanded = row.Listed || row.Cancellation is not null;
        }

        if (expanded)
        {
            await ListAsync(row, refresh: true, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The row of the key's parent. UI thread only.</summary>
    /// <param name="row">A row of the tree.</param>
    /// <returns><see langword="null"/> for a root key, and for a row that isn't in <see cref="Rows"/>.</returns>
    public TreeRowViewModel? ParentOf(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        for (var i = Rows.IndexOf(row) - 1; i >= 0; i--)
        {
            if (Rows[i].Depth < row.Depth)
            {
                return Rows[i];
            }
        }

        return null;
    }

    /// <summary>The first row below the key's row. UI thread only.</summary>
    /// <param name="row">A row of the tree.</param>
    /// <returns>
    /// <see langword="null"/> when no subkey shows, and for a row that isn't in <see cref="Rows"/>.
    /// </returns>
    public TreeRowViewModel? FirstChildOf(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var index = Rows.IndexOf(row);
        return index >= 0 && index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth ? Rows[index + 1] : null;
    }

    /// <summary>Where the row stands among its siblings, for assistive technology. UI thread only.</summary>
    /// <param name="row">A row of the tree.</param>
    /// <returns>
    /// The position, from 1, and how many siblings show, itself included; (0, 0) for a row that isn't in
    /// <see cref="Rows"/>.
    /// </returns>
    public (int Position, int Count) PositionOf(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return (0, 0);
        }

        var position = 1;
        for (var i = index - 1; i >= 0 && Rows[i].Depth >= row.Depth; i--)
        {
            if (Rows[i].Depth == row.Depth)
            {
                position++;
            }
        }

        var count = position;
        for (var i = index + 1; i < Rows.Count && Rows[i].Depth >= row.Depth; i++)
        {
            if (Rows[i].Depth == row.Depth)
            {
                count++;
            }
        }

        return (position, count);
    }

    /// <summary>
    /// Tells the tree the view shows the row, so its details are read once, in the background: that
    /// fills <see cref="TreeRowViewModel.HasChildren"/>, its flags and its badges. Rows the view never
    /// shows are never queried.
    /// </summary>
    /// <param name="row">The row the view shows.</param>
    public void OnRowRealized(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Queried || ProtectedHives.IsProtected(row.Path))
        {
            return;
        }

        row.Queried = true;
        _ = QueryAsync(row);
    }

    // Lists the row's subkeys and returns whether this listing's rows are the ones shown. A refresh
    // lists a key that is already expanded again; otherwise a key already listed is left alone.
    private async Task<bool> ListAsync(TreeRowViewModel row, bool refresh, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ProtectedHives.IsProtected(row.Path))
        {
            return false;
        }

        CancellationTokenSource cancellation;
        CancellationTokenSource? previous;
        int generation;
        lock (_gate)
        {
            if (!refresh && row.Listed)
            {
                return true;
            }

            cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            generation = ++row.Generation;
            previous = row.Cancellation;
            row.Cancellation = cancellation;
        }

        Cancel(previous);

        // A refresh leaves the row expanded or collapsed, as it is, until its listing ends.
        PostIfCurrent(row, generation, () =>
        {
            if (!refresh)
            {
                row.IsExpanded = true;
            }

            row.IsLoading = true;
        });

        var token = cancellation.Token;
        try
        {
            var listing = await Task.Run(() => List(row, generation, refresh, token), token).ConfigureAwait(false);
            bool current;
            lock (_gate)
            {
                current = row.Generation == generation;
                row.Listed |= current;
            }

            PostIfCurrent(row, generation, () => ShowListed(row, listing));
            return current;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // A newer expand or collapse of the row cancelled this one; that one owns the row now.
            return false;
        }
        catch (RegistrySourceException ex)
        {
            PostIfCurrent(row, generation, () => ShowListFailure(row, ex.Failure, refresh));
            return false;
        }
        catch
        {
            // Cancelled by the caller, or failed: the row stops loading before the caller hears.
            PostIfCurrent(row, generation, () =>
            {
                if (refresh)
                {
                    row.IsLoading = false;
                }
                else
                {
                    ShowCollapsed(row);
                }
            });
            throw;
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(row.Cancellation, cancellation))
                {
                    row.Cancellation = null;
                }
            }

            cancellation.Dispose();
        }
    }

    // Thread pool. Enumerates the subkeys and posts them in sorted batches, so the first rows show
    // long before a big key is listed (R72).
    private Listing List(TreeRowViewModel parent, int generation, bool refresh, CancellationToken cancellationToken)
    {
        var names = refresh ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
        var batch = new List<TreeRowViewModel>(BatchSize);
        var count = 0;
        foreach (var entry in _source.EnumerateSubKeys(parent.Path, _bitness, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            batch.Add(new TreeRowViewModel(parent.Path.Child(entry.Name), entry.LastWriteTime, _localize));
            names?.Add(entry.Name);
            count++;
            if (batch.Count == BatchSize)
            {
                PostBatch(parent, generation, batch);
                batch = new List<TreeRowViewModel>(BatchSize);
            }
        }

        if (batch.Count > 0)
        {
            PostBatch(parent, generation, batch);
        }

        return new Listing(count, names);
    }

    private void PostBatch(TreeRowViewModel parent, int generation, List<TreeRowViewModel> batch)
    {
        batch.Sort(static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path.Leaf, b.Path.Leaf));
        PostIfCurrent(parent, generation, () => Merge(parent, batch));
    }

    // UI thread. Puts a sorted batch into place among the parent's child rows. A key already shown
    // keeps its row, so a refresh, or a second expand that overtook the first, adds each key once.
    private void Merge(TreeRowViewModel parent, List<TreeRowViewModel> batch)
    {
        var index = Rows.IndexOf(parent);
        if (index < 0)
        {
            return;
        }

        var i = index + 1;
        foreach (var row in batch)
        {
            var shown = false;
            for (; i < Rows.Count && Rows[i].Depth > parent.Depth; i++)
            {
                if (Rows[i].Depth == row.Depth)
                {
                    var order = StringComparer.OrdinalIgnoreCase.Compare(Rows[i].Path.Leaf, row.Path.Leaf);
                    if (order >= 0)
                    {
                        shown = order == 0;
                        break;
                    }
                }
            }

            if (!shown)
            {
                Rows.Insert(i, row);
                i++;
            }
        }
    }

    // UI thread. The listing ended: a refresh drops the rows of keys that are gone.
    private void ShowListed(TreeRowViewModel row, Listing listing)
    {
        if (listing.Names is { } names)
        {
            var start = Rows.IndexOf(row);
            if (start >= 0)
            {
                for (var i = SubtreeEnd(start) - 1; i > start; i--)
                {
                    if (Rows[i].Depth == row.Depth + 1 && !names.Contains(Rows[i].Path.Leaf))
                    {
                        RemoveRange(i, SubtreeEnd(i), row);
                    }
                }
            }
        }

        row.IsLoading = false;
        row.HasChildren = listing.Count > 0;
        row.IsExpanded = listing.Count > 0;
    }

    // UI thread. Listing failed: a key that is gone loses its row, one the user can't read shows a
    // lock, and anything else just stops loading.
    private void ShowListFailure(TreeRowViewModel row, RegistrySourceFailure failure, bool refresh)
    {
        switch (failure)
        {
            case RegistrySourceFailure.NotFound:
                RemoveRow(row);
                break;
            case RegistrySourceFailure.AccessDenied:
                ShowDenied(row);
                break;
            default:
                if (refresh)
                {
                    row.IsLoading = false;
                }
                else
                {
                    ShowCollapsed(row);
                }

                break;
        }
    }

    // Thread pool, then the UI thread. Reads the key's details and shows them, or what went wrong.
    private async Task<bool> QueryAsync(TreeRowViewModel row)
    {
        try
        {
            var details = await Task.Run(() => _source.QueryKey(row.Path, _bitness)).ConfigureAwait(false);
            _dispatcher.Post(() => ShowDetails(row, details));
            return true;
        }
        catch (RegistrySourceException ex)
        {
            _dispatcher.Post(() =>
            {
                if (ex.Failure == RegistrySourceFailure.NotFound)
                {
                    RemoveRow(row);
                }
                else if (ex.Failure == RegistrySourceFailure.AccessDenied)
                {
                    ShowDenied(row);
                }
            });
            return false;
        }
    }

    private static void ShowDetails(TreeRowViewModel row, KeyDetails details)
    {
        row.Flags = details.Flags;
        row.LastWriteTime = details.LastWriteTime;
        if (row.Access == KeyAccess.Denied)
        {
            row.Access = KeyAccess.Unknown;
        }

        // An expanded or loading row already knows better from its own listing.
        if (!row.IsExpanded && !row.IsLoading)
        {
            row.HasChildren = details.SubKeyCount > 0;
        }
    }

    private void ShowDenied(TreeRowViewModel row)
    {
        Supersede(row);
        ShowCollapsed(row);
        row.Access = KeyAccess.Denied;
        row.HasChildren = false;
    }

    private void ShowCollapsed(TreeRowViewModel row)
    {
        var index = Rows.IndexOf(row);
        if (index >= 0)
        {
            RemoveRange(index + 1, SubtreeEnd(index), row);
        }

        row.IsExpanded = false;
        row.IsLoading = false;
    }

    private void RemoveRow(TreeRowViewModel row)
    {
        var index = Rows.IndexOf(row);
        if (index >= 0)
        {
            RemoveRange(index, SubtreeEnd(index), ParentOf(row));
        }
    }

    // Removes Rows[start..end), stopping their listings. If the selected row goes, the fallback row
    // is selected instead.
    private void RemoveRange(int start, int end, TreeRowViewModel? fallback)
    {
        var selectionRemoved = false;
        for (var i = end - 1; i >= start; i--)
        {
            var removed = Rows[i];
            Rows.RemoveAt(i);
            Supersede(removed);
            selectionRemoved |= ReferenceEquals(removed, Selected);
        }

        if (selectionRemoved)
        {
            Selected = fallback;
        }
    }

    // The index just past the row's subtree.
    private int SubtreeEnd(int index)
    {
        var depth = Rows[index].Depth;
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Depth > depth)
        {
            end++;
        }

        return end;
    }

    // UI thread. The rows directly below the row, or null when the row isn't shown.
    private List<TreeRowViewModel>? ChildrenOf(TreeRowViewModel row)
    {
        var index = Rows.IndexOf(row);
        if (index < 0)
        {
            return null;
        }

        var children = new List<TreeRowViewModel>();
        for (var i = index + 1; i < Rows.Count && Rows[i].Depth > row.Depth; i++)
        {
            if (Rows[i].Depth == row.Depth + 1)
            {
                children.Add(Rows[i]);
            }
        }

        return children;
    }

    // Ends whatever listing the row has in flight, so nothing it posts later is shown.
    private void Supersede(TreeRowViewModel row)
    {
        CancellationTokenSource? cancellation;
        lock (_gate)
        {
            row.Generation++;
            row.Listed = false;
            cancellation = row.Cancellation;
            row.Cancellation = null;
        }

        Cancel(cancellation);
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        try
        {
            cancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Its listing already ended and disposed it.
        }
    }

    // Posts a change that runs only if no newer expand or collapse of the row came first.
    private void PostIfCurrent(TreeRowViewModel row, int generation, Action change) =>
        _dispatcher.Post(() =>
        {
            bool current;
            lock (_gate)
            {
                current = row.Generation == generation;
            }

            if (current)
            {
                change();
            }
        });

    // Reads the rows on the UI thread, the only thread that changes them.
    private Task<T> OnUiAsync<T>(Func<T> read)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try
            {
                result.SetResult(read());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return result.Task;
    }

    // What a listing found: how many subkeys, and for a refresh their names.
    private sealed record Listing(int Count, HashSet<string>? Names);
}
