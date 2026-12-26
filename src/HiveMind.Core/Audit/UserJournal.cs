using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HiveMind.Core.Journal;

namespace HiveMind.Core.Audit;

/// <summary>
/// The per-user journal (spec 7.10): every action the user takes, appended to hash-chained,
/// encrypted segments in one folder. <see cref="Record"/> is safe to call from several threads.
/// </summary>
/// <remarks>
/// <para>
/// Segments are named <c>&lt;UTC yyyyMMdd'T'HHmmss'Z'&gt;.hmj</c> and written directly into the folder
/// the journal is given (R127, F19); other files there are ignored. The journal appends to the newest
/// segment. It starts a new one, chained to the old one's last good hash, when the old one fails
/// verification or passes 64 MiB, and it never repairs or deletes a damaged segment.
/// </para>
/// <para>
/// While it is open the journal holds <c>journal.lock</c> in the folder, so a second journal on the
/// same folder, such as a second HiveMind for the same user, throws
/// <see cref="JournalInUseException"/> instead of writing beside it (R139).
/// </para>
/// <para>
/// A failed write is retried once on a reopened segment (R137). The retry is at-least-once: a fault
/// after the bytes landed can leave a record twice, which is better than losing it.
/// </para>
/// </remarks>
public sealed partial class UserJournal : IAuditSink, IDisposable
{
    // A segment that passes this size is closed and a new one started.
    private const long MaxSegmentBytes = 64L * 1024 * 1024;

    private const string StampFormat = "yyyyMMdd'T'HHmmss'Z'";
    private const string SegmentExtension = ".hmj";

    // Held open while the journal is, so only one journal writes to the folder (R139).
    private const string LockFileName = "journal.lock";

    // ERROR_SHARING_VIOLATION as an HRESULT: another process has the lock file open.
    private const int SharingViolation = unchecked((int)0x8007_0020);

    private readonly Lock _gate = new();
    private readonly string _directory;
    private readonly byte[] _key;
    private readonly string _actorSid;
    private readonly bool _elevated;
    private readonly TimeProvider _clock;
    private readonly Func<Stream, Stream>? _wrapStream;
    private FileStream? _folderLock;
    private JournalWriter? _writer;
    private string _segmentPath = "";
    private long _segmentLength;
    private JournalProblem? _recoveredFrom;
    private volatile bool _verboseAudit;
    private volatile bool _disposed;

    private UserJournal(string directory, byte[] key, string actorSid, bool elevated, TimeProvider clock, Func<Stream, Stream>? wrapStream)
    {
        _directory = directory;
        _key = key;
        _actorSid = actorSid;
        _elevated = elevated;
        _clock = clock;
        _wrapStream = wrapStream;
    }

    /// <summary>
    /// Whether <see cref="JournalAction.Navigation"/> and <see cref="JournalAction.Search"/> are
    /// recorded. Off by default (spec 7.10).
    /// </summary>
    public bool VerboseAudit
    {
        get => _verboseAudit;
        set => _verboseAudit = value;
    }

    /// <summary>
    /// The problem found in the newest segment the last time the journal had to start a new segment
    /// because of damage, or null if it never had to. The user should be told.
    /// </summary>
    public JournalProblem? RecoveredFrom
    {
        get
        {
            lock (_gate)
            {
                return _recoveredFrom;
            }
        }
    }

    /// <summary>The full path of the segment the journal appends to.</summary>
    public string CurrentSegmentPath
    {
        get
        {
            lock (_gate)
            {
                return _segmentPath;
            }
        }
    }

    /// <summary>
    /// Opens the journal in <paramref name="journalDirectory"/>, creating the folder if needed, and
    /// opens the newest segment for appending or starts a new one.
    /// </summary>
    /// <param name="journalDirectory">The folder that holds the segments.</param>
    /// <param name="journalKey">The 32-byte journal store key, which the journal copies.</param>
    /// <param name="actorSid">The SID of the user whose actions are recorded.</param>
    /// <param name="elevated">Whether the process runs elevated.</param>
    /// <param name="timeProvider">The clock for timestamps and names; null means <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentException">A string is null or empty, or <paramref name="journalKey"/> is not 32 bytes.</exception>
    /// <exception cref="JournalInUseException">
    /// Another journal holds the folder, most likely a second HiveMind for the same user (R139).
    /// </exception>
    /// <exception cref="IOException">The folder or a segment can't be created, opened or read.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder or a segment can't be accessed.</exception>
    public static UserJournal Open(string journalDirectory, ReadOnlySpan<byte> journalKey, string actorSid, bool elevated, TimeProvider? timeProvider = null) =>
        Open(journalDirectory, journalKey, actorSid, elevated, timeProvider, wrapStream: null);

