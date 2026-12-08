using System.Text;

namespace HiveMind.ViewModels.Commands;

/// <summary>The modifier keys of a <see cref="KeyGesture"/>.</summary>
[Flags]
public enum KeyModifiers
{
    /// <summary>No modifier.</summary>
    None = 0,

    /// <summary>The Ctrl key.</summary>
    Ctrl = 1,

    /// <summary>The Shift key.</summary>
    Shift = 2,

    /// <summary>The Alt key.</summary>
    Alt = 4,
}

/// <summary>A keyboard shortcut.</summary>
/// <param name="Key">
/// A <c>Windows.System.VirtualKey</c> member name, such as <c>Delete</c>, <c>Left</c>, <c>F5</c>,
/// <c>P</c>, <c>Number1</c> or <c>Multiply</c>. The App binds with <c>Enum.Parse&lt;VirtualKey&gt;(Key)</c>;
/// a string keeps this project free of Windows types, so it builds and tests on Linux (R127).
/// </param>
/// <param name="Modifiers">The modifier keys held with it.</param>
public sealed record KeyGesture(string Key, KeyModifiers Modifiers)
{
    private const string NumberPrefix = "Number";

    /// <summary>
    /// The shortcut as tooltips, the palette and the mockups' Menus table write it, such as
    /// <c>Ctrl+Shift+P</c>, <c>Alt+Left</c>, <c>Ctrl+1</c>, <c>Num *</c> or <c>Del</c>.
    /// </summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        if (Modifiers.HasFlag(KeyModifiers.Ctrl))
        {
            text.Append("Ctrl+");
        }

        if (Modifiers.HasFlag(KeyModifiers.Alt))
        {
            text.Append("Alt+");
        }

        if (Modifiers.HasFlag(KeyModifiers.Shift))
        {
            text.Append("Shift+");
        }

        return text.Append(KeyText(Key)).ToString();
    }

    private static string KeyText(string key) => key switch
    {
        "Delete" => "Del",
        "Multiply" => "Num *",
        _ when key.Length == NumberPrefix.Length + 1 && key.StartsWith(NumberPrefix, StringComparison.Ordinal) => key[NumberPrefix.Length..],
        _ => key,
    };
}
