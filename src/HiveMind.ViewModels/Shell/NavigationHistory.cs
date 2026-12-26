using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// A tab's back and forward history (NAV-05): the keys visited, oldest first, and where the user is
/// among them. It holds at most <see cref="Capacity"/> keys; past that the oldest go.
/// </summary>
/// <remarks>
/// Not thread-safe: the tab uses it on the UI thread only. It raises no events; the tab says when
/// <see cref="CanGoBack"/> and <see cref="CanGoForward"/> change. <see cref="Back"/> and
/// <see cref="Forward"/> move at once, so that two quick calls go two entries; the tab calls
/// <see cref="Confirm"/> when the entry's key shows, or <see cref="Revert"/> when it never will.
/// </remarks>
public sealed class NavigationHistory
{
    /// <summary>The most keys the history holds.</summary>
    public const int Capacity = 100;

    private readonly List<RegistryPath> _entries = [];

    // The index of the current entry; -1 while the history is empty.
    private int _current = -1;

    // The index of the entry last confirmed; -1 before the first.
    private int _confirmed = -1;

    /// <summary>Whether there is an older entry to go back to.</summary>
    public bool CanGoBack => _current > 0;

    /// <summary>Whether there is a newer entry to go forward to.</summary>
    public bool CanGoForward => _current < _entries.Count - 1;

    /// <summary>
    /// Every entry, oldest first, the current one included. Going back and forward moves through
    /// them without changing them.
    /// </summary>
    public IReadOnlyList<RegistryPath> Entries => _entries.AsReadOnly();

    /// <summary>
    /// Makes <paramref name="path"/> the current entry. The entries after the current one are
    /// dropped, as a browser drops them, and the path is added unless it is the current one already,
    /// ignoring case. Past <see cref="Capacity"/>, the oldest entry goes.
    /// </summary>
    /// <param name="path">The key the user went to.</param>
    public void Push(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_current >= 0 && _entries[_current] == path)
        {
            return;
        }

        _entries.RemoveRange(_current + 1, _entries.Count - _current - 1);
        _entries.Add(path);
        if (_entries.Count > Capacity)
        {
            _entries.RemoveRange(0, _entries.Count - Capacity);
        }

        _current = _entries.Count - 1;
        _confirmed = _current;
    }

    /// <summary>Says that the current entry's key shows now.</summary>
    public void Confirm() => _confirmed = _current;

    /// <summary>
    /// Returns to the entry last confirmed or pushed: the user went elsewhere before the one that
    /// <see cref="Back"/> or <see cref="Forward"/> moved to could show.
    /// </summary>
    public void Revert() => _current = _confirmed;

    /// <summary>Moves to the previous entry.</summary>
    /// <returns>The entry moved to, or <see langword="null"/> when there is none.</returns>
    public RegistryPath? Back()
    {
        if (!CanGoBack)
        {
            return null;
        }

        _current--;
        return _entries[_current];
    }

    /// <summary>Moves to the next entry.</summary>
    /// <returns>The entry moved to, or <see langword="null"/> when there is none.</returns>
    public RegistryPath? Forward()
    {
        if (!CanGoForward)
        {
            return null;
        }

        _current++;
        return _entries[_current];
    }
}
