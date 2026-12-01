using System.Security.Cryptography;
using HiveMind.Core.Crypto;
using HiveMind.Interop.Crypto;
using HiveMind.Testing;

namespace HiveMind.Interop.Tests;

[Collection(ProcessWideCollection.Name)]
public sealed class DpapiKeyProtectorTests
{
    private static readonly byte[] _secret = [.. Enumerable.Range(0, 32).Select(i => (byte)(i * 7))];

    [Fact]
    public void CurrentUser_ProtectThenUnprotect_RoundTrips()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var protector = new DpapiKeyProtector(DataProtectionScope.CurrentUser);
        var blob = protector.Protect(_secret);
        Assert.NotEqual(_secret, blob);
        Assert.Equal(_secret, protector.Unprotect(blob));
    }

    [Fact]
    public void LocalMachine_ProtectThenUnprotect_RoundTrips()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var protector = new DpapiKeyProtector(DataProtectionScope.LocalMachine);
        var blob = protector.Protect(_secret);
        Assert.NotEqual(_secret, blob);
        Assert.Equal(_secret, protector.Unprotect(blob));
    }

    [Fact]
    public void Unprotect_TamperedBlob_ThrowsCryptographicException()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        var protector = new DpapiKeyProtector(DataProtectionScope.CurrentUser);
        var blob = protector.Protect(_secret);
        blob[^1] ^= 0xFF;
        Assert.Throws<CryptographicException>(() => protector.Unprotect(blob));
    }

    [Fact]
    public void Ids_AreDpapiUserAndDpapiMachine()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Equal("dpapi-user", new DpapiKeyProtector(DataProtectionScope.CurrentUser).Id);
        Assert.Equal("dpapi-machine", new DpapiKeyProtector(DataProtectionScope.LocalMachine).Id);
    }

    [Fact]
    public void Constructor_UnknownScope_ThrowsArgumentOutOfRange()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        Assert.Throws<ArgumentOutOfRangeException>(() => new DpapiKeyProtector((DataProtectionScope)2));
    }

    [Fact]
    public void WithMasterKeyStore_CreatesAndReloads()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");
        using var dir = new TempDirectory();
        var path = Path.Combine(dir.Path, "keys", "masterkey.bin");
        var protector = new DpapiKeyProtector(DataProtectionScope.CurrentUser);
        using var created = MasterKeyStore.LoadOrCreate(path, protector);
        using var reloaded = MasterKeyStore.LoadOrCreate(path, protector);
        Assert.Equal(
            KeyDerivation.DeriveStoreKey(created, StoreKind.Journal),
            KeyDerivation.DeriveStoreKey(reloaded, StoreKind.Journal));
    }
}
