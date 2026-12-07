using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>An export's progress, reported once per key before the key is read (R148).</summary>
/// <param name="KeysVisited">The keys visited so far, this one included.</param>
/// <param name="Current">The key about to be read.</param>
public sealed record ExportProgress(int KeysVisited, RegistryPath Current);
