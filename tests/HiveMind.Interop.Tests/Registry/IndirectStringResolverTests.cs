using HiveMind.Interop.Registry;

namespace HiveMind.Interop.Tests.Registry;

public sealed class IndirectStringResolverTests
{
    [Theory]
    [InlineData(@"\\server\share\x.dll")]
    [InlineData(@"\\?\UNC\server\share\x.dll")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"x.dll")]
    [InlineData(@"C:x.dll")]
    [InlineData(@"..\x.dll")]
    [InlineData(@"file://server/x.dll")]
    public void IsAllowedResourcePath_RefusesNetworkAndRelative(string path) =>
        Assert.False(IndirectStringResolver.IsAllowedResourcePath(path));

    [Theory]
    [InlineData(@"C:\Windows\..\x.dll")]
    [InlineData(@"C:\Windows\System32\..")]
    [InlineData(@"C:/Windows/System32/shell32.dll")]
    [InlineData(@"\\?\C:\Windows\System32\shell32.dll")]
    [InlineData(@"C:\Windows\System32\shell32.dll:stream")]
    public void IsAllowedResourcePath_RefusesDotDotAndOddForms(string path) =>
        Assert.False(IndirectStringResolver.IsAllowedResourcePath(path));

    [Fact] public void IsAllowedResourcePath_System32Dll_Allowed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.True(IndirectStringResolver.IsAllowedResourcePath(
            Path.Combine(Environment.SystemDirectory, "shell32.dll")));
    }

    [Fact] public void Resolve_UncOrRelativePath_ReturnsNull()
    {
        var r = new IndirectStringResolver();
        Assert.Null(r.Resolve(@"@\\hivemind-test.invalid\share\x.dll,-1"));
        Assert.Null(r.Resolve(@"@x.dll,-1"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("@")]
    [InlineData("@,-1")]
    [InlineData(@"@%HIVEMIND_TEST_UNSET_VARIABLE%\x.dll,-1")]
    public void Resolve_MalformedInput_ReturnsNullWithoutThrowing(string source) =>
        Assert.Null(new IndirectStringResolver().Resolve(source));

    // R129: a file that is not a resource module, or a resource id it does not hold, gives null.
    [Theory]
    [InlineData(@"@%SystemRoot%\win.ini,-1")]
    [InlineData(@"@%SystemRoot%\system32\shell32.dll,-2147483647")]
    public void Resolve_LoadFailure_ReturnsNull(string source)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Null(new IndirectStringResolver().Resolve(source));
    }

    [Fact] public void Resolve_LocalShell32String_ReturnsText()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.False(string.IsNullOrEmpty(
            new IndirectStringResolver().Resolve(@"@%SystemRoot%\system32\shell32.dll,-21769")));
    }
}
