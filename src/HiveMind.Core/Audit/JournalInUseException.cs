namespace HiveMind.Core.Audit;

/// <summary>
/// Another <see cref="UserJournal"/> holds the journal folder: most likely a second HiveMind running
/// for the same user. Only one journal writes to a folder at a time (R139).
/// </summary>
public sealed class JournalInUseException : IOException
{
    /// <summary>Creates the exception.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="journalDirectory">The full path of the journal folder that is in use.</param>
    /// <param name="innerException">The error that caused this one, if any.</param>
    public JournalInUseException(string message, string journalDirectory, Exception? innerException = null)
        : base(message, innerException)
    {
        JournalDirectory = journalDirectory;
    }

    /// <summary>The full path of the journal folder that is in use.</summary>
    public string JournalDirectory { get; }
}
