using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>What an export covers.</summary>
/// <param name="Key">The key to export. A RegistrySourceException on this key ends the export.</param>
/// <param name="Bitness">The registry view to read.</param>
/// <param name="IncludeSubkeys">Whether to export every key below <paramref name="Key"/> too.</param>
/// <param name="ValueNames">
/// The values of <paramref name="Key"/> to export, matched ignoring case, or <see langword="null"/> for
/// every value. It filters only <paramref name="Key"/>'s own values: subkeys export in full (R148). A
/// listed name the key doesn't have is left out.
/// </param>
public sealed record ExportScope(
    RegistryPath Key, RegistryBitness Bitness, bool IncludeSubkeys, IReadOnlyList<string>? ValueNames = null);
