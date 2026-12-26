using System.Collections.Frozen;
using System.Xml.Linq;
using HiveMind.Testing;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// The en-US strings the App ships, read from its <c>.resw</c>. ViewModel tests pass
/// <see cref="Get"/> as the localize function and compare shown text with <c>EnUs.Get(key)</c>,
/// never with an English literal, so a wording change touches only the <c>.resw</c> (R122).
/// </summary>
internal static class EnUs
{
    /// <summary>The <c>.resw</c>, relative to the repository root.</summary>
    public const string ReswPath = "src/HiveMind.App/Strings/en-US/Resources.resw";

    private static readonly Lazy<FrozenDictionary<string, string>> _strings = new(Load);

    /// <summary>Every key in the <c>.resw</c>.</summary>
    public static IEnumerable<string> Keys => _strings.Value.Keys;

    /// <summary>Returns the en-US text for a key.</summary>
    /// <param name="key">A <c>.resw</c> key, such as <c>Command_Back_Label</c>.</param>
    /// <exception cref="KeyNotFoundException">The <c>.resw</c> has no such key.</exception>
    public static string Get(string key) =>
        _strings.Value.TryGetValue(key, out var text)
            ? text
            : throw new KeyNotFoundException($"{ReswPath} has no string '{key}'.");

    /// <summary>Whether the <c>.resw</c> has a key.</summary>
    /// <param name="key">A <c>.resw</c> key.</param>
    public static bool Has(string key) => _strings.Value.ContainsKey(key);

    private static FrozenDictionary<string, string> Load()
    {
        var document = XDocument.Load(RepoFiles.Path(ReswPath));
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var data in document.Root!.Elements("data"))
        {
            var name = (string?)data.Attribute("name") ?? throw new InvalidDataException("A data element has no name.");
            var value = (string?)data.Element("value") ?? throw new InvalidDataException($"'{name}' has no value.");
            if (!strings.TryAdd(name, value))
            {
                throw new InvalidDataException($"{ReswPath} holds '{name}' twice.");
            }
        }

        return strings.ToFrozenDictionary(StringComparer.Ordinal);
    }
}
