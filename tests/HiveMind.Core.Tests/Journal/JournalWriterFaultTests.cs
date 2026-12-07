using System.Security.Cryptography;
using HiveMind.Core.Journal;
using HiveMind.Testing;

namespace HiveMind.Core.Tests.Journal;

// The faulted-writer path that Phase 0 left untested (R36, OR13), reached through the internal
// stream seam (R107).
public sealed class JournalWriterFaultTests
{
    private const string Sid = "S-1-5-21-1000-2000-3000-1001";

    private static byte[] Key { get; } = RandomNumberGenerator.GetBytes(32);

    private static JournalEntry Entry() => new(JournalAction.Configuration, Sid, false, new JournalBody("settings.changed"));

    [Fact]
    public void Append_AfterWriteFault_ThrowsInvalidOperationUntilReopened()
    {
        var stream = new FaultingStream { FailWritesAfterBytes = JournalTestData.HeaderSize + 40 };
        using var writer = JournalWriter.CreateOnStream(stream, Key);
        Assert.Throws<IOException>(() => writer.Append(Entry()));
        var ex = Assert.Throws<InvalidOperationException>(() => writer.Append(Entry()));
        Assert.Contains("Reopen the segment with OpenForAppend", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Append_AfterFlushFault_ThrowsInvalidOperation()
    {
        var stream = new FaultingStream();
        using var writer = JournalWriter.CreateOnStream(stream, Key);
        stream.FailNextFlush = true; // after create: Phase 0's Create flushes the header (R127, F16)
        Assert.Throws<IOException>(() => writer.Append(Entry()));
        Assert.Throws<InvalidOperationException>(() => writer.Append(Entry()));
    }

    [Fact]
    public void TornWrite_OnDisk_VerifyReportsTruncatedTail_AndOpenForAppendRefuses()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "segment.hmj");
        using (var w = JournalWriter.Create(path, Key)) { w.Append(Entry()); w.Append(Entry()); }
        using (var f = File.Open(path, FileMode.Open)) f.SetLength(f.Length - 7);
        var v = JournalVerifier.Verify(path);
        Assert.False(v.IsIntact);
        Assert.Equal(JournalProblem.TruncatedTail, v.Problem);
        Assert.Equal(1ul, v.RecordCount);
        Assert.Throws<JournalCorruptException>(() => JournalWriter.OpenForAppend(path, Key));
    }
}
