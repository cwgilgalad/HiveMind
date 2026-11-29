using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.WinTrust;
using Windows.Win32.Storage.FileSystem;

namespace HiveMind.Interop.Trust;

/// <summary>
/// Decides whether a peer executable is a genuine part of this HiveMind installation (spec sections
/// 7.1 and 8.3). The UI runs it on the broker before launching it, and the broker runs it on the UI.
/// </summary>
public static class PeerVerifier
{
    private const uint GenericRead = 0x80000000;
    private const uint FileReadAttributes = 0x0080;

    // A Win32 path can't be longer than this, so a longer "required size" means something is wrong.
    private const int MaxPathChars = 32_768;

    // The common-name OID as the null-terminated ANSI string CertGetNameString wants.
    private static ReadOnlySpan<byte> CommonNameOid => "2.5.4.3\0"u8;

    /// <summary>
    /// Runs the checks in order and returns the first one that fails:
    /// <list type="number">
    /// <item><description>
    /// <b>Folder:</b> the peer and the install folder are opened and resolved with
    /// <c>GetFinalPathNameByHandle</c>, so junctions, symbolic links, 8.3 names and <c>..</c> can't
    /// fool it. The peer's parent must be the install folder itself (case-insensitive), not a
    /// subfolder. Otherwise <see cref="PeerTrustFailure.NotInInstallDirectory"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Signature:</b> <c>WinVerifyTrust</c> with <c>WINTRUST_ACTION_GENERIC_VERIFY_V2</c> on the
    /// embedded signature. Otherwise <see cref="PeerTrustFailure.SignatureInvalid"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Publisher:</b> the signer's common name, read from the WinVerifyTrust provider data, must
    /// equal <see cref="PeerTrustPolicy.ExpectedSignerCommonName"/> (ordinal). Otherwise
    /// <see cref="PeerTrustFailure.UnexpectedPublisher"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Catalog signature:</b> the catalog verifies the same way and has the same signer. Otherwise
    /// <see cref="PeerTrustFailure.CatalogInvalid"/>.
    /// </description></item>
    /// <item><description>
    /// <b>Catalog membership:</b> the peer's SHA-256 catalog hash (<c>CryptCATAdminAcquireContext2</c>
    /// with SHA256, then <c>CryptCATAdminCalcHashFromFileHandle2</c>) is looked up in the catalog with
    /// <c>WinVerifyTrust</c> and <c>WTD_CHOICE_CATALOG</c>, using the uppercase hex hash as the member
    /// tag. There is no SHA-1 fallback. Otherwise <see cref="PeerTrustFailure.NotInCatalog"/>.
    /// </description></item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One handle per file.</b> The peer is opened once, for reading, sharing read access only, and
    /// that one handle is used to resolve its path, to verify its signature, to compute its hash and
    /// as the catalog member file. The catalog is opened the same way and stays open from its
    /// signature check through the membership check. While the handles are open nobody can write,
    /// rename or delete either file, so every check sees the same bytes.
    /// </para>
    /// <para>
    /// <b>Revocation isn't checked</b> (<c>WTD_REVOKE_NONE</c> and <c>WTD_REVOCATION_CHECK_NONE</c>),
    /// because revocation servers are often offline. URL retrieval is limited to the local cache
    /// (<c>WTD_CACHE_ONLY_URL_RETRIEVAL</c>), so verifying never reaches the network. No UI is shown.
    /// </para>
    /// <para>
    /// Every <c>WinVerifyTrust</c> verification is closed with <c>WTD_STATEACTION_CLOSE</c>, and the
    /// catalog admin context is released, in <see langword="finally"/> blocks.
    /// </para>
    /// <para>
    /// <b>It fails closed.</b> A file that can't be opened, a Win32 error or a malformed path makes the
    /// check in progress fail, and <see cref="PeerVerificationResult.Detail"/> names the error. A peer
    /// that can't be opened is <see cref="PeerTrustFailure.NotInInstallDirectory"/>, and a catalog that
    /// can't be opened is <see cref="PeerTrustFailure.CatalogInvalid"/>.
    /// </para>
    /// </remarks>
    /// <param name="peerImagePath">The full path of the peer's executable.</param>
    /// <param name="policy">The folder, catalog and signer to check against.</param>
    /// <exception cref="ArgumentNullException">An argument or a policy member is null.</exception>
    /// <exception cref="ArgumentException">An argument or a policy member is empty.</exception>
    public static PeerVerificationResult Verify(string peerImagePath, PeerTrustPolicy policy)
    {
        ArgumentException.ThrowIfNullOrEmpty(peerImagePath);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentException.ThrowIfNullOrEmpty(policy.InstallDirectory, nameof(policy));
        ArgumentException.ThrowIfNullOrEmpty(policy.CatalogPath, nameof(policy));
        ArgumentException.ThrowIfNullOrEmpty(policy.ExpectedSignerCommonName, nameof(policy));

        // 1. Folder.
        using var peer = Open(peerImagePath, isDirectory: false, out var error);
        if (peer is null)
        {
            return Fail(PeerTrustFailure.NotInInstallDirectory, $"Can't open the peer: {error}");
        }

        var folder = CheckFolder(peer, policy.InstallDirectory, out var peerPath);
        if (folder is not null)
        {
            return folder;
        }

        // 2 and 3. Signature and publisher.
        var signature = VerifyEmbeddedSignature(
            peer,
            peerPath,
            policy.ExpectedSignerCommonName,
            PeerTrustFailure.SignatureInvalid,
            PeerTrustFailure.UnexpectedPublisher,
            "The peer");
        if (signature is not null)
        {
            return signature;
        }

        // 4. Catalog signature. The catalog stays open, unwritable, through step 5.
        using var catalog = Open(policy.CatalogPath, isDirectory: false, out error);
        if (catalog is null)
        {
            return Fail(PeerTrustFailure.CatalogInvalid, $"Can't open the catalog: {error}");
        }

        var catalogPath = FinalPath(catalog, out error);
        if (catalogPath is null)
        {
            return Fail(PeerTrustFailure.CatalogInvalid, $"Can't resolve the catalog's path: {error}");
        }

        var catalogSignature = VerifyEmbeddedSignature(
            catalog,
            catalogPath,
            policy.ExpectedSignerCommonName,
            PeerTrustFailure.CatalogInvalid,
            PeerTrustFailure.CatalogInvalid,
            "The catalog");
        if (catalogSignature is not null)
        {
            return catalogSignature;
        }

        // 5. Catalog membership.
        return VerifyCatalogMembership(peer, peerPath, catalogPath)
            ?? new PeerVerificationResult(PeerTrustFailure.None, null);
    }

