using HiveMind.Core.Journal;

namespace HiveMind.Core.Audit;

/// <summary>Where HiveMind records the actions spec 7.10 says to log.</summary>
public interface IAuditSink
{
    /// <summary>Whether Verbose audit mode is on, which also records navigation and search (spec 7.10).</summary>
    bool VerboseAudit { get; set; }

    /// <summary>
    /// Records an action. <see cref="JournalAction.Navigation"/> and <see cref="JournalAction.Search"/>
    /// are recorded only in Verbose audit mode; every other action always is.
    /// </summary>
    /// <param name="action">The kind of action, stored in the clear.</param>
    /// <param name="body">What happened and to what, stored encrypted.</param>
    void Record(JournalAction action, JournalBody body);
}
