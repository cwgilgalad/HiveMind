namespace HiveMind.Core.Tests.Journal;

/// <summary>Facts about the journal's on-disk format that tests pin.</summary>
internal static class JournalTestData
{
    /// <summary>
    /// The v1 format's segment header size. It pins the format on purpose and doesn't read the
    /// internal <c>JournalFormat.HeaderSize</c> (R127, F17): a change to the header must fail here.
    /// </summary>
    public const int HeaderSize = 62;
}
