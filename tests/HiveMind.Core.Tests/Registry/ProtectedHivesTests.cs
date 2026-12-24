using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class ProtectedHivesTests
{
    static RegistryPath Hklm(params string[] s) => RegistryPath.Create(RootKey.LocalMachine, s);

    [Theory]
    [InlineData("SAM")] [InlineData("sam")] [InlineData("SECURITY")]
    public void IsProtected_SamAndSecurity(string name) => Assert.True(ProtectedHives.IsProtected(Hklm(name)));
    [Fact] public void IsProtected_Descendants() => Assert.True(ProtectedHives.IsProtected(Hklm("SAM", "SAM", "Domains")));
    [Theory]
    [InlineData("SAMPLE")] [InlineData("SOFTWARE")] [InlineData("SECURITYX")]
    public void IsProtected_LookAlikes_AreNot(string name) => Assert.False(ProtectedHives.IsProtected(Hklm(name)));
    [Fact] public void IsProtected_OtherRoots_AreNot() =>
        Assert.False(ProtectedHives.IsProtected(RegistryPath.ForRoot(RootKey.Users).Child("SAM")));
    [Theory]
    [InlineData(@"\REGISTRY\MACHINE\SAM")] [InlineData(@"\REGISTRY\MACHINE\sam\sam")] [InlineData(@"\REGISTRY\MACHINE\SECURITY\")]
    [InlineData(@"\Registry\Machine\Security\Policy\Secrets")]
    public void IsProtectedNativePath_SamSecurityAndBelow(string path) => Assert.True(ProtectedHives.IsProtectedNativePath(path));
    [Theory]
    [InlineData(@"\REGISTRY\MACHINE\SAMPLE")] [InlineData(@"\REGISTRY\MACHINE\SOFTWARE")] [InlineData(@"\REGISTRY\USER\SAM")]
    [InlineData(@"\REGISTRY\MACHINE\SECURITYX\SAM")] [InlineData(@"\REGISTRY\MACHINE")] [InlineData("")]
    public void IsProtectedNativePath_LookAlikes_AreNot(string path) => Assert.False(ProtectedHives.IsProtectedNativePath(path));
    [Fact] public void IsProtectedNativePath_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => ProtectedHives.IsProtectedNativePath(null!));
}
