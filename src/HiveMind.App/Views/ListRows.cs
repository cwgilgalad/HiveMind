using HiveMind.Core.Storage;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>What the tree and the value list both do with the rows of their list.</summary>
internal static class ListRows
{
    /// <summary>The rows that have a container now. A long list has far more than these.</summary>
    /// <param name="list">The list.</param>
    public static IEnumerable<ListViewItem> Realized(ListViewBase list) =>
        list.ItemsPanelRoot is { } panel ? panel.Children.OfType<ListViewItem>() : [];

    /// <summary>
    /// The least height of a row. It is never the height itself, so a row grows with the text size the
    /// user sets in Windows.
    /// </summary>
    /// <param name="density">How dense the user wants the lists.</param>
    public static double MinHeightFor(Density density) => density == Density.Comfortable ? 36 : 24;

    /// <summary>Gives the rows on screen the height of a density. New rows get it as they are filled.</summary>
    /// <param name="list">The list.</param>
    /// <param name="minHeight">From <see cref="MinHeightFor"/>.</param>
    public static void SetMinHeight(ListViewBase list, double minHeight)
    {
        foreach (var container in Realized(list))
        {
            container.MinHeight = minHeight;
        }
    }

    /// <summary>Selects a row that is in the list, and scrolls it into view.</summary>
    /// <param name="list">The list.</param>
    /// <param name="row">The row.</param>
    /// <param name="focus">Whether the row also gets the keyboard.</param>
    public static void Select(ListViewBase list, object row, bool focus)
    {
        list.SelectedItem = row;
        list.ScrollIntoView(row);
        if (focus)
        {
            // Makes the row's container, when it was out of view.
            list.UpdateLayout();
            (list.ContainerFromItem(row) as Control)?.Focus(FocusState.Programmatic);
        }
    }
}
