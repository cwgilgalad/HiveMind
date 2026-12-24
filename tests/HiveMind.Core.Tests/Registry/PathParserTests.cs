using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class PathParserTests
{
    private const string Sid = "S-1-5-21-1000-1000-1000-1001";

    [Theory]
    [InlineData(@"HKLM\SOFTWARE\Microsoft", PathSyntax.Abbreviated)]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.Full)]
    [InlineData(@"Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.RegeditAddress)]
    [InlineData(@"Ordinateur\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.RegeditAddress)]
    [InlineData(@"My Computer\HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.RegeditAddress)]
    [InlineData(@"HKLM:\SOFTWARE\Microsoft", PathSyntax.PowerShellDrive)]
    [InlineData(@"Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.PowerShellProvider)]
    [InlineData(@"Microsoft.PowerShell.Core\Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft", PathSyntax.PowerShellProvider)]
    [InlineData(@"\REGISTRY\MACHINE\SOFTWARE\Microsoft", PathSyntax.Native)]
    [InlineData(@"[HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft]", PathSyntax.RegHeader)]
    [InlineData(@"[-HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft]", PathSyntax.RegHeader)]
    [InlineData(@"  ""hklm\software\microsoft\""  ", PathSyntax.Abbreviated)]
    [InlineData(@"HKLM\\SOFTWARE\\Microsoft", PathSyntax.Abbreviated)]
    public void Parse_EverySyntax_SameKey(string text, PathSyntax syntax)
    {
        var r = PathParser.Parse(text)!;
        Assert.Equal(RegistryPath.ForRoot(RootKey.LocalMachine).Child("SOFTWARE").Child("Microsoft"), r.Key);
        Assert.Equal(syntax, r.Syntax);
        Assert.Null(r.ValueName);
    }

    [Theory]
    [InlineData(@"reg add ""HKLM\SOFTWARE\Contoso"" /v Start /t REG_DWORD /d 3 /f", "Start")]
    [InlineData(@"reg query HKLM\SOFTWARE\Contoso /ve", "")]
    [InlineData(@"REG.EXE delete ""HKLM\SOFTWARE\Contoso"" /v ""Two Words"" /f", "Two Words")]
    public void Parse_RegExeLine_KeyAndValue(string text, string value)
    {
        var r = PathParser.Parse(text)!;
        Assert.Equal(PathSyntax.RegExeCommand, r.Syntax);
        Assert.Equal("Contoso", r.Key.Leaf);
        Assert.Equal(value, r.ValueName);
    }

    [Theory]
    [InlineData(@"Set-ItemProperty -Path 'HKLM:\SOFTWARE\Contoso' -Name Start -Value 3", "Start")]
    [InlineData(@"Get-ItemProperty -LiteralPath ""Registry::HKEY_LOCAL_MACHINE\SOFTWARE\Contoso""", null)]
    [InlineData(@"New-Item HKLM:\SOFTWARE\Contoso -Force", null)]
    [InlineData(@"Get-ItemProperty -Path HKLM:\SOFTWARE\Contoso -Name '(Default)'", "")]
    [InlineData(@"New-ItemProperty -Path HKLM:\SOFTWARE\Contoso -Name '(default) copy' -Value 1", "(default) copy")]
    public void Parse_PowerShellLine(string text, string? value)
    {
        var r = PathParser.Parse(text)!;
        Assert.Equal(PathSyntax.PowerShellCommand, r.Syntax);
        Assert.Equal("Contoso", r.Key.Leaf);
        Assert.Equal(value, r.ValueName);
    }

    [Fact]
    public void Parse_NativeUserPath_MapsCurrentUserSidToHkcu()
    {
        Assert.Equal(RootKey.CurrentUser, PathParser.Parse($@"\REGISTRY\USER\{Sid}\Software", Sid)!.Key.Root);
        Assert.Equal(RootKey.Users, PathParser.Parse($@"\REGISTRY\USER\{Sid}\Software")!.Key.Root);
    }

    [Theory]
    [InlineData(@"HKEY_CLASSES_ROOT", RootKey.ClassesRoot)]
    [InlineData(@"HKCR\.txt", RootKey.ClassesRoot)]
    [InlineData(@"HKU\.DEFAULT", RootKey.Users)]
    [InlineData(@"HKCC\Software", RootKey.CurrentConfig)]
    [InlineData(@"hkcu:\Software", RootKey.CurrentUser)]
    [InlineData(@"HKCR:\.txt", RootKey.ClassesRoot)]
    [InlineData(@"HKU:\.DEFAULT", RootKey.Users)]
    [InlineData(@"HKCC:\Software", RootKey.CurrentConfig)]
    public void Parse_Roots(string text, RootKey root) => Assert.Equal(root, PathParser.Parse(text)!.Key.Root);

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"HKXX\Software")]
    [InlineData(@"HKEY_LOCAL_MACHINE:\SOFTWARE")]
    [InlineData(@"Ordinateur\HKLM\SOFTWARE")]
    [InlineData(@"Ordinateur\Bureau\HKEY_LOCAL_MACHINE\SOFTWARE")]
    [InlineData(@"C:\HKEY_LOCAL_MACHINE\SOFTWARE")]
    public void Parse_NotARegistryPath_ReturnsNull(string text) => Assert.Null(PathParser.Parse(text));

    [Theory]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso ", "Contoso ")]
    [InlineData("HKLM\\SOFTWARE\\Contoso\t", "Contoso\t")]
    [InlineData(@"HKLM\SOFTWARE\Contoso", "Contoso")]
    [InlineData("\"HKLM\\SOFTWARE\\Contoso\"", "Contoso")]
    [InlineData("reg query \"HKLM\\SOFTWARE\\Contoso\" /ve", "Contoso")]
    public void ParseSaved_KeepsWhiteSpaceAtTheEndOfTheName(string text, string leaf)
    {
        // The registry allows a name that ends in white space, beside one that doesn't.
        Assert.Equal(leaf, PathParser.ParseSaved(text)!.Key.Leaf);
        Assert.Equal("Contoso", PathParser.Parse(text)!.Key.Leaf);
    }

    [Fact]
    public void ParseSaved_NotARegistryPath_ReturnsNull() => Assert.Null(PathParser.ParseSaved("not a path "));

    // A slash, "." and ".." are ordinary characters in a key name, never steps in a path.
    [Fact]
    public void Parse_PathLikeNames_AreKeptAsNames() =>
        Assert.Equal(
            RegistryPath.Create(RootKey.LocalMachine, ["SOFTWARE", "a/b", "..", "."]),
            PathParser.Parse(@"HKLM\SOFTWARE\a/b\..\.")!.Key);

    [Fact]
    public void Parse_SegmentOver255_ReturnsNull() =>
        Assert.Null(PathParser.Parse(@"HKLM\" + new string('x', 256)));

    [Fact]
    public void Parse_Over64KiBOfText_ReturnsNullWithoutScanning() =>
        Assert.Null(PathParser.Parse(@"HKLM\" + new string('x', 70_000)));

    [Fact]
    public void Parse_Over64KiBBeforeTrimming_ReturnsNull() =>
        Assert.Null(PathParser.Parse(@"HKLM\SOFTWARE" + new string(' ', 65_536)));
}
