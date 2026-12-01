using System.Runtime.InteropServices;
using HiveMind.Core;
using HiveMind.Testing;

namespace HiveMind.Interop.Tests;

[Collection(ProcessWideCollection.Name)]
public sealed partial class ProcessHardeningTests
{
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadLibraryW(string name);

    [Fact]
    public void Apply_ReturnsTrue_AndIsIdempotent()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.True(ProcessHardening.Apply());
        Assert.True(ProcessHardening.Apply());
    }

    [Fact]
    public void AfterApply_DllInCurrentDirectory_IsNotLoadedByName()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        File.Copy(typeof(BuildInfo).Assembly.Location, Path.Combine(dir.Path, "hm-plant.dll"));
        var previous = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = dir.Path;
            Assert.True(ProcessHardening.Apply());
            Assert.Equal(nint.Zero, LoadLibraryW("hm-plant.dll"));
            Assert.Equal(126, Marshal.GetLastPInvokeError()); // ERROR_MOD_NOT_FOUND
        }
        finally { Environment.CurrentDirectory = previous; }
    }
}
