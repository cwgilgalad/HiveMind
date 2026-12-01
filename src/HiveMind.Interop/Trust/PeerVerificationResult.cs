namespace HiveMind.Interop.Trust;

/// <summary>The first check a peer failed, in the order <see cref="PeerVerifier"/> runs them.</summary>
public enum PeerTrustFailure
{
    /// <summary>Every check passed.</summary>
    None,

    /// <summary>The peer couldn't be opened, or doesn't sit directly in the install folder.</summary>
    NotInInstallDirectory,

    /// <summary>The peer's embedded Authenticode signature is missing or doesn't verify.</summary>
    SignatureInvalid,

    /// <summary>The peer's signer doesn't have the expected common name.</summary>
    UnexpectedPublisher,

    /// <summary>The catalog couldn't be opened, doesn't verify, or has a different signer.</summary>
    CatalogInvalid,

    /// <summary>The signed catalog doesn't list the peer's SHA-256 hash.</summary>
    NotInCatalog,
}

/// <summary>The outcome of <see cref="PeerVerifier.Verify"/>.</summary>
/// <param name="Failure">The first check that failed, or <see cref="PeerTrustFailure.None"/>.</param>
/// <param name="Detail">Why it failed, naming the Win32 error or HRESULT when there is one.</param>
public sealed record PeerVerificationResult(PeerTrustFailure Failure, string? Detail)
{
    /// <summary><see langword="true"/> only when every check passed.</summary>
    public bool IsTrusted => Failure == PeerTrustFailure.None;
}
