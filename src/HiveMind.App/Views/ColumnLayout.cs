using HiveMind.ViewModels.Values;

namespace HiveMind.App.Views;

/// <summary>
/// The columns the value list shows and their widths, shared by the header and every row. A resize
/// changes it once, and the panels that show it lay themselves out again.
/// </summary>
internal sealed class ColumnLayout
{
    private readonly double[] _widths = new double[Enum.GetValues<ValueColumn>().Length];

    /// <summary>Raised when a width or the columns change.</summary>
    public event Action? Changed;

    /// <summary>The columns, left to right.</summary>
    public IReadOnlyList<ValueColumn> Columns { get; private set; } = [];

    /// <summary>The width of all columns.</summary>
    public double Total => Columns.Sum(WidthOf);

    /// <summary>The width of a column.</summary>
    /// <param name="column">The column.</param>
    public double WidthOf(ValueColumn column) => _widths[(int)column];

    /// <summary>Where a column starts, from the left of the first one.</summary>
    /// <param name="column">The column.</param>
    public double StartOf(ValueColumn column) => Columns.TakeWhile(other => other != column).Sum(WidthOf);

    /// <summary>Shows other columns, or gives them other widths.</summary>
    /// <param name="columns">The columns, left to right.</param>
    /// <param name="widthOf">The width of each.</param>
    public void Set(IReadOnlyList<ValueColumn> columns, Func<ValueColumn, double> widthOf)
    {
        if (Columns.SequenceEqual(columns) && columns.All(column => WidthOf(column) == widthOf(column)))
        {
            return;
        }

        Columns = columns;
        foreach (var column in columns)
        {
            _widths[(int)column] = widthOf(column);
        }

        Changed?.Invoke();
    }

    /// <summary>Changes the width of one column.</summary>
    /// <param name="column">The column.</param>
    /// <param name="width">Its width.</param>
    public void Resize(ValueColumn column, double width)
    {
        _widths[(int)column] = width;
        Changed?.Invoke();
    }
}
