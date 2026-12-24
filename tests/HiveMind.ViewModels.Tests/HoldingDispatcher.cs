using System.Collections.Concurrent;
using System.Collections.Specialized;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// Runs posted actions on a <see cref="TestDispatcher"/>, but from the first row added to a watched
/// collection on, holds every action posted until the test releases them. It shows what a load does
/// while later batches of rows wait their turn on a busy UI thread. Post the test's own work to the
/// inner dispatcher, which never holds.
/// </summary>
internal sealed class HoldingDispatcher(TestDispatcher inner) : IUiDispatcher
{
    private readonly ConcurrentQueue<Action> _held = new();
    private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _isHolding;

    /// <summary>Completes once the first row is in and the dispatcher holds what is posted next.</summary>
    public Task Holding => _holding.Task;

    public bool HasThreadAccess => inner.HasThreadAccess;

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (_isHolding)
        {
            _held.Enqueue(action);
        }
        else
        {
            inner.Post(action);
        }
    }

    /// <summary>Holds what is posted once a row is added to the collection. Call it on the UI thread.</summary>
    public void HoldAfterFirstRow(INotifyCollectionChanged rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        rows.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && !_isHolding)
            {
                _isHolding = true;
                _holding.TrySetResult();
            }
        };
    }

    /// <summary>
    /// Posts what was held, in order, and holds nothing more. Call it on the UI thread, so nothing it
    /// posts can run before the actions held ahead of it.
    /// </summary>
    public void Release()
    {
        _isHolding = false;
        while (_held.TryDequeue(out var action))
        {
            inner.Post(action);
        }
    }
}