    private static PeerVerificationResult? CheckFolder(SafeFileHandle peer, string installDirectory, out string peerPath)
    {
        peerPath = string.Empty;
        var resolvedPeer = FinalPath(peer, out var error);
        if (resolvedPeer is null)
        {
            return Fail(PeerTrustFailure.NotInInstallDirectory, $"Can't resolve the peer's path: {error}");
        }

        string? resolvedDirectory;
        using (var directory = Open(installDirectory, isDirectory: true, out error))
        {
            if (directory is null)
            {
                return Fail(PeerTrustFailure.NotInInstallDirectory, $"Can't open the install folder: {error}");
            }

            resolvedDirectory = FinalPath(directory, out error);
        }

        if (resolvedDirectory is null)
        {
            return Fail(PeerTrustFailure.NotInInstallDirectory, $"Can't resolve the install folder's path: {error}");
        }

        var parent = Path.GetDirectoryName(resolvedPeer);
        if (parent is null || !string.Equals(
            Path.TrimEndingDirectorySeparator(parent),
            Path.TrimEndingDirectorySeparator(resolvedDirectory),
            StringComparison.OrdinalIgnoreCase))
        {
            return Fail(
                PeerTrustFailure.NotInInstallDirectory,
                $"The peer resolves to \"{resolvedPeer}\", which is not directly in \"{resolvedDirectory}\".");
        }

        peerPath = resolvedPeer;
        return null;
    }

