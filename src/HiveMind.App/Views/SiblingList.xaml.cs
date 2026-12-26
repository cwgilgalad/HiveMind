using HiveMind.App.Composition;
using HiveMind.ViewModels.Address;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace HiveMind.App.Views;

/// <summary>The drop-down of a breadcrumb: the keys beside it, to go to one of them.</summary>
public sealed partial class SiblingList : UserControl
{
    private readonly Flyout _flyout;
    private readonly ShellViewModel _shell;
    private readonly KeyTabViewModel _tab;
    private readonly BreadcrumbSegment _segment;

    private SiblingList(ShellViewModel shell, KeyTabViewModel tab, BreadcrumbSegment segment)
    {
        InitializeComponent();
        _shell = shell;
        _tab = tab;
        _segment = segment;
        _flyout = new Flyout
        {
            Content = this,
            FlyoutPresenterStyle = new Style(typeof(FlyoutPresenter))
            {
                BasedOn = (Style)Application.Current.Resources["DefaultFlyoutPresenterStyle"],
                Setters =
                {
                    new Setter(PaddingProperty, new Thickness(0)),
                    new Setter(MinHeightProperty, 0d),
                },
            },
        };
        AutomationProperties.SetName(List, Localized.Format("Address_Siblings_Name", segment.Text));
        Nothing.Text = Localized.Get("Address_NoSiblings");
    }

    /// <summary>Opens the drop-down and lists the keys in it. Closing it stops the listing.</summary>
    /// <param name="shell">The window's shell.</param>
    /// <param name="tab">The tab that goes to the key.</param>
    /// <param name="segment">The breadcrumb.</param>
    /// <param name="anchor">What the drop-down opens below.</param>
    /// <returns>The drop-down.</returns>
    internal static FlyoutBase Open(ShellViewModel shell, KeyTabViewModel tab, BreadcrumbSegment segment, FrameworkElement anchor)
    {
        var list = new SiblingList(shell, tab, segment);
        list._flyout.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
        App.Run(shell.GuardAsync(list.FillAsync));
        return list._flyout;
    }

    private async Task FillAsync()
    {
        using var closed = new CancellationTokenSource();
        void OnClosed(object? sender, object e) => closed.Cancel();
        _flyout.Closed += OnClosed;
        try
        {
            var names = await _tab.Address.GetSiblingsAsync(_segment, _tab.Bitness, closed.Token).ConfigureAwait(true);
            if (!closed.IsCancellationRequested)
            {
                Show(names);
            }
        }
        catch (OperationCanceledException) when (closed.IsCancellationRequested)
        {
            // Nobody waits for the names any more.
        }
        finally
        {
            _flyout.Closed -= OnClosed;
        }
    }

    private void Show(IReadOnlyList<string> names)
    {
        Busy.Visibility = Visibility.Collapsed;
        if (names.Count == 0)
        {
            Nothing.Visibility = Visibility.Visible;
            return;
        }

        List.Visibility = Visibility.Visible;
        List.ItemsSource = names;
        if (names.FirstOrDefault(name => string.Equals(name, _segment.Text, StringComparison.OrdinalIgnoreCase)) is { } own)
        {
            ListRows.Select(List, own, focus: true);
        }
        else
        {
            List.Focus(FocusState.Programmatic);
        }
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not string name)
        {
            return;
        }

        _flyout.Hide();
        var path = _segment.Path.Parent is { } parent ? $@"{_tab.Address.FormatForDisplay(parent)}\{name}" : name;
        App.Run(_shell.GuardAsync(() => _tab.NavigateToSavedPathAsync(path)));
    }
}
