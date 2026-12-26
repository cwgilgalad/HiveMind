using System.Globalization;
using Microsoft.Windows.ApplicationModel.Resources;

namespace HiveMind.App.Composition;

/// <summary>The app's strings, from <c>Resources.resw</c>.</summary>
public static class Localized
{
    private static readonly ResourceLoader _loader = new();

    /// <summary>The string a key names, in the user's language.</summary>
    /// <param name="key">Its key in <c>Resources.resw</c>.</param>
    /// <returns>The string, or the key itself when there is none, so that a gap shows on screen.</returns>
    public static string Get(string key) => _loader.GetString(key) is { Length: > 0 } text ? text : key;

    /// <summary>The string a key names, with a text or a number in it.</summary>
    /// <param name="key">Its key in <c>Resources.resw</c>.</param>
    /// <param name="argument">What goes in place of <c>{0}</c>, in the user's format.</param>
    public static string Format(string key, object argument) => string.Format(CultureInfo.CurrentCulture, Get(key), argument);
}