    /// <summary>
    /// <see cref="Open(string, ReadOnlySpan{byte}, string, bool, TimeProvider)"/>, with every segment
    /// stream the journal opens passed through <paramref name="wrapStream"/>: the seam the fault tests
    /// use (R137).
    /// </summary>
    internal static UserJournal Open(string journalDirectory, ReadOnlySpan<byte> journalKey, string actorSid, bool elevated, TimeProvider? timeProvider, Func<Stream, Stream>? wrapStream)
    {
        ArgumentException.ThrowIfNullOrEmpty(journalDirectory);
        ArgumentException.ThrowIfNullOrEmpty(actorSid);
        var directory = Path.GetFullPath(journalDirectory);
        var journal = new UserJournal(directory, journalKey.ToArray(), actorSid, elevated, timeProvider ?? TimeProvider.System, wrapStream);
        try
        {
            Directory.CreateDirectory(directory);
            journal._folderLock = LockFolder(directory);
            lock (journal._gate)
            {
                journal.OpenNewestSegment();
            }

            return journal;
        }
        catch
        {
            journal.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Records an action as the journal's user. <see cref="JournalAction.Navigation"/> and
    /// <see cref="JournalAction.Search"/> are skipped unless <see cref="VerboseAudit"/> is on.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="body"/> is null.</exception>
    /// <exception cref="ArgumentException">The sealed body would be longer than 16 MiB. Nothing is written.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The journal has been disposed. An action that would be skipped is skipped instead (R154).
    /// </exception>
    /// <exception cref="IOException">
    /// The record couldn't be written, even after reopening the journal once, or Windows denied access
    /// to the journal's files (R178). The next call reopens it again before it writes.
    /// </exception>
    public void Record(JournalAction action, JournalBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (action is JournalAction.Navigation or JournalAction.Search && !_verboseAudit)
        {
            return;
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        var entry = new JournalEntry(action, _actorSid, _elevated, body);
        lock (_gate)
        {
            // Checked again under the lock: a closed journal must not reopen a segment.
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                Write(entry);
            }
            catch (UnauthorizedAccessException ex)
            {
                // The files' permissions changed under the app. Callers handle one failure of the
                // journal, so this is that one too (R178).
                CloseWriter();
                throw new IOException(ex.Message, ex);
            }
        }
    }

    /// <summary>Closes the current segment and erases the journal's copy of the key.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
            _folderLock?.Dispose();
            _folderLock = null;
            CryptographicOperations.ZeroMemory(_key);
        }
    }

    // Claims the folder for this journal. The lock file is opened for writing and shared for reading
    // only, the way the segments are, so a second journal on the folder fails here instead of racing
    // this one for the newest segment. The file stays when the journal closes; only the open handle
    // is the lock, so a crash leaves nothing behind that blocks the next start (R139).
    private static FileStream LockFolder(string directory)
    {
        try
        {
            return new FileStream(Path.Combine(directory, LockFileName), FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, bufferSize: 0);
        }
        catch (IOException ex) when (ex.HResult == SharingViolation)
        {
            throw new JournalInUseException($"Another HiveMind is already using the journal in '{directory}'.", directory, ex);
        }
    }

    // Appends the entry, opening a segment first when there is none to append to.
    private void Write(JournalEntry entry)
    {
        // No writer means an earlier reopen or retry failed (R137); a full segment means it's time
        // for a new one. Either way, open the newest segment the way Open does.
        if (_writer is null || _segmentLength > MaxSegmentBytes)
        {
            CloseWriter();
            OpenNewestSegment();
        }

        try
        {
            Append(entry);
        }
        catch (IOException)
        {
            // A disk fault: reopen once, rolling to a new segment if this write left the old one
            // torn, and append again (R137).
            CloseWriter();
            try
            {
                OpenNewestSegment();
                Append(entry);
            }
            catch
            {
                CloseWriter();
                throw;
            }
        }
    }

