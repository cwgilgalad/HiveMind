using HiveMind.Core.Platform;

namespace HiveMind.Core.Tests.Platform;

public sealed class FileSystemProblemsTests
{
    [Theory]
    [InlineData("FAT32")]
    [InlineData("exFAT")]
    [InlineData("FAT")]
    [InlineData("fat32")]
    public void Describe_FatFamily_HasNoPermissions(string fs)
    {
        Assert.Equal(FileSystemProblems.NoPermissions, FileSystemProblems.Describe(fs));
    }

    [Fact]
    public void Describe_Ntfs_IsNull()
    {
        Assert.Null(FileSystemProblems.Describe("NTFS"));
        Assert.Null(FileSystemProblems.Describe("ReFS"));
    }

    [Fact]
    public void Describe_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => FileSystemProblems.Describe(null!));
    }

    [Fact]
    public void FolderProblem_Keys_AreDistinctAndIncludeNoPermissions()
    {
        Assert.Equal(6, FolderProblem.Keys.Count);
        Assert.Equal(6, FolderProblem.Keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Contains("FileSystem_NoPermissions", FolderProblem.Keys);
    }
}
