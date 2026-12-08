namespace HiveMind.Core.Registry;

/// <summary>A key's details, as the key details pane shows them (VIEW-04, VIEW-05).</summary>
/// <param name="Path">The key's path.</param>
/// <param name="ClassName">The key's class name, or <see langword="null"/> when it has none.</param>
/// <param name="SubKeyCount">The number of subkeys directly below the key.</param>
/// <param name="ValueCount">The number of values in the key.</param>
/// <param name="LastWriteTime">
/// When the key was last written, or <see langword="null"/> when the source can't tell.
/// </param>
/// <param name="MaxValueDataLength">The size of the key's largest value data, in bytes.</param>
/// <param name="Flags">What kind of key it is.</param>
/// <param name="LinkTarget">
/// The target path of a symbolic link, or <see langword="null"/> when the key is not a link.
/// </param>
/// <param name="NativePath">
/// The key's full kernel name after any symbolic link is followed, such as
/// <c>\REGISTRY\MACHINE\SOFTWARE\Contoso</c>; <see langword="null"/> when the source can't tell. An
/// export compares it to tell a link back into the export from a new key (R151).
/// </param>
public sealed record KeyDetails(
    RegistryPath Path,
    string? ClassName,
    int SubKeyCount,
    int ValueCount,
    DateTimeOffset? LastWriteTime,
    int MaxValueDataLength,
    KeyAttributes Flags,
    string? LinkTarget,
    string? NativePath = null);
