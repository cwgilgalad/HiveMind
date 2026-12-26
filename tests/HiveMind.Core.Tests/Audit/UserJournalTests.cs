using System.Security.Cryptography;
using HiveMind.Core.Audit;
using HiveMind.Core.Journal;
using HiveMind.Core.Tests.Journal;
using HiveMind.Testing;
using Microsoft.Extensions.Time.Testing;

namespace HiveMind.Core.Tests.Audit;

public sealed class UserJournalTests
{
    private const string Sid = "S-1-5-21-1000-1000-1000-1001";

    private static byte[] Key { get; } = RandomNumberGenerator.GetBytes(32);

    private static FakeTimeProvider Clock() => new(new DateTimeOffset(2026, 12, 6, 10, 15, 0, TimeSpan.Zero));

    private static JournalBody Body(string kind) => new(kind, @"HKLM\SOFTWARE\Contoso");

    private static string Kind(JournalRecord record) => JournalReader.DecryptBody(record, Key).Kind;

    private static void Truncate(string path, int bytes)
    {
        using var file = File.Open(path, FileMode.Open);
        file.SetLength(file.Length - bytes);
    }

    [Fact]
    public void Record_AlwaysLoggedAction_IsWrittenAndDecrypts()
    {
        using var dir = new TempDirectory();
        using var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        var d = new Dictionary<string, string> { ["scope"] = "key and subkeys" };
        journal.Record(JournalAction.DataMovement, new JournalBody(AuditKinds.ExportRegFile, @"HKLM\SOFTWARE\Contoso", Details: d));
        var rec = JournalReader.ReadRecords(journal.CurrentSegmentPath).Single();
        Assert.Equal(JournalAction.DataMovement, rec.Action);
        Assert.Equal(Sid, rec.ActorSid);
        Assert.False(rec.Elevated);
        var body = JournalReader.DecryptBody(rec, Key);
        Assert.Equal(AuditKinds.ExportRegFile, body.Kind);
        Assert.Equal(@"HKLM\SOFTWARE\Contoso", body.Target);
        Assert.Equal("key and subkeys", body.Details!["scope"]);
    }

    [Fact]
    public void Record_NavigationWithoutVerboseAudit_IsNotWritten()
    {
        using var dir = new TempDirectory();
        using var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        var path = journal.CurrentSegmentPath;
        Assert.False(journal.VerboseAudit);
        journal.Record(JournalAction.Navigation, Body(AuditKinds.Navigate));
        journal.Record(JournalAction.Search, Body("search"));
        Assert.Empty(JournalReader.ReadRecords(path));
        journal.VerboseAudit = true;
        journal.Record(JournalAction.Navigation, Body(AuditKinds.Navigate));
        Assert.Equal(JournalAction.Navigation, Assert.Single(JournalReader.ReadRecords(path)).Action);
    }

