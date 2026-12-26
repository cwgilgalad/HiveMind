using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace HiveMind.App.Views;

/// <summary>Looks through the elements on screen.</summary>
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

    /// <summary>Whether the keyboard is in a control.</summary>
    /// <param name="control">The control.</param>
    public static bool HasFocus(UIElement control)
    {
        var element = control.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;
        while (element is not null && element != control)
        {
            element = VisualTreeHelper.GetParent(element);
        }

        return element is not null;
    }
}
