using System.Collections.Specialized;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Runs posted actions on a <see cref="TestDispatcher"/> and counts the rows each one adds to the
/// collections it watches, to pin R150's rule that no UI-thread action adds more than 256 rows.
/// Read the counts on the UI thread, or after a drain.
/// </summary>
internal sealed class RowCountingDispatcher(TestDispatcher inner) : IUiDispatcher
{
    private bool _inAction;
    private int _added;

    /// <summary>The most rows one posted action added.</summary>
    public int MostAddedByOneAction { get; private set; }

    /// <summary>
    /// Rows added outside any action posted here, as an <c>await</c> that came back to the UI thread
    /// on its own would add them. The list should post everything it does there.
    /// </summary>
    public int AddedOutsideActions { get; private set; }

    public bool HasThreadAccess => inner.HasThreadAccess;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        inner.Post(() =>
        {
            _inAction = true;
            _added = 0;
            try
            {
                action();
            }
            finally
            {
                _inAction = false;
                MostAddedByOneAction = Math.Max(MostAddedByOneAction, _added);
            }
        });
    }

    /// <summary>Counts the rows added to the collection from now on. Call it on the UI thread.</summary>
    public void Watch(INotifyCollectionChanged rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        rows.CollectionChanged += (_, e) =>
        {
            var added = e.NewItems?.Count ?? 0;
            if (_inAction)
            {
                _added += added;
            }
            else
            {
                AddedOutsideActions += added;
            }
        };
    }
}
