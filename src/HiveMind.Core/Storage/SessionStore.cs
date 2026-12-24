using System.Globalization;
using HiveMind.Core.Registry;

namespace HiveMind.Core.Storage;

/// <summary>Reads and writes <c>session.json</c> in the data root (NAV-13, UX-11).</summary>
public sealed class SessionStore
{
    private const string FileName = "session.json";

    // The address bar keeps 50 paths (AddressBarViewModel.MaxPathHistory, Task 12); the file never
    // holds more (R143).
    private const int MaxPathHistory = 50;

    private readonly JsonStore<SessionState> _file;

    /// <summary>Creates a store for the session in <paramref name="dataRoot"/>.</summary>
    /// <param name="dataRoot">The data root (<see cref="DataRoot"/>).</param>
    public SessionStore(string dataRoot)
        : this(dataRoot, TimeProvider.System)
    {
    }

    internal SessionStore(string dataRoot, TimeProvider clock)
    {
        _file = new JsonStore<SessionState>(dataRoot, FileName, StorageJsonContext.Default.SessionState, FindProblem, "a new session", clock);
    }

    /// <summary>
    /// What went wrong in the last <see cref="Load"/>, in words a user can act on, or null when the
    /// session loaded or there was no file.
    /// </summary>
    public string? LastLoadProblem => _file.LastLoadProblem;

    /// <summary>
    /// Reads the last session. A tab whose path isn't a registry path is dropped and the active tab
    /// moves to the next one left; only the 50 most recent history entries are kept (R143).
    /// </summary>
    /// <returns>
    /// The session, or null when there is no file or it is damaged; a damaged one is kept as
    /// <c>session.json.corrupt-&lt;UTC stamp&gt;</c> (R141).
    /// </returns>
    public SessionState? Load()
    {
        if (_file.Load() is not { } state)
        {
            return null;
        }

        var tabs = new List<TabState>(state.Tabs.Count);
        var activeTab = 0;
        for (var i = 0; i < state.Tabs.Count; i++)
        {
            // A tab at This PC has no key: its path is empty.
            if (state.Tabs[i].Path.Length > 0 && PathParser.Parse(state.Tabs[i].Path) is null)
            {
                continue;
            }

            // Every tab kept before the saved active one shifts it along, so a dropped active tab
            // gives way to the next tab that is left.
            if (i < state.ActiveTab)
            {
                activeTab++;
            }

            tabs.Add(state.Tabs[i]);
        }

        return state with
        {
            Tabs = tabs,
            ActiveTab = Math.Min(activeTab, Math.Max(tabs.Count - 1, 0)),
            PathHistory = [.. state.PathHistory.Take(MaxPathHistory)],
        };
    }

    /// <summary>Writes the session, keeping only the 50 most recent history entries (R143).</summary>
    /// <param name="state">The session to restore next time.</param>
    /// <exception cref="ArgumentException">
    /// The state has a format version or a bitness this HiveMind doesn't know, or a null where it
    /// needs a value.
    /// </exception>
    /// <exception cref="IOException">The file couldn't be written; the old one is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied; the old file is as it was.</exception>
    public void Save(SessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _file.Save(state.PathHistory is { Count: > MaxPathHistory } ? state with { PathHistory = [.. state.PathHistory.Take(MaxPathHistory)] } : state);
    }

    // A null where the type says non-null or a bitness HiveMind doesn't know is damage (R141).
    private static string? FindProblem(SessionState state)
    {
        if (state.SchemaVersion != SessionState.CurrentSchemaVersion)
        {
            return string.Create(CultureInfo.InvariantCulture, $"it is in format {state.SchemaVersion}, which this version of HiveMind doesn't know");
        }

        if (state.Tabs is null || state.Tabs.Any(tab => tab?.Path is null || !Enum.IsDefined(tab.Bitness)))
        {
            return "a tab is missing, has no path or has a bitness HiveMind doesn't know";
        }

        if (state.Layout is null)
        {
            return "it has no window layout";
        }

        return state.PathHistory is null || state.PathHistory.Any(path => path is null) ? "the path history is missing or holds a null" : null;
    }
}