    private void Append(JournalEntry entry)
    {
        var record = _writer!.Append(entry);
        _segmentLength = record.FileOffset + record.TotalLength;
    }

    private void CloseWriter()
    {
        _writer?.Dispose();
        _writer = null;
    }

    // Opens the newest segment for appending. A segment that fails verification or has passed
    // MaxSegmentBytes is left as it is, and a new segment chained to it is started instead.
    private void OpenNewestSegment()
    {
        var segments = ListSegments();
        if (segments.Count == 0)
        {
            StartSegment(segments, previousHash: null);
            return;
        }

        var newest = segments[^1];
        if (new FileInfo(newest).Length <= MaxSegmentBytes)
        {
            try
            {
                _writer = JournalWriter.OpenForAppend(newest, _key, _clock, _wrapStream);
                _segmentPath = newest;
                _segmentLength = new FileInfo(newest).Length;
                return;
            }
            catch (JournalCorruptException)
            {
                // Verified again below, for the last good hash the exception doesn't carry.
            }
        }

        var verification = JournalVerifier.Verify(newest);
        if (!verification.IsIntact)
        {
            _recoveredFrom = verification.Problem;
        }

        StartSegment(segments, ChainHash(segments, verification));
    }

    // The hash a new segment chains to: the newest segment's last good hash or, when its header is
    // bad and it has none, the last good hash of the newest earlier segment that has one; null starts
    // a fresh chain (R136).
    private static byte[]? ChainHash(List<string> segments, JournalVerification newest)
    {
        if (newest.LastGoodHash.Length > 0)
        {
            return newest.LastGoodHash;
        }

        for (var i = segments.Count - 2; i >= 0; i--)
        {
            var hash = JournalVerifier.Verify(segments[i]).LastGoodHash;
            if (hash.Length > 0)
            {
                return hash;
            }
        }

        return null;
    }

    private void StartSegment(List<string> segments, byte[]? previousHash)
    {
        var path = Path.Combine(_directory, NextSegmentName(segments));
        _writer = JournalWriter.Create(path, _key, previousHash, _clock, _wrapStream);
        _segmentPath = path;
        _segmentLength = new FileInfo(path).Length;
    }

    // The later of now, to the second, and the newest segment's stamp plus one second, so a new
    // segment never collides with one made in the same second and always sorts last, even when the
    // clock was set back (R135).
    private string NextSegmentName(List<string> segments)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var stamp = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        if (segments.Count > 0)
        {
            var newest = ParseStamp(Path.GetFileName(segments[^1]));
            if (newest >= stamp)
            {
                stamp = newest.AddSeconds(1);
            }
        }

        return stamp.ToString(StampFormat, CultureInfo.InvariantCulture) + SegmentExtension;
    }

    // The segments in the folder, oldest first. A segment's name matches SegmentName and holds a real
    // time, so ordinal order is time order and the newest is the last (R135).
    private List<string> ListSegments()
    {
        var names = new List<string>();
        foreach (var path in Directory.EnumerateFiles(_directory, "*" + SegmentExtension))
        {
            var name = Path.GetFileName(path);
            if (SegmentName().IsMatch(name) && TryParseStamp(name, out _))
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names.ConvertAll(name => Path.Combine(_directory, name));
    }

    private static DateTime ParseStamp(string name) =>
        TryParseStamp(name, out var stamp) ? stamp : throw new InvalidOperationException($"'{name}' isn't a journal segment name.");

    private static bool TryParseStamp(string name, out DateTime stamp) =>
        DateTime.TryParseExact(
            name.AsSpan(0, name.Length - SegmentExtension.Length),
            StampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out stamp);

    // Anchored with \A and \z, as the SID pattern is (R138).
    [GeneratedRegex(@"\A[0-9]{8}T[0-9]{6}Z\.hmj\z", RegexOptions.CultureInvariant)]
    private static partial Regex SegmentName();
}
