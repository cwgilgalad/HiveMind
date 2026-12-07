using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class RegistryNamesTests
{
    [Fact]
    public void ForDisplay_ReplacesEachNulWithU2400() =>
        Assert.Equal("a\u2400\u2400b", RegistryNames.ForDisplay("a\0\0b"));

    [Fact]
    public void RootNames()
    {
        Assert.Equal("HKLM", RegistryNames.RootShortName(RootKey.LocalMachine));
        Assert.Equal("HKCC", RegistryNames.RootShortName(RootKey.CurrentConfig));
        Assert.Equal("HKEY_CLASSES_ROOT", RegistryNames.RootFullName(RootKey.ClassesRoot));
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"a\b")]
    public void IsValidKeyName_InvalidName_GivesReason(string name)
    {
        Assert.False(RegistryNames.IsValidKeyName(name, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void IsValidKeyName_NulAndSpaces_ValidWithoutReason()
    {
        Assert.True(RegistryNames.IsValidKeyName(" a\0b ", out var reason));
        Assert.Null(reason);
    }
}
