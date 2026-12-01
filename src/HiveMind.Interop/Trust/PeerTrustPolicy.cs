namespace HiveMind.Interop.Trust;

/// <summary>
/// What a peer (the UI, as seen by the broker, or the broker, as seen by the UI) must satisfy to be
/// trusted (spec section 8.3).
/// </summary>
/// <param name="InstallDirectory">The folder the peer must sit in directly. Subfolders don't count.</param>
/// <param name="CatalogPath">The signed release catalog that must list the peer's SHA-256 hash.</param>
/// <param name="ExpectedSignerCommonName">
/// The common name that the peer's signer and the catalog's signer must both have, compared ordinally.
/// </param>
public sealed record PeerTrustPolicy(string InstallDirectory, string CatalogPath, string ExpectedSignerCommonName)
{
    /// <summary>The release signer. Many projects share it, so the catalog check matters.</summary>
    public const string ReleaseSigner = "SignPath Foundation";

    /// <summary>The local test certificate that eng/signing/New-DevCertificate.ps1 creates.</summary>
    public const string DevSigner = "HiveMind Dev Signing";

    // The release catalog's file name in the install folder.
    private const string CatalogFileName = "HiveMind.cat";

    /// <summary>
    /// The policy for a HiveMind installation in <paramref name="installDirectory"/>: its catalog is
    /// <c>HiveMind.cat</c> in that folder. Debug builds trust the local test certificate
    /// (<see cref="DevSigner"/>), and Release builds trust only <see cref="ReleaseSigner"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="installDirectory"/> is null or empty.</exception>
    public static PeerTrustPolicy ForInstallDirectory(string installDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(installDirectory);
#if DEBUG
        const string signer = DevSigner;
#else
        const string signer = ReleaseSigner;
#endif
        return new PeerTrustPolicy(installDirectory, Path.Combine(installDirectory, CatalogFileName), signer);
    }
}
