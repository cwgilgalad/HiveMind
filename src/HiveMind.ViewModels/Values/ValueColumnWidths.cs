using HiveMind.Core.Storage;

namespace HiveMind.ViewModels.Values;

/// <summary>
/// How wide the value list's columns are, in device-independent pixels. The settings file is the
/// user's to edit, so a width it holds is used only when it makes sense.
/// </summary>
public static class ValueColumnWidths
{
    /// <summary>The narrowest a column gets.</summary>
    public const double Min = 48;

    /// <summary>The widest a column gets.</summary>
    public const double Max = 2000;

    /// <summary>The width of a column nobody has resized.</summary>
    /// <param name="column">The column.</param>
    public static double Default(ValueColumn column) => column switch
    {
        ValueColumn.Name => 200,
        ValueColumn.Type => 140,
        ValueColumn.Data => 400,
        ValueColumn.Size => 90,
        ValueColumn.LastWrite => 170,
        _ => 240,
    };

    /// <summary>The saved width of a column, or its default when none, or a bad one, is saved.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="column">The column.</param>
    public static double For(HiveMindSettings settings, ValueColumn column)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.ValueColumnWidths.TryGetValue(column.ToString(), out var width) && width is >= Min and <= Max
            ? width
            : Default(column);
    }

    /// <summary>The settings with a column's width in them.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="column">The column.</param>
    /// <param name="width">Its new width.</param>
    public static HiveMindSettings With(HiveMindSettings settings, ValueColumn column, double width)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings with { ValueColumnWidths = settings.ValueColumnWidths.SetItem(column.ToString(), width) };
    }
}