    [Fact]
    public void Open_ExistingIntactSegment_Appends()
    {
        using var dir = new TempDirectory();
        string path;
        using (var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false))
        {
            path = journal.CurrentSegmentPath;
            journal.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged));
        }

        using (var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false))
        {
            Assert.Equal(path, journal.CurrentSegmentPath);
            Assert.Null(journal.RecoveredFrom);
            journal.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged));
        }

        Assert.Single(Directory.GetFiles(dir.Path, "*.hmj"));
        var v = JournalVerifier.Verify(path);
        Assert.True(v.IsIntact);
        Assert.Equal(2ul, v.RecordCount);
    }

    [Fact]
    public void Open_TornLastRecord_StartsNewSegmentChainedToLastGoodHash()
    {
        using var dir = new TempDirectory();
        string oldPath;
        using (var first = UserJournal.Open(dir.Path, Key, Sid, elevated: false))
        {
            oldPath = first.CurrentSegmentPath;
            first.Record(JournalAction.DataMovement, Body(AuditKinds.ExportCsv));
            first.Record(JournalAction.DataMovement, Body(AuditKinds.ExportJson));
        }

        Truncate(oldPath, 7);
        var damaged = File.ReadAllBytes(oldPath);

        using var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        Assert.Equal(JournalProblem.TruncatedTail, journal.RecoveredFrom);
        Assert.NotEqual(oldPath, journal.CurrentSegmentPath);
        Assert.Equal(JournalVerifier.Verify(oldPath).LastGoodHash, JournalReader.ReadHeader(journal.CurrentSegmentPath).PreviousSegmentHash);
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportFavorites));
        Assert.Equal(AuditKinds.ExportFavorites, Kind(Assert.Single(JournalReader.ReadRecords(journal.CurrentSegmentPath))));
        Assert.Equal(damaged, File.ReadAllBytes(oldPath));
    }

    [Fact]
    public void Open_SegmentInTheSameSecond_GetsTheNextSecond()
    {
        // A crash and a quick restart in the same second must not reuse the torn segment's name (R135).
        using var dir = new TempDirectory();
        var clock = Clock();
        string tornPath;
        using (var first = UserJournal.Open(dir.Path, Key, Sid, elevated: false, clock))
        {
            tornPath = first.CurrentSegmentPath;
            first.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged));
        }

        Assert.Equal("20261206T101500Z.hmj", Path.GetFileName(tornPath));
        Truncate(tornPath, 7);

        using var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false, clock);
        var name = Path.GetFileName(journal.CurrentSegmentPath);
        Assert.Equal("20261206T101501Z.hmj", name);
        Assert.True(string.CompareOrdinal(name, Path.GetFileName(tornPath)) > 0);
    }

    [Fact]
    public void Open_BadHeader_ChainsToTheSegmentBefore()
    {
        // The newest segment's header is bad, so it has no last good hash; chain to the one before (R136).
        using var dir = new TempDirectory();
        var older = Path.Combine(dir.Path, "20261206T080000Z.hmj");
        var newer = Path.Combine(dir.Path, "20261206T090000Z.hmj");
        using (var w = JournalWriter.Create(older, Key)) { w.Append(new(JournalAction.Configuration, Sid, false, Body(AuditKinds.SettingChanged))); }
        using (var w = JournalWriter.Create(newer, Key, JournalVerifier.Verify(older).LastGoodHash)) { w.Append(new(JournalAction.Configuration, Sid, false, Body(AuditKinds.SettingChanged))); }
        using (var f = File.Open(newer, FileMode.Open)) f.SetLength(10);

        using var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false, Clock());
        Assert.Equal(JournalProblem.BadHeader, journal.RecoveredFrom);
        Assert.Equal("20261206T101500Z.hmj", Path.GetFileName(journal.CurrentSegmentPath));
        Assert.Equal(JournalVerifier.Verify(older).LastGoodHash, JournalReader.ReadHeader(journal.CurrentSegmentPath).PreviousSegmentHash);
        Assert.Equal(10, new FileInfo(newer).Length);
    }

    [Fact]
    public void Record_AfterDiskFault_ReopensOnceThenRecords()
    {
        using var dir = new TempDirectory();
        var streams = new List<FaultingStream>();
        using var journal = UserJournal.Open(dir.Path, Key, Sid, false, Clock(), Track(streams, () => null));
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportRegFile));
        var tornPath = journal.CurrentSegmentPath;
        var a = Assert.Single(JournalReader.ReadRecords(tornPath));

        // The next write is torn: ten bytes land, then the disk fails (R137).
        var current = Assert.Single(streams);
        current.FailWritesAfterBytes = current.BytesWritten + 10;
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportCsv));

        Assert.Equal(2, streams.Count);
        Assert.Equal(JournalProblem.TruncatedTail, journal.RecoveredFrom);
        Assert.NotEqual(tornPath, journal.CurrentSegmentPath);
        var b = Assert.Single(JournalReader.ReadRecords(journal.CurrentSegmentPath));
        Assert.Equal(AuditKinds.ExportCsv, Kind(b));
        Assert.Equal(a.Hash, JournalReader.ReadHeader(journal.CurrentSegmentPath).PreviousSegmentHash);
        Assert.True(JournalVerifier.Verify(journal.CurrentSegmentPath).IsIntact);
        Assert.Equal(JournalProblem.TruncatedTail, JournalVerifier.Verify(tornPath).Problem);
        Assert.Equal(AuditKinds.ExportRegFile, Kind(Assert.Single(JournalReader.ReadRecords(tornPath))));
    }

    [Fact]
    public void Record_FaultPersists_SecondFailurePropagates()
    {
        using var dir = new TempDirectory();
        var streams = new List<FaultingStream>();
        long? failAfter = null;
        using var journal = UserJournal.Open(dir.Path, Key, Sid, false, Clock(), Track(streams, () => failAfter));
        var path = journal.CurrentSegmentPath;
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportRegFile));

        // Every write faults from here on, so the reopen's retry fails too and the error reaches the caller.
        failAfter = 0;
        streams[^1].FailWritesAfterBytes = streams[^1].BytesWritten;
        Assert.Throws<IOException>(() => journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportCsv)));
        Assert.Equal(2, streams.Count);

        // With the fault cleared, the next Record reopens before it appends.
        failAfter = null;
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportJson));
        Assert.Equal(3, streams.Count);
        Assert.Equal(path, journal.CurrentSegmentPath);
        Assert.Null(journal.RecoveredFrom);
        Assert.Equal(new[] { AuditKinds.ExportRegFile, AuditKinds.ExportJson }, JournalReader.ReadRecords(path).Select(Kind));
        Assert.True(JournalVerifier.Verify(path).IsIntact);
    }

    [Fact]
    public void Record_ReopenIsRefused_ThrowsIOException_AndTheNextRecordReopens()
    {
        using var dir = new TempDirectory();
        var streams = new List<FaultingStream>();
        var refused = false;
        var track = Track(streams, () => null);
        using var journal = UserJournal.Open(
            dir.Path, Key, Sid, false, Clock(), s => refused ? throw new UnauthorizedAccessException("Access is denied.") : track(s));
        var path = journal.CurrentSegmentPath;
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportRegFile));

        // The disk fails, and by the time the journal reopens, its file refuses it (R178). The first
        // call finds that out in the retry, the second before it writes.
        refused = true;
        streams[^1].FailWritesAfterBytes = streams[^1].BytesWritten;
        for (var i = 0; i < 2; i++)
        {
            var thrown = Assert.Throws<IOException>(() => journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportCsv)));
            Assert.Equal("Access is denied.", thrown.Message);
            Assert.IsType<UnauthorizedAccessException>(thrown.InnerException);
        }

        refused = false;
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportJson));
        Assert.Equal(new[] { AuditKinds.ExportRegFile, AuditKinds.ExportJson }, JournalReader.ReadRecords(path).Select(Kind));
        Assert.True(JournalVerifier.Verify(path).IsIntact);
    }

    [Fact]
    public void Record_SegmentPast64MiB_RollsToANewSegmentChainedToIt()
    {
        using var dir = new TempDirectory();
        using var journal = UserJournal.Open(dir.Path, Key, Sid, false, Clock());
        var first = journal.CurrentSegmentPath;
        var big = new JournalBody(AuditKinds.ExportRegFile, Note: new string('a', 15 * 1024 * 1024));
        for (var i = 0; i < 5; i++)
        {
            journal.Record(JournalAction.DataMovement, big);
        }

        Assert.Equal(first, journal.CurrentSegmentPath);
        Assert.True(new FileInfo(first).Length > 64L * 1024 * 1024);
        journal.Record(JournalAction.DataMovement, Body(AuditKinds.ExportCsv));

        Assert.NotEqual(first, journal.CurrentSegmentPath);
        Assert.Null(journal.RecoveredFrom);
        var verification = JournalVerifier.Verify(first);
        Assert.True(verification.IsIntact);
        Assert.Equal(5ul, verification.RecordCount);
        Assert.Equal(verification.LastGoodHash, JournalReader.ReadHeader(journal.CurrentSegmentPath).PreviousSegmentHash);
        Assert.Equal(AuditKinds.ExportCsv, Kind(Assert.Single(JournalReader.ReadRecords(journal.CurrentSegmentPath))));
    }

    [Fact]
    public void Open_WhileAnotherJournalHoldsTheFolder_ThrowsJournalInUse()
    {
        // A second HiveMind for the same user must not write beside the first (R139). Windows share
        // modes make the lock; on other systems .NET's file locks are advisory and shared here.
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        using (var first = UserJournal.Open(dir.Path, Key, Sid, elevated: false))
        {
            var ex = Assert.Throws<JournalInUseException>(() => UserJournal.Open(dir.Path, Key, Sid, elevated: false));
            Assert.Equal(Path.GetFullPath(dir.Path), ex.JournalDirectory);
            Assert.Single(Directory.GetFiles(dir.Path, "*.hmj"));
            first.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged));
        }

        // Closing the first journal frees the folder; the lock file it leaves doesn't block.
        using var again = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        again.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged));
        Assert.Equal(2ul, JournalVerifier.Verify(Assert.Single(Directory.GetFiles(dir.Path, "*.hmj"))).RecordCount);
    }

    [Fact]
    public void Record_AfterDispose_ThrowsObjectDisposed()
    {
        using var dir = new TempDirectory();
        var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        journal.Dispose();
        Assert.Throws<ObjectDisposedException>(() => journal.Record(JournalAction.Configuration, Body(AuditKinds.SettingChanged)));
    }

    [Fact]
    public void Record_NavigationAfterDispose_VerboseOff_DoesNothing()
    {
        using var dir = new TempDirectory();
        var journal = UserJournal.Open(dir.Path, Key, Sid, elevated: false);
        var path = journal.CurrentSegmentPath;
        journal.Dispose();

        journal.Record(JournalAction.Navigation, Body(AuditKinds.Navigate));
        journal.Record(JournalAction.Search, Body(AuditKinds.Navigate));
        Assert.Empty(JournalReader.ReadRecords(path));

        // With Verbose audit on, the record is wanted, so the closed journal reports itself.
        journal.VerboseAudit = true;
        Assert.Throws<ObjectDisposedException>(() => journal.Record(JournalAction.Navigation, Body(AuditKinds.Navigate)));
    }

    // Wraps every stream the journal opens in a FaultingStream that the test can reach, armed with
    // the fault limit current when the stream is opened.
    private static Func<Stream, Stream> Track(List<FaultingStream> streams, Func<long?> failAfter) => inner =>
    {
        var stream = new FaultingStream(inner);
        stream.FailWritesAfterBytes = failAfter();
        streams.Add(stream);
        return stream;
    };
}
