using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class PathFormatterTests
{
    private const string Sid = "S-1-5-21-1000-1000-1000-1001";

    private static RegistryPath Contoso { get; } =
        RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Contoso");

    [Theory]
    [InlineData(PathFormat.Abbreviated, @"HKLM\SOFTWARE\Contoso")]
    [InlineData(PathFormat.Full, @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso")]
    [InlineData(PathFormat.PowerShell, @"HKLM:\SOFTWARE\Contoso")]
    [InlineData(PathFormat.Native, @"\REGISTRY\MACHINE\SOFTWARE\Contoso")]
    [InlineData(PathFormat.RegHeader, @"[HKEY_LOCAL_MACHINE\SOFTWARE\Contoso]")]
    [InlineData(PathFormat.RegExe, @"""HKLM\SOFTWARE\Contoso""")]
    public void Format_EachFormat(PathFormat format, string expected) =>
        Assert.Equal(expected, PathFormatter.Format(Contoso, format));

    [Fact]
    public void Format_PowerShell_UsesProviderPathForRootsWithoutADrive() =>
        Assert.Equal(@"Registry::HKEY_USERS\.DEFAULT",
            PathFormatter.Format(RegistryPath.ForRoot(RootKey.Users).Child(".DEFAULT"), PathFormat.PowerShell));

    [Fact]
    public void Native_Hkcu_NeedsTheSid()
    {
        var p = RegistryPath.ForRoot(RootKey.CurrentUser).Child("Software");
        Assert.False(PathFormatter.CanFormat(p, PathFormat.Native));
        Assert.Equal(@"\REGISTRY\USER\" + Sid + @"\Software", PathFormatter.Format(p, PathFormat.Native, Sid));
    }

    [Fact]
    public void Native_Hkcr_IsNotOffered()
    {
        var p = RegistryPath.ForRoot(RootKey.ClassesRoot).Child(".txt");
        Assert.False(PathFormatter.CanFormat(p, PathFormat.Native, Sid));
        Assert.Contains("merges", PathFormatter.CannotFormatReason(p, PathFormat.Native, Sid));
    }

    [Fact]
    public void Native_Hkcc_MapsToTheHardwareProfile() =>
        Assert.Equal(@"\REGISTRY\MACHINE\SYSTEM\CurrentControlSet\Hardware Profiles\Current\Software",
            PathFormatter.Format(RegistryPath.ForRoot(RootKey.CurrentConfig).Child("Software"), PathFormat.Native));

    [Fact]
    public void CanFormat_NameWithNul_FalseForRegHeaderAndRegExe()
    {
        var p = Contoso.Child("a\0b");
        Assert.False(PathFormatter.CanFormat(p, PathFormat.RegHeader));
        Assert.False(PathFormatter.CanFormat(p, PathFormat.RegExe));
        Assert.True(PathFormatter.CanFormat(p, PathFormat.Native));
    }

    [Fact]
    public void CanFormat_NameWithQuoteOrLineBreak_FalseForRegExe()
    {
        var quote = Contoso.Child("a\"b");
        Assert.True(PathFormatter.CanFormat(quote, PathFormat.RegHeader));
        Assert.False(PathFormatter.CanFormat(quote, PathFormat.RegExe));
        Assert.Throws<ArgumentException>(() => PathFormatter.Format(quote, PathFormat.RegExe));
        foreach (var name in new[] { "a\rb", "a\nb" })
        {
            var lineBreak = Contoso.Child(name);
            Assert.False(PathFormatter.CanFormat(lineBreak, PathFormat.RegHeader));
            Assert.False(PathFormatter.CanFormat(lineBreak, PathFormat.RegExe));
            Assert.True(PathFormatter.CanFormat(lineBreak, PathFormat.Native));
        }
    }

    // R132: pasting trims surrounding whitespace, so a name that ends in a space survives a copy and
    // a paste only in the quoted reg.exe form and the bracketed .reg header.
    [Fact]
    public void FormatThenParse_TrailingSpace_SurvivesOnlyTheQuotedForms()
    {
        var p = Contoso.Child("Run ");
        Assert.Equal(p, PathParser.Parse(PathFormatter.Format(p, PathFormat.RegExe))!.Key);
        Assert.Equal(p, PathParser.Parse(PathFormatter.Format(p, PathFormat.RegHeader))!.Key);
        Assert.Equal(Contoso.Child("Run"), PathParser.Parse(PathFormatter.Format(p, PathFormat.Abbreviated))!.Key);
    }

    [Theory]
    [InlineData(PathFormat.Abbreviated)]
    [InlineData(PathFormat.Full)]
    [InlineData(PathFormat.PowerShell)]
    [InlineData(PathFormat.Native)]
    [InlineData(PathFormat.RegHeader)]
    [InlineData(PathFormat.RegExe)]
    public void FormatThenParse_RoundTrips(PathFormat format) =>
        Assert.Equal(Contoso, PathParser.Parse(PathFormatter.Format(Contoso, format, Sid), Sid)!.Key);
}
