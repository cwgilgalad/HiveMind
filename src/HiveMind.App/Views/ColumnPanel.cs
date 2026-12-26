using HiveMind.ViewModels.Values;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace HiveMind.App.Views;

/// <summary>
/// Lays out one row of the value list, or its header, in the widths of a <see cref="ColumnLayout"/>.
/// The child at an index is the cell of the <see cref="ValueColumn"/> with that number; the cell of a
/// column that isn't shown is collapsed.
/// </summary>
public sealed partial class ColumnPanel : Panel
{
    private ColumnLayout? _layout;
    private double _offset;

    /// <summary>Makes a panel without columns.</summary>
    public ColumnPanel()
    {
        // The layout lives as long as the list, and a panel may not.
        Loaded += (_, _) => Follow();
        Unloaded += (_, _) => Unfollow();
    }

    /// <summary>The columns and widths.</summary>
    internal ColumnLayout? Columns
    {
        get => _layout;
        set
        {
            if (_layout == value)
            {
                return;
            }

            Unfollow();
            _layout = value;
            Follow();
        }
    }

    /// <summary>How far the columns are scrolled to the left. Only the header uses it; the list scrolls its rows.</summary>
    internal double Offset
    {
        get => _offset;
        set
        {
            if (_offset != value)
            {
                _offset = value;
                InvalidateArrange();
            }
        }
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0.0;
        if (_layout is { } layout)
        {
            foreach (var column in layout.Columns)
            {
                if (CellOf(column) is { } cell)
                {
                    cell.Measure(new Size(layout.WidthOf(column), availableSize.Height));
                    height = Math.Max(height, cell.DesiredSize.Height);
                }
            }
        }

        return new Size(Math.Min(_layout?.Total ?? 0, availableSize.Width), height);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_layout is { } layout)
        {
            var x = -Offset;
            foreach (var column in layout.Columns)
            {
                var width = layout.WidthOf(column);
                CellOf(column)?.Arrange(new Rect(x, 0, width, finalSize.Height));
                x += width;
            }
        }

        return finalSize;
    }

    private UIElement? CellOf(ValueColumn column) => (int)column < Children.Count ? Children[(int)column] : null;

    private void Follow()
    {
        if (_layout is not { } layout)
        {
            return;
        }

        // Twice is once: both Loaded and Columns call this.
        layout.Changed -= OnLayoutChanged;
        layout.Changed += OnLayoutChanged;
        OnLayoutChanged();
    }

    private void Unfollow()
    {
        if (_layout is { } layout)
        {
            layout.Changed -= OnLayoutChanged;
        }
    }

    private void OnLayoutChanged()
    {
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Visibility = _layout!.Columns.Contains((ValueColumn)i) ? Visibility.Visible : Visibility.Collapsed;
        }

        InvalidateMeasure();
        InvalidateArrange();
    }
}
