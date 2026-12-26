using HiveMind.Core.Storage;
using HiveMind.Testing;

namespace HiveMind.Core.Tests.Storage;

public sealed class AtomicFileTests
{
    [Fact]
    public void AtomicFile_ExistingFileSurvivesAFailedWrite()
    {
        // A read-only folder named <path>.tmp makes the write fail before the file is touched (R141).
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(path, "original");
        var blocker = Directory.CreateDirectory(path + ".tmp");
        blocker.Attributes |= FileAttributes.ReadOnly;
        try
        {
            var ex = Record.Exception(() => AtomicFile.WriteAllText(path, "replacement"));
            Assert.True(ex is IOException or UnauthorizedAccessException, $"Unexpected exception: {ex}");
            Assert.Equal("original", File.ReadAllText(path));
            Assert.True(Directory.Exists(path + ".tmp"));
        }
        finally
        {
            blocker.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    [Fact]
    public void AtomicFile_ReplacesTheFileAsUtf8WithoutABomAndLeavesNoTmp()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "settings.json");
        File.WriteAllText(path, "a much longer original that the new text must not leave a tail of");
        AtomicFile.WriteAllText(path, "caf\u00e9");
        Assert.Equal([(byte)'c', (byte)'a', (byte)'f', 0xC3, 0xA9], File.ReadAllBytes(path));
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void AtomicFile_LeftoverTmpFromACrash_IsReplaced()
    {
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "session.json");
        File.WriteAllText(path + ".tmp", "half a file from a crash, longer than the new text");
        AtomicFile.WriteAllText(path, "{}");
        Assert.Equal("{}", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
    }
}
