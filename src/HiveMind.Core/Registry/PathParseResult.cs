namespace HiveMind.Core.Registry;

/// <summary>A registry path recognised in pasted text (NAV-04).</summary>
/// <param name="Key">The key the text names.</param>
/// <param name="ValueName">
/// The value the text names: <c>""</c> for the default value, <see langword="null"/> when the text
/// names no value.
/// </param>
/// <param name="Syntax">The form the text was written in.</param>
public sealed record PathParseResult(RegistryPath Key, string? ValueName, PathSyntax Syntax);
