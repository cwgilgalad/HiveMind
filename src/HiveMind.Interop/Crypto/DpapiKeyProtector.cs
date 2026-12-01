using System.Security.Cryptography;
using HiveMind.Core.Crypto;

namespace HiveMind.Interop.Crypto;

/// <summary>
/// Protects the master key with DPAPI (spec section 7.9): CurrentUser scope for the per-user key,
/// LocalMachine scope for the machine store key.
/// </summary>
public sealed class DpapiKeyProtector : IKeyProtector
{
    private readonly DataProtectionScope _scope;

    /// <summary>Creates a protector for <paramref name="scope"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="scope"/> is neither CurrentUser nor LocalMachine.
    /// </exception>
    public DpapiKeyProtector(DataProtectionScope scope)
    {
        Id = scope switch
        {
            DataProtectionScope.CurrentUser => "dpapi-user",
            DataProtectionScope.LocalMachine => "dpapi-machine",
            _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "The scope must be CurrentUser or LocalMachine."),
        };
        _scope = scope;
    }

    /// <summary><c>dpapi-user</c> for CurrentUser, <c>dpapi-machine</c> for LocalMachine.</summary>
    public string Id { get; }

    // DPAPI's optional entropy, used as a purpose string: a blob protected for anything else doesn't
    // unprotect as the master key, and the reverse. It is public, so it is not a secret.
    private static ReadOnlySpan<byte> Entropy => "HiveMind master key v1"u8;

    /// <inheritdoc/>
    public byte[] Protect(ReadOnlySpan<byte> secret) => ProtectedData.Protect(secret, _scope, Entropy);

    /// <inheritdoc/>
    /// <exception cref="CryptographicException">DPAPI can't unprotect the blob.</exception>
    public byte[] Unprotect(ReadOnlySpan<byte> protectedData) => ProtectedData.Unprotect(protectedData, _scope, Entropy);
}
