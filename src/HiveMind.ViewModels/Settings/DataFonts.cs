namespace HiveMind.ViewModels.Settings;

/// <summary>
/// The fonts the settings page offers for names and data (R184): a short fixed list of fonts of one
/// character width, because listing the installed ones would need DirectWrite declarations.
/// </summary>
public static class DataFonts
{
    // The first is the default: Consolas is there when Cascadia Mono isn't installed.
    private static readonly string[] _offered =
        ["Cascadia Mono, Consolas", "Cascadia Mono", "Consolas", "Courier New", "Lucida Console"];

    /// <summary>The fonts to choose from, with the stored one written as it is stored.</summary>
    /// <param name="current">The font the settings hold. It comes last when the list lacks it.</param>
    public static IReadOnlyList<string> Choices(string current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var index = Array.FindIndex(_offered, font => string.Equals(font, current, StringComparison.OrdinalIgnoreCase));
        string[] choices = index < 0 ? [.. _offered, current] : [.. _offered];
        if (index >= 0)
        {
            choices[index] = current;
        }

        return Array.AsReadOnly(choices);
    }
}
