using HiveMind.Core;
using HiveMind.Interop.Trust;
using HiveMind.Testing;

namespace HiveMind.Interop.Tests.Trust;

public sealed class PeerVerifierTests
{
    private static string? Root => Environment.GetEnvironmentVariable("HIVEMIND_TRUST_FIXTURES");
    private static void RequireFixtures() => Assert.SkipUnless(OperatingSystem.IsWindows() && Root is not null, "Run eng/signing/New-TrustFixtures.ps1 and set HIVEMIND_TRUST_FIXTURES");
    private static PeerTrustPolicy Policy(string folder = "Install Dir Ü") =>
        new(Path.Combine(Root!, folder), Path.Combine(Root!, folder, "HiveMind.cat"), "HiveMind Dev Signing");
    private static PeerTrustFailure Check(string relative, string folder = "Install Dir Ü") =>
        PeerVerifier.Verify(Path.Combine(Root!, relative), Policy(folder)).Failure;

    [Fact] public void TrustedPeer_IsTrusted() { RequireFixtures(); Assert.Equal(PeerTrustFailure.None, Check(@"Install Dir Ü\TrustProbe.exe")); }
    [Fact] public void PeerOutsideInstallDirectory_FailsNotInInstallDirectory() { RequireFixtures(); Assert.Equal(PeerTrustFailure.NotInInstallDirectory, Check(@"Outside\TrustProbe.exe")); }
    [Fact] public void PeerReachedThroughJunction_FailsNotInInstallDirectory() { RequireFixtures(); Assert.Equal(PeerTrustFailure.NotInInstallDirectory, Check(@"Install Dir Ü\Linked\TrustProbe.exe")); }
    [Fact] public void UnsignedPeer_FailsSignatureInvalid() { RequireFixtures(); Assert.Equal(PeerTrustFailure.SignatureInvalid, Check(@"Install Dir Ü\Unsigned.exe")); }
    [Fact] public void OtherPublisher_FailsUnexpectedPublisher() { RequireFixtures(); Assert.Equal(PeerTrustFailure.UnexpectedPublisher, Check(@"Install Dir Ü\OtherPublisher.exe")); }
    [Fact] public void SignedButNotInCatalog_FailsNotInCatalog() { RequireFixtures(); Assert.Equal(PeerTrustFailure.NotInCatalog, Check(@"Install Dir Ü\Late.exe")); }
    [Fact] public void TamperedCatalog_FailsCatalogInvalid() { RequireFixtures(); Assert.Equal(PeerTrustFailure.CatalogInvalid, Check(@"Tampered\TrustProbe.exe", "Tampered")); }

    [Fact]
    public void ForInstallDirectory_UsesHiveMindCatalogAndBuildSpecificSigner()
    {
        var installDirectory = Path.Combine(Path.GetTempPath(), "HiveMind Install");
        var policy = PeerTrustPolicy.ForInstallDirectory(installDirectory);
        Assert.Equal(Path.Combine(installDirectory, "HiveMind.cat"), policy.CatalogPath);
#if DEBUG
        Assert.Equal(PeerTrustPolicy.DevSigner, policy.ExpectedSignerCommonName);
#else
        Assert.Equal(PeerTrustPolicy.ReleaseSigner, policy.ExpectedSignerCommonName);
#endif
    }

    // These two need no fixtures, so the WinVerifyTrust interop also runs on dev machines and ARM64.
    [Fact]
    public void PeerThatDoesNotExist_FailsNotInInstallDirectory()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var installDirectory = new TempDirectory();
        var result = PeerVerifier.Verify(Path.Combine(installDirectory.Path, "Missing.exe"), TempPolicy(installDirectory.Path));
        Assert.Equal(PeerTrustFailure.NotInInstallDirectory, result.Failure);
        Assert.False(result.IsTrusted);
    }

    [Fact]
    public void UnsignedFileInInstallDirectory_FailsSignatureInvalid()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var installDirectory = new TempDirectory();
        var peer = Path.Combine(installDirectory.Path, "Unsigned.dll");
        File.Copy(typeof(BuildInfo).Assembly.Location, peer);
        var result = PeerVerifier.Verify(peer, TempPolicy(installDirectory.Path));
        Assert.Equal(PeerTrustFailure.SignatureInvalid, result.Failure);
        Assert.False(result.IsTrusted);
    }

    private static PeerTrustPolicy TempPolicy(string installDirectory) =>
        new(installDirectory, Path.Combine(installDirectory, "HiveMind.cat"), PeerTrustPolicy.DevSigner);
}
