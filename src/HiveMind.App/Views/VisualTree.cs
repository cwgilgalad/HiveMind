using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace HiveMind.App.Views;

/// <summary>Finds the parts of a control that its template makes.</summary>
internal static class VisualTree
{
    /// <summary>The first element below another that has a name, or null.</summary>
    /// <param name="parent">Where to look.</param>
    /// <param name="name">The element's name in the template.</param>
    public static FrameworkElement? FindByName(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            var found = child is FrameworkElement element && element.Name == name ? element : FindByName(child, name);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
