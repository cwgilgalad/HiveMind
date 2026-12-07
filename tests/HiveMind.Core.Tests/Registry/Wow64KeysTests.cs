using HiveMind.Core.Registry;

namespace HiveMind.Core.Tests.Registry;

public sealed class Wow64KeysTests
{
    [Theory]
    [InlineData(@"HKLM\SOFTWARE\Contoso", Wow64Status.Redirected)]
    [InlineData(@"HKLM\SOFTWARE\WOW6432Node\Contoso", Wow64Status.Wow64Node)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Rpc", Wow64Status.Shared)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\COM3", Wow64Status.Shared)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Cryptography\Calais\Readers", Wow64Status.Shared)]
    [InlineData(@"HKCR\CLSID\{00000000-0000-0000-0000-000000000000}", Wow64Status.Redirected)]
    [InlineData(@"HKCR\.txt", Wow64Status.Shared)]
    [InlineData(@"HKLM\SYSTEM\CurrentControlSet", Wow64Status.NotAffected)]
    [InlineData(@"HKLM\SOFTWARE", Wow64Status.NotAffected)]
    public void Classify(string path, Wow64Status expected) =>
        Assert.Equal(expected, Wow64Keys.Classify(PathParser.Parse(path)!.Key));

    // The two halves of HKCR classify as HKCR does; names match ignoring case; a WOW6432Node segment
    // wins under any root; a shared key's subkeys are shared, and look-alike names are not.
    [Theory]
    [InlineData(@"HKLM\SOFTWARE\Classes\Interface\{00000000-0000-0000-0000-000000000000}", Wow64Status.Redirected)]
    [InlineData(@"HKLM\SOFTWARE\Classes\.txt", Wow64Status.Shared)]
    [InlineData(@"HKLM\SOFTWARE\Classes", Wow64Status.Shared)]
    [InlineData(@"HKCU\Software\Classes\Media Type", Wow64Status.Redirected)]
    [InlineData(@"HKCU\Software\Classes\AppID", Wow64Status.Shared)]
    [InlineData(@"HKCU\Software\Contoso", Wow64Status.NotAffected)]
    [InlineData(@"HKCR", Wow64Status.Shared)]
    [InlineData(@"hkcr\clsid", Wow64Status.Redirected)]
    [InlineData(@"hklm\software\wow6432node", Wow64Status.Wow64Node)]
    [InlineData(@"HKCR\Wow6432Node\CLSID", Wow64Status.Wow64Node)]
    [InlineData(@"HKU\S-1-5-18\Software\WOW6432Node\Contoso", Wow64Status.Wow64Node)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\app.exe", Wow64Status.Shared)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\Shared Tools\MSInfo", Wow64Status.Shared)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft\RpcX", Wow64Status.Redirected)]
    [InlineData(@"HKLM\SOFTWARE\Microsoft", Wow64Status.Redirected)]
    [InlineData(@"HKLM", Wow64Status.NotAffected)]
    [InlineData(@"HKCC\Software", Wow64Status.NotAffected)]
    public void Classify_ClassesHalvesCaseAndSubkeys(string path, Wow64Status expected) =>
        Assert.Equal(expected, Wow64Keys.Classify(PathParser.Parse(path)!.Key));

    // A user's classes seen through HKU classify as HKCU\Software\Classes does (R131).
    [Theory]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001_Classes\CLSID\{00000000-0000-0000-0000-000000000000}", Wow64Status.Redirected)]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001_Classes\.txt", Wow64Status.Shared)]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001_Classes", Wow64Status.Shared)]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001\Software\Classes\Interface", Wow64Status.Redirected)]
    [InlineData(@"HKU\.DEFAULT\Software\Classes\CLSID", Wow64Status.Redirected)]
    [InlineData(@"HKU\.DEFAULT\Software\Classes\AppID", Wow64Status.Shared)]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001\Software\Contoso", Wow64Status.NotAffected)]
    [InlineData(@"HKU\S-1-5-21-1000-1000-1000-1001", Wow64Status.NotAffected)]
    public void Classify_UserClassesBelowHku(string path, Wow64Status expected) =>
        Assert.Equal(expected, Wow64Keys.Classify(PathParser.Parse(path)!.Key));
}