    // Steps 2 and 3 for the peer, and step 4 for the catalog: the embedded signature, then its signer.
    private static unsafe PeerVerificationResult? VerifyEmbeddedSignature(
        SafeFileHandle file,
        string path,
        string expectedSigner,
        PeerTrustFailure signatureFailure,
        PeerTrustFailure publisherFailure,
        string subject)
    {
        fixed (char* pathChars = path)
        {
            // The SafeFileHandle outlives this call (the caller disposes it), so its raw value stays valid.
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)sizeof(WINTRUST_FILE_INFO),
                pcwszFilePath = pathChars,
                hFile = (HANDLE)file.DangerousGetHandle(),
            };
            var data = NewTrustData(WINTRUST_DATA_UNION_CHOICE.WTD_CHOICE_FILE);
            data.pFile = &fileInfo;
            try
            {
                var status = VerifyTrust(&data);
                if (status != 0)
                {
                    return Fail(signatureFailure, $"{subject}'s signature doesn't verify: {DescribeHResult(status)}");
                }

                var signer = SignerCommonName(data.hWVTStateData);
                if (signer is null)
                {
                    return Fail(publisherFailure, $"{subject}'s signer has no readable common name.");
                }

                if (!string.Equals(signer, expectedSigner, StringComparison.Ordinal))
                {
                    return Fail(publisherFailure, $"{subject} is signed by \"{signer}\", not \"{expectedSigner}\".");
                }

                return null;
            }
            finally
            {
                CloseTrust(&data);
            }
        }
    }

    // Step 5: the peer's SHA-256 hash must be a member of the (already verified) catalog.
    private static unsafe PeerVerificationResult? VerifyCatalogMembership(SafeFileHandle peer, string peerPath, string catalogPath)
    {
        if (!PInvoke.CryptCATAdminAcquireContext2(out var catAdmin, null, PInvoke.BCRYPT_SHA256_ALGORITHM, null))
        {
            return Fail(PeerTrustFailure.NotInCatalog, $"Can't acquire a SHA-256 catalog context: {DescribeLastError()}");
        }

        try
        {
            // Hash from the start of the file, whatever the signature check left the position at.
            if (!PInvoke.SetFilePointerEx(peer, 0, out _, SET_FILE_POINTER_MOVE_METHOD.FILE_BEGIN))
            {
                return Fail(PeerTrustFailure.NotInCatalog, $"Can't rewind the peer: {DescribeLastError()}");
            }

            Span<byte> hash = stackalloc byte[64];
            var hashLength = (uint)hash.Length;
            if (!PInvoke.CryptCATAdminCalcHashFromFileHandle2(catAdmin, peer, ref hashLength, hash))
            {
                return Fail(PeerTrustFailure.NotInCatalog, $"Can't hash the peer: {DescribeLastError()}");
            }

            if (hashLength == 0 || hashLength > hash.Length)
            {
                return Fail(PeerTrustFailure.NotInCatalog, $"The peer's catalog hash has an unexpected length ({hashLength} bytes).");
            }

            var memberTag = Convert.ToHexString(hash[..(int)hashLength]);
            fixed (char* catalogChars = catalogPath)
            fixed (char* tagChars = memberTag)
            fixed (char* peerChars = peerPath)
            fixed (byte* hashBytes = hash)
            {
                var catalogInfo = new WINTRUST_CATALOG_INFO
                {
                    cbStruct = (uint)sizeof(WINTRUST_CATALOG_INFO),
                    pcwszCatalogFilePath = catalogChars,
                    pcwszMemberTag = tagChars,
                    pcwszMemberFilePath = peerChars,
                    hMemberFile = (HANDLE)peer.DangerousGetHandle(),
                    pbCalculatedFileHash = hashBytes,
                    cbCalculatedFileHash = hashLength,
                    hCatAdmin = catAdmin,
                };
                var data = NewTrustData(WINTRUST_DATA_UNION_CHOICE.WTD_CHOICE_CATALOG);
                data.pCatalog = &catalogInfo;
                try
                {
                    var status = VerifyTrust(&data);
                    return status == 0
                        ? null
                        : Fail(PeerTrustFailure.NotInCatalog, $"The catalog doesn't list the peer's hash {memberTag}: {DescribeHResult(status)}");
                }
                finally
                {
                    CloseTrust(&data);
                }
            }
        }
        finally
        {
            _ = PInvoke.CryptCATAdminReleaseContext(catAdmin, 0);
        }
    }

    private static unsafe WINTRUST_DATA NewTrustData(WINTRUST_DATA_UNION_CHOICE choice) => new()
    {
        cbStruct = (uint)sizeof(WINTRUST_DATA),
        dwUIChoice = WINTRUST_DATA_UICHOICE.WTD_UI_NONE,
        fdwRevocationChecks = WINTRUST_DATA_REVOCATION_CHECKS.WTD_REVOKE_NONE,
        dwUnionChoice = choice,
        dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_VERIFY,
        dwProvFlags = WINTRUST_DATA_PROVIDER_FLAGS.WTD_REVOCATION_CHECK_NONE
            | WINTRUST_DATA_PROVIDER_FLAGS.WTD_CACHE_ONLY_URL_RETRIEVAL,
    };

    private static unsafe int VerifyTrust(WINTRUST_DATA* data)
    {
        var action = PInvoke.WINTRUST_ACTION_GENERIC_VERIFY_V2;
        return PInvoke.WinVerifyTrust(HWND.Null, ref action, data);
    }

    // Frees what WTD_STATEACTION_VERIFY allocated. Required after every VERIFY, even a failed one.
    private static unsafe void CloseTrust(WINTRUST_DATA* data)
    {
        data->dwStateAction = WINTRUST_DATA_STATE_ACTION.WTD_STATEACTION_CLOSE;
        _ = VerifyTrust(data);
    }

    // The common name of the first signer's certificate, from the state of a successful VERIFY.
    private static unsafe string? SignerCommonName(HANDLE stateData)
    {
        var providerData = PInvoke.WTHelperProvDataFromStateData(stateData);
        if (providerData is null)
        {
            return null;
        }

        // CRYPT_PROVIDER_DATA and its _unmanaged twin have the same layout; CsWin32 just names them apart.
        var signer = PInvoke.WTHelperGetProvSignerFromChain(ref *(CRYPT_PROVIDER_DATA*)providerData, 0, false, 0);
        if (signer is null || signer->csCertChain == 0 || signer->pasCertChain is null)
        {
            return null;
        }

        var certificate = signer->pasCertChain[0].pCert;
        if (certificate is null)
        {
            return null;
        }

        fixed (byte* oid = CommonNameOid)
        {
            // The length includes the terminating null; 1 means the name has no common name.
            var length = PInvoke.CertGetNameString(certificate, PInvoke.CERT_NAME_ATTR_TYPE, 0, oid, default, 0);
            if (length <= 1)
            {
                return null;
            }

            var buffer = new char[length];
            fixed (char* chars = buffer)
            {
                var written = PInvoke.CertGetNameString(certificate, PInvoke.CERT_NAME_ATTR_TYPE, 0, oid, chars, length);
                return written <= 1 || written > length ? null : new string(chars, 0, (int)written - 1);
            }
        }
    }

    // Opens a file for reading, sharing read access only, or a folder just to resolve its path.
    // Returns null, with the reason in error, when it can't.
    private static SafeFileHandle? Open(string path, bool isDirectory, out string error)
    {
        if (!TryExtendedPath(path, out var extended, out error))
        {
            return null;
        }

        var handle = isDirectory
            ? PInvoke.CreateFile(
                extended,
                FileReadAttributes,
                FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
                null,
                FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
                null)
            : PInvoke.CreateFile(
                extended,
                GenericRead,
                FILE_SHARE_MODE.FILE_SHARE_READ,
                null,
                FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
                null);
        if (!handle.IsInvalid)
        {
            return handle;
        }

        error = $"\"{path}\": {DescribeLastError()}";
        handle.Dispose();
        return null;
    }

    // A fully qualified path in \\?\ form, so long paths work and nothing relative to the current
    // directory is ever opened.
    private static bool TryExtendedPath(string path, out string extended, out string error)
    {
        extended = string.Empty;
        error = string.Empty;
        if (path.Contains('\0', StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
        {
            error = $"\"{path}\" is not a fully qualified path.";
            return false;
        }

        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            extended = path;
            return true;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            error = $"\"{path}\" is not a valid path: {ex.Message}";
            return false;
        }

        extended = full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
        return true;
    }

    // The normalized \\?\ path of an open handle.
    private static string? FinalPath(SafeFileHandle handle, out string error)
    {
        error = string.Empty;
        var buffer = new char[512];
        while (true)
        {
            var length = PInvoke.GetFinalPathNameByHandle(
                handle,
                buffer,
                GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED | GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS);
            if (length == 0)
            {
                error = DescribeLastError();
                return null;
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, (int)length);
            }

            // Too small: length is the size needed, including the terminating null.
            if (length > MaxPathChars || length <= buffer.Length)
            {
                error = $"GetFinalPathNameByHandle asked for {length} characters.";
                return null;
            }

            buffer = new char[length];
        }
    }

    private static PeerVerificationResult Fail(PeerTrustFailure failure, string detail) => new(failure, detail);

    private static string DescribeLastError()
    {
        var code = Marshal.GetLastPInvokeError();
        return $"Win32 error {code} ({Marshal.GetPInvokeErrorMessage(code)})";
    }

    private static string DescribeHResult(int status) =>
        $"0x{status:X8} ({Marshal.GetPInvokeErrorMessage(status)})";
}
