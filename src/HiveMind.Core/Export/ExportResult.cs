using HiveMind.Core.Registry;

namespace HiveMind.Core.Export;

/// <summary>What an export wrote, and what it left out.</summary>
/// <param name="KeysWritten">
/// The keys written. A key with no values counts, even in CSV and JSON, which write no row for it.
/// </param>
/// <param name="ValuesWritten">The values written.</param>
/// <param name="Skipped">What was left out and why, in the order the export met it.</param>
public sealed record ExportResult(int KeysWritten, int ValuesWritten, IReadOnlyList<SkippedItem> Skipped);

/// <summary>A key or value an export left out.</summary>
/// <param name="Key">The key left out, or the key that holds the value left out.</param>
/// <param name="ValueName">
/// The value left out, or <see langword="null"/> when the whole key was left out with its subkeys.
/// </param>
/// <param name="Reason">Why, in English, for the export summary.</param>
public sealed record SkippedItem(RegistryPath Key, string? ValueName, string Reason);
