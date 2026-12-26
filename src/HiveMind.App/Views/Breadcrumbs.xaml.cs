using HiveMind.App.Composition;
using HiveMind.ViewModels.Address;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;

namespace HiveMind.App.Views;

/// <summary>
/// The levels of the current key, each a button (NAV-03). The first ones go into a "..." button when
/// they don't all fit. Tab stops here once; Left and Right go from button to button.
/// </summary>
public sealed partial class Breadcrumbs : UserControl
{
    // This PC, then a level for each segment.
    private readonly List<Level> _levels = [];

    // How many of the first levels are in the "..." button.
    private int _hidden;

    /// <summary>Makes a strip without levels.</summary>
    public Breadcrumbs()
    {
        InitializeComponent();
        AutomationProperties.SetName(this, Localized.Get("Address_Breadcrumbs_Name"));
        var hidden = Localized.Get("Address_Hidden_Name");
        AutomationProperties.SetName(More, hidden);
        ToolTipService.SetToolTip(More, hidden);
    }

    /// <summary>The user chose a level, or null for This PC.</summary>
    internal event Action<BreadcrumbSegment?>? LevelChosen;

    /// <summary>The user wants the keys beside a level listed, below the button that says so.</summary>
    internal event Action<BreadcrumbSegment, FrameworkElement>? SiblingsRequested;

    /// <summary>The user clicked beside the levels.</summary>
    internal event Action? EmptyPartTapped;

    /// <summary>Shows This PC and a level for each segment. <see cref="Fit"/> comes next.</summary>
    /// <param name="segments">The levels, from the root key.</param>
    /// <param name="pathOf">A key's path as the address bar shows it.</param>
    internal void Show(IReadOnlyList<BreadcrumbSegment> segments, Func<BreadcrumbSegment, string> pathOf)
    {
        var hadFocus = VisualTree.HasFocus(this);
        var old = _levels.ToList();
        _levels.Clear();
        var thisPc = Localized.Get("Tab_ThisPC");
        Add(null, thisPc, thisPc);
        foreach (var segment in segments)
        {
            Add(segment, segment.Text, pathOf(segment));
        }

        if (hadFocus)
        {
            // Before its button goes: the keyboard would pass to the address box, which would then open.
            _levels[^1].Open.Focus(FocusState.Programmatic);
        }

        foreach (var level in old)
        {
            Strip.Children.Remove(level.Root);
        }
    }

    /// <summary>Hides as many of the first levels as it takes, and trims the last one if it must.</summary>
    /// <param name="width">The width there is.</param>
    internal void Fit(double width)
    {
        var available = width - Trail.Padding.Left - Trail.Padding.Right - Trail.BorderThickness.Left - Trail.BorderThickness.Right;
        if (_levels.Count == 0 || available <= 0)
        {
            return;
        }

        var last = _levels[^1];
        last.Root.MaxWidth = double.PositiveInfinity;
        More.Visibility = Visibility.Visible;
        var moreWidth = WidthOf(More);
        var widths = new List<double>(_levels.Count);
        foreach (var level in _levels)
        {
            level.Root.Visibility = Visibility.Visible;
            widths.Add(WidthOf(level.Root));
        }

        _hidden = BreadcrumbOverflow.CountHidden(widths, available, moreWidth);
        KeepFocus();
        More.Visibility = _hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        for (var i = 0; i < _hidden; i++)
        {
            _levels[i].Root.Visibility = Visibility.Collapsed;
        }

        var before = (_hidden > 0 ? moreWidth : 0) + widths.Skip(_hidden).SkipLast(1).Sum();
        last.Root.MaxWidth = Math.Max(0, available - before);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Group);

    private static double WidthOf(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    // Takes the keyboard from a button that is about to hide, so that it does not pass to the address box.
    private void KeepFocus()
    {
        if (_hidden == 0 && VisualTree.HasFocus(More))
        {
            _levels[0].Open.Focus(FocusState.Programmatic);
        }
        else if (_levels.Take(_hidden).Any(level => VisualTree.HasFocus(level.Root)))
        {
            More.Focus(FocusState.Programmatic);
        }
    }

    private void Add(BreadcrumbSegment? segment, string text, string path)
    {
        var open = new Button
        {
            Content = new TextBlock { Text = text, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis },
            MinWidth = 24,
            Padding = new Thickness(6, 0, 6, 0),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        AutomationProperties.SetName(open, text);
        ToolTipService.SetToolTip(open, path);
        open.Click += (_, _) => LevelChosen?.Invoke(segment);

        var root = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        Button? siblings = null;
        if (segment is not null)
        {
            siblings = new Button
            {
                Content = new FontIcon
                {
                    FontFamily = (FontFamily)Application.Current.Resources["SymbolThemeFontFamily"],
                    FontSize = 10,
                    Glyph = (string)Application.Current.Resources["ChevronRightGlyph"],
                },
                Padding = new Thickness(0),
                Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
                VerticalAlignment = VerticalAlignment.Stretch,
                Width = 24,
            };
            var name = Localized.Format("Address_Siblings_Name", text);
            AutomationProperties.SetName(siblings, name);
            ToolTipService.SetToolTip(siblings, name);
            siblings.Click += (_, _) => SiblingsRequested?.Invoke(segment, siblings);
            root.Children.Add(siblings);
        }

        Grid.SetColumn(open, 1);
        root.Children.Add(open);
        Strip.Children.Add(root);
        _levels.Add(new Level(root, siblings, open, segment, text));
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var level in _levels.Take(_hidden))
        {
            var item = new MenuFlyoutItem { Text = level.Text };
            item.Click += (_, _) => LevelChosen?.Invoke(level.Segment);
            menu.Items.Add(item);
        }

        menu.ShowAt(More);
    }

    private void OnTrailTapped(object sender, TappedRoutedEventArgs e)
    {
        // Not a tap on a button, which comes from the button.
        if (ReferenceEquals(e.OriginalSource, Trail))
        {
            EmptyPartTapped?.Invoke();
        }
    }

    private void OnStripKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right) || Keys.AnyModifier())
        {
            return;
        }

        var buttons = new List<Button>();
        if (_hidden > 0)
        {
            buttons.Add(More);
        }

        foreach (var level in _levels.Skip(_hidden))
        {
            if (level.Siblings is { } siblings)
            {
                buttons.Add(siblings);
            }

            buttons.Add(level.Open);
        }

        var at = buttons.FindIndex(button => button.FocusState != FocusState.Unfocused);
        var next = e.Key == VirtualKey.Left ? at - 1 : at + 1;
        if (at >= 0 && next >= 0 && next < buttons.Count)
        {
            buttons[next].Focus(FocusState.Keyboard);
        }

        e.Handled = true;
    }

    // One level: the button for the keys beside it (This PC has none), and the button that goes there.
    private sealed record Level(Grid Root, Button? Siblings, Button Open, BreadcrumbSegment? Segment, string Text);
}
