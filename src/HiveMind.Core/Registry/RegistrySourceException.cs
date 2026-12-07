namespace HiveMind.Core.Registry;

/// <summary>Why a registry source call failed.</summary>
public enum RegistrySourceFailure
{
    /// <summary>The key or value does not exist (<c>ERROR_FILE_NOT_FOUND</c>, 2).</summary>
    NotFound,

    /// <summary>The current user may not open the key (<c>ERROR_ACCESS_DENIED</c>, 5).</summary>
    AccessDenied,

    /// <summary>The source could not be reached, or failed for another reason.</summary>
    Unavailable,
}

/// <summary>A registry source call failed on a key.</summary>
public sealed class RegistrySourceException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="path">The key the call was for.</param>
    /// <param name="failure">Why the call failed.</param>
    /// <param name="nativeError">The Win32 error code the call returned, such as 2 or 5.</param>
    /// <param name="message">What went wrong.</param>
    public RegistrySourceException(RegistryPath path, RegistrySourceFailure failure, int nativeError, string message)
        : base(message)
    {
        ArgumentNullException.ThrowIfNull(path);
        Path = path;
        Failure = failure;
        NativeError = nativeError;
    }

    /// <summary>The key the call was for.</summary>
    public RegistryPath Path { get; }

    /// <summary>Why the call failed.</summary>
    public RegistrySourceFailure Failure { get; }

    /// <summary>The Win32 error code the call returned, such as 2 or 5.</summary>
    public int NativeError { get; }
}
