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
}
