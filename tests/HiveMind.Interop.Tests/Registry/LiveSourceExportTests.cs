using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Interop.Registry;
using HiveMind.TestKit;
using Microsoft.Win32.SafeHandles;

namespace HiveMind.Interop.Tests.Registry;

// Exports through LiveSource over a throwaway app hive mapped to HKLM, so nothing here reads or
// writes the live registry (R120).
public sealed class LiveSourceExportTests
{
    const uint RegSz = 1;
    const string LinkLoopReason = "The key is a symbolic link back into the export, which would repeat it without end";
    const string LockedReason = "SAM and SECURITY are locked";

    static RegistryPath Hklm(params string[] names) => RegistryPath.Create(RootKey.LocalMachine, names);

    [Fact] public void Export_RealLinkLoop_Terminates()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using var scope = NulNames.CreateKey(hive.Root, "scope");
        NulNames.SetValue(scope, "v", RegSz, "o\0n\0e\0\0\0"u8.ToArray());
        using var link = NulNames.TryCreateLink(scope, "loop", NulNames.GetNtPath(scope));
        Assert.SkipWhen(link is null, "App hives refuse symbolic links on this Windows build");
        Assert.SkipWhen(!LiveSourceTests.FollowsLink(hive, @"scope\loop"), "App hives refuse symbolic links on this Windows build");
        var source = LiveSource.ForRoots(new Dictionary<RootKey, SafeRegistryHandle> { [RootKey.LocalMachine] = hive.Root });

        // Without R151 the walk nests scope\loop\loop... without end; the minute turns a hang into a
        // failure.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        using var stream = new MemoryStream();
        var result = new RegFileExporter(source).Export(
            new ExportScope(Hklm("scope"), RegistryBitness.Bits64, IncludeSubkeys: true),
            RegFileFormat.Regedit5,
            stream,
            progress: null,
            timeout.Token);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(1, result.ValuesWritten);
        Assert.Equal([new SkippedItem(Hklm("scope", "loop"), null, LinkLoopReason)], result.Skipped);
    }

    // Windows never follows a link inside an app hive back into it (see LiveSourceTests.FollowsLink),
    // but it does create one that points into SAM, so this runs wherever links can be made. LiveSource
    // describes the link without following it, and the walk skips it as locked (R151, SEC-06).
    [Fact] public void Export_RealLinkIntoSam_IsSkippedAsLocked()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var hive = TempHive.Create();
        using var scope = NulNames.CreateKey(hive.Root, "scope");
        NulNames.SetValue(scope, "v", RegSz, "o\0n\0e\0\0\0"u8.ToArray());
        using var link = NulNames.TryCreateLink(scope, "evil", @"\REGISTRY\MACHINE\SAM\SAM");
        Assert.SkipWhen(link is null, "App hives refuse symbolic links on this Windows build");
        var source = LiveSource.ForRoots(new Dictionary<RootKey, SafeRegistryHandle> { [RootKey.LocalMachine] = hive.Root });

        using var stream = new MemoryStream();
        var result = new RegFileExporter(source).Export(
            new ExportScope(Hklm("scope"), RegistryBitness.Bits64, IncludeSubkeys: true),
            RegFileFormat.Regedit5,
            stream,
            progress: null,
            TestContext.Current.CancellationToken);
        Assert.Equal(1, result.KeysWritten);
        Assert.Equal(1, result.ValuesWritten);
        Assert.Equal([new SkippedItem(Hklm("scope", "evil"), null, LockedReason)], result.Skipped);
    }
}
