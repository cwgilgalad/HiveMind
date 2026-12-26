using HiveMind.Core.Audit;
using HiveMind.Core.Journal;

namespace HiveMind.Testing;

/// <summary>An audit sink that keeps every record in memory, for a test to inspect.</summary>
public sealed class RecordingAuditSink : IAuditSink
{
    private readonly Lock _gate = new();
    private readonly List<(JournalAction Action, JournalBody Body)> _records = [];

    /// <summary>A snapshot of the records so far, oldest first.</summary>
    public IReadOnlyList<(JournalAction Action, JournalBody Body)> Records
    {
        get
        {
            lock (_gate)
            {
                return [.. _records];
            }
        }
    }

    /// <summary>What the caller set. This sink keeps every record either way.</summary>
    public bool VerboseAudit { get; set; }

    /// <inheritdoc/>
    public void Record(JournalAction action, JournalBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        lock (_gate)
        {
            _records.Add((action, body));
        }
    }
}
