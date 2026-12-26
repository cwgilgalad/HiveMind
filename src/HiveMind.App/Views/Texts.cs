using System.Globalization;

namespace HiveMind.App.Views;

/// <summary>Dates and numbers as the lists show them, for the bindings.</summary>
public static class Texts
{
    /// <summary>A time in the user's time zone and format, or nothing.</summary>
    /// <param name="time">The time.</param>
    public static string Date(DateTimeOffset? time) =>
        time?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? string.Empty;

    /// <summary>A number in the user's format.</summary>
    /// <param name="number">The number.</param>
    public static string Number(long number) => number.ToString("N0", CultureInfo.CurrentCulture);
}
