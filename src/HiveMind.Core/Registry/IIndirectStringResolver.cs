namespace HiveMind.Core.Registry;

/// <summary>
/// Resolves an indirect string, such as <c>@shell32.dll,-21769</c>, to the text it names (MUI strings,
/// VIEW-03). An implementation decides which resource files it is willing to load and refuses the rest.
/// </summary>
public interface IIndirectStringResolver
{
    /// <summary>Resolves an indirect string.</summary>
    /// <param name="indirectString">The whole string as stored, starting with <c>@</c> and not expanded.</param>
    /// <returns>The resolved text, or <see langword="null"/> when the string is not resolved.</returns>
    /// <remarks>
    /// Return <see langword="null"/> rather than throw: <see cref="ValueDecoder.Decode"/> doesn't catch
    /// what a resolver throws.
    /// </remarks>
    string? Resolve(string indirectString);
}
