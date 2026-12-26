using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Tree;

/// <summary>
/// Turns what the user does in a tab's tree into navigation (NAV-01). One for each tab, and on the UI
/// thread only (R72). An arrow key navigates only after <see cref="Delay"/>, so that holding it adds
/// neither a history entry nor an audit record for each row it passes.
/// </summary>
public sealed class TreeSelection : IDisposable
{
    /// <summary>How long a selection made with the keyboard stands before the tab goes to its key.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);

    private readonly KeyTabViewModel _tab;
    private readonly TimeProvider _time;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<Func<Task>, Task> _guard;
    private Waiting? _waiting;
    private bool _disposed;

    /// <summary>Creates the selection of a tab.</summary>
    /// <param name="tab">The tab that navigates.</param>
    /// <param name="time">The clock the delay runs on.</param>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="guard">Runs a user's action, as <see cref="ShellViewModel.GuardAsync"/> does.</param>
    public TreeSelection(KeyTabViewModel tab, TimeProvider time, IUiDispatcher dispatcher, Func<Func<Task>, Task> guard)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(guard);
        _tab = tab;
        _time = time;
        _dispatcher = dispatcher;
        _guard = guard;
    }

    /// <summary>
    /// Selects a row, as the arrow keys do, and goes to its key after <see cref="Delay"/> unless another
    /// call, or another navigation of the tab, comes first.
    /// </summary>
    /// <param name="row">A row of the tab's tree.</param>
    public void Select(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_disposed)
        {
            return;
        }

        StopWaiting();
        _tab.StopNavigation();
        _tab.Tree.Selected = row;
        if (row.Path != _tab.Destination)
        {
            var waiting = new Waiting(row, _tab.Destination);
            waiting.Timer = _time.CreateTimer(_ => _dispatcher.Post(() => Go(waiting)), null, Delay, Timeout.InfiniteTimeSpan);
            _waiting = waiting;
        }
    }

    /// <summary>Selects a row and goes to its key now, as a click and Enter do.</summary>
    /// <param name="row">A row of the tab's tree.</param>
    public void Open(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_disposed)
        {
            return;
        }

        StopWaiting();
        _tab.Tree.Selected = row;
        if (row.Path != _tab.Destination)
        {
            Start(() => _tab.NavigateAsync(row.Path));
        }
    }

    /// <summary>
    /// Expands a collapsed row that may have subkeys, or selects the first child of an expanded one: Right
    /// and plus.
    /// </summary>
    /// <param name="row">A row of the tab's tree.</param>
    /// <returns>Whether it did something.</returns>
    public bool Expand(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_disposed)
        {
            return false;
        }

        if (row.IsExpanded)
        {
            return SelectIfAny(_tab.Tree.FirstChildOf(row));
        }

        if (row.HasChildren == false)
        {
            return false;
        }

        var tree = _tab.Tree;
        Start(() => tree.ExpandAsync(row));
        return true;
    }

    /// <summary>
    /// Collapses an expanded row, or selects the parent of any other: Left and minus. When that hides
    /// the selected row, the tab goes to the collapsed one, as regedit does.
    /// </summary>
    /// <param name="row">A row of the tab's tree.</param>
    /// <returns>Whether it did something.</returns>
    public bool Collapse(TreeRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_disposed)
        {
            return false;
        }

        if (!row.IsExpanded)
        {
            return SelectIfAny(_tab.Tree.ParentOf(row));
        }

        var hidesTheSelection = _tab.Tree.Selected is { } selected && selected != row && selected.Path.IsSameOrDescendantOf(row.Path);
        _tab.Tree.Collapse(row);
        if (hidesTheSelection)
        {
            Open(row);
        }

        return true;
    }

    /// <summary>Stops waiting. Every later call does nothing.</summary>
    public void Dispose()
    {
        _disposed = true;
        StopWaiting();
    }

    private bool SelectIfAny(TreeRowViewModel? row)
    {
        if (row is null)
        {
            return false;
        }

        Select(row);
        return true;
    }

    // UI thread, once the delay has passed. The key may have been deleted meanwhile, which moves the
    // tree's selection (R158), or the user may have gone somewhere else.
    private void Go(Waiting waiting)
    {
        if (waiting != _waiting)
        {
            return;
        }

        StopWaiting();
        if (_tab.Tree.Selected == waiting.Row && _tab.Destination == waiting.From)
        {
            Start(() => _tab.NavigateAsync(waiting.Row.Path));
        }
    }

    private void StopWaiting()
    {
        _waiting?.Timer?.Dispose();
        _waiting = null;
    }

    private void Start(Func<Task> action) => _dispatcher.Observe(_guard(action));

    // One call of Select that hasn't navigated yet, and where the tab was going when it came.
    private sealed class Waiting(TreeRowViewModel row, RegistryPath? from)
    {
        public TreeRowViewModel Row => row;

        public RegistryPath? From => from;

        public ITimer? Timer { get; set; }
    }
}
