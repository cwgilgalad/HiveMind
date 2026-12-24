using HiveMind.Core.Audit;
using HiveMind.Core.Journal;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// An <see cref="IAuditSink"/> that keeps what it is given, after running a test's own code for each
/// call: that code can block, or throw what a journal would. Safe to call from several threads at once.
/// </summary>
/// <param name="onRecord">Runs first in every <see cref="Record"/>; what it throws reaches the caller.</param>
internal sealed class FakeAuditSink(Action<JournalBody>? onRecord = null) : IAuditSink
{
    private readonly Lock _gate = new();
    private readonly List<(JournalAction Action, string? Target)> _written = [];

    public bool VerboseAudit { get; set; } = true;

    /// <summary>The records written, in order; one that <c>onRecord</c> threw for isn't here.</summary>
    public IReadOnlyList<(JournalAction Action, string? Target)> Written
    {
        get
        {
            lock (_gate)
            {
                return [.. _written];
            }
        }
    }

    public void Record(JournalAction action, JournalBody body)
    {
        onRecord?.Invoke(body);
        lock (_gate)
        {
            _written.Add((action, body.Target));
        }
    }
}
