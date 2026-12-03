namespace HiveMind.Core.Registry;

/// <summary>One subkey as a key's listing gives it.</summary>
/// <param name="Name">The subkey's name exactly as stored, NULs and spaces included.</param>
/// <param name="LastWriteTime">
/// When the subkey was last written, or <see langword="null"/> when the source can't tell.
/// </param>
public sealed record KeyEntry(string Name, DateTimeOffset? LastWriteTime);
