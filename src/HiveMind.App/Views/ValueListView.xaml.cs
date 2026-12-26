using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using HiveMind.App.Composition;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Values;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Text;

namespace HiveMind.App.Views;

/// <summary>The values of the active tab's key: the filter, the column headings and the rows.</summary>
public sealed partial class ValueListView : UserControl
{
    // WinUI keeps one map of radio groups for the thread, so each window needs groups of its own.
    private static int _lastView;

    private static readonly ValueColumn[] _columns =
    [
        ValueColumn.Name, ValueColumn.Type, ValueColumn.Data, ValueColumn.Decoded, ValueColumn.Size, ValueColumn.LastWrite,
    ];

    private readonly string _groupSuffix = (++_lastView).ToString(CultureInfo.InvariantCulture);
    private readonly ColumnLayout _layout = new();
    private readonly Dictionary<ValueColumn, ColumnHeading> _headings = [];
    private readonly MenuFlyout _menu = new() { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
    private readonly MenuFlyoutSubItem _sortBy = new() { Text = Localized.Get("Values_Columns_SortBy") };
    private ShellViewModel? _shell;
    private ValueListViewModel? _values;
    private ScrollViewer? _scroller;
    private FontFamily _dataFont = FontFamily.XamlAutoFontFamily;
    private string _dataFontName = string.Empty;
    private double _minHeight = ListRows.MinHeightFor(Density.Compact);
    private bool _changingRows;

    // Between a refill of the rows and the selected one's return: whether to select it again, and whether
    // the list had the keyboard.
    private bool _reselect;
    private bool _refocus;

    /// <summary>Makes an empty list.</summary>
    public ValueListView()
    {
        InitializeComponent();
        AutomationProperties.SetName(List, Localized.Get("Values_Name"));
        AutomationProperties.SetName(Filter, Localized.Get("Values_Filter_Name"));
        Filter.PlaceholderText = Localized.Get("Values_Filter_Placeholder");
        ColumnsButton.Content = Localized.Get("Values_Columns_Button");
        ToolTipService.SetToolTip(ColumnsButton, CommandTable.TooltipFor(CommandId.Columns, Localized.Get));
        ColumnsButton.Flyout = _menu;

        foreach (var column in _columns)
        {
            var heading = MakeHeading(column);
            _headings.Add(column, heading);
            Header.Children.Add(heading.Root);
        }

        Header.Columns = _layout;
        HeaderClip.SizeChanged += (_, e) => HeaderClip.Clip = new RectangleGeometry { Rect = new Rect(default, e.NewSize) };
        List.SizeChanged += OnListSizeChanged;
        Filter.PreviewKeyDown += OnFilterKeyDown;
    }

    /// <summary>The style of a value's name: the default value has no name of its own, so what it shows is in italics.</summary>
    /// <param name="isDefault">Whether it is the default value.</param>
    public static FontStyle StyleOf(bool isDefault) => isDefault ? FontStyle.Italic : FontStyle.Normal;

    /// <summary>A text, or nothing.</summary>
    /// <param name="text">The text; null for none.</param>
    public static string TextOf(string? text) => text ?? string.Empty;

    /// <summary>Connects the list to the window's shell.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell)
    {
        _shell = shell;
        FillMenu(shell);
        ShowSettings(shell.Settings);
    }

    /// <summary>Shows a tab's values, with the selected one in view.</summary>
    /// <param name="values">The tab's values.</param>
    internal void Show(ValueListViewModel values)
    {
        Leave();
        _values = values;
        values.PropertyChanged += OnValuesChanged;

        // Before the list sees the rows, so that the keyboard is still where it was when they go.
        values.Rows.CollectionChanged += OnRowsChanged;
        _changingRows = true;
        List.ItemsSource = values.Rows;
        _changingRows = false;

        Filter.Text = values.FilterText;
        ShowColumnsAndWidths();
        ShowSort();
        ShowProblem();
        ShowEmptyState(announce: false);

        // The list scrolls only to rows it has laid out.
        UpdateLayout();
        ShowSelected(focus: false);
    }

    /// <summary>Stops following the tab, as the window closes.</summary>
    internal void Leave()
    {
        if (_values is { } values)
        {
            values.PropertyChanged -= OnValuesChanged;
            values.Rows.CollectionChanged -= OnRowsChanged;
        }

        _values = null;
        _reselect = false;
        _refocus = false;
    }

    /// <summary>Applies the settings the list uses: the density, the font and the columns' widths.</summary>
    /// <param name="settings">The settings.</param>
    internal void ShowSettings(HiveMindSettings settings)
    {
        _minHeight = ListRows.MinHeightFor(settings.Density);
        ListRows.SetMinHeight(List, _minHeight);
        if (_dataFontName != settings.DataFontFamily)
        {
            _dataFontName = settings.DataFontFamily;
            _dataFont = FontOf(_dataFontName);
            foreach (var container in ListRows.Realized(List))
            {
                ShowFont(container);
            }
        }

        ShowColumnsAndWidths();
    }

    /// <summary>Opens the menu with the sort order and the columns.</summary>
    internal void ShowColumns() => _menu.ShowAt(ColumnsButton);

    // Names of installed fonts only. The setting is a text from a file, and a path or an address in it
    // would make Windows open that.
    private static FontFamily FontOf(string names) =>
        string.IsNullOrWhiteSpace(names) || names.AsSpan().IndexOfAny("\\/:#") >= 0
            ? FontFamily.XamlAutoFontFamily
            : new FontFamily(names);

    private ColumnHeading MakeHeading(ValueColumn column)
    {
        var text = Localized.Get(HeadingKey(column));
        var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap };
        var arrow = new FontIcon
        {
            FontSize = 10,
            Margin = new Thickness(6, 0, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetAccessibilityView(arrow, AccessibilityView.Raw);
        Grid.SetColumn(arrow, 1);
        var content = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Children = { label, arrow },
        };

        var splitter = new Splitter
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            IsTabStop = false,
            Minimum = ValueColumnWidths.Min,
            Maximum = ValueColumnWidths.Max,
        };
        AutomationProperties.SetName(splitter, Format("Splitter_Column", text));
        splitter.Resizing += width => _layout.Resize(column, width);
        splitter.Resized += width => SaveWidth(column, width);
        splitter.ResetRequested += () => SaveWidth(column, ValueColumnWidths.Default(column));

        // The way to resize the column from the keyboard: the splitter is no tab stop.
        var menu = new MenuFlyout();
        splitter.AddItems(menu.Items);
        var button = new Button
        {
            Content = content,
            ContextFlyout = menu,
            CornerRadius = new CornerRadius(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(12, 6, 12, 6),
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
        };
        AutomationProperties.SetAutomationId(button, "ValueHeader" + column);
        button.Click += (_, _) => SortBy(column);
        button.GotFocus += (_, _) => BringIntoView(column);
        return new ColumnHeading(new Grid { Children = { button, splitter } }, button, label, arrow, splitter, text);
    }

    private static string Format(string key, string heading) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(Localized.Get(key)), heading);

    private static string HeadingKey(ValueColumn column) => column switch
    {
        ValueColumn.Type => "Values_Column_Type",
        ValueColumn.Data => "Values_Column_Data",
        ValueColumn.Decoded => "Values_Column_Decoded",
        ValueColumn.Size => "Values_Column_Size",
        ValueColumn.LastWrite => "Values_Column_LastWrite",
        _ => "Values_Column_Name",
    };

    private void FillMenu(ShellViewModel shell)
    {
        _menu.Items.Add(_sortBy);
        _menu.Items.Add(DirectionItem("Values_Columns_Ascending", descending: false));
        _menu.Items.Add(DirectionItem("Values_Columns_Descending", descending: true));
        _menu.Items.Add(new MenuFlyoutSeparator());

        var expert = new ToggleMenuFlyoutItem { Text = Localized.Get("Values_Columns_Expert") };
        ToolTipService.SetToolTip(expert, CommandTable.TooltipFor(CommandId.ToggleExpertMode, Localized.Get));
        expert.Loaded += (_, _) => expert.IsChecked = shell.IsChecked(CommandId.ToggleExpertMode) == true;
        expert.Click += (_, _) => App.Run(shell.ExecuteAsync(CommandId.ToggleExpertMode));
        _menu.Items.Add(expert);
        _menu.Items.Add(new MenuFlyoutSeparator());

        var reset = new MenuFlyoutItem { Text = Localized.Get("Values_Columns_ResetAll") };
        reset.Click += (_, _) => shell.SettingsPage.Change(settings => _columns.Aggregate(
            settings, (changed, column) => ValueColumnWidths.With(changed, column, ValueColumnWidths.Default(column))));
        _menu.Items.Add(reset);
    }

    private RadioMenuFlyoutItem DirectionItem(string key, bool descending)
    {
        var item = new RadioMenuFlyoutItem { GroupName = "SortDirection" + _groupSuffix, Text = Localized.Get(key) };
        item.Loaded += (_, _) => item.IsChecked = _values?.SortDescending == descending;
        item.Click += (_, _) =>
        {
            if (_values is { } values)
            {
                values.SortDescending = descending;
            }
        };
        return item;
    }

    private RadioMenuFlyoutItem SortItem(ValueColumn column)
    {
        var item = new RadioMenuFlyoutItem { GroupName = "SortColumn" + _groupSuffix, Text = _headings[column].Text };
        item.Loaded += (_, _) => item.IsChecked = _values?.SortColumn == column;
        item.Click += (_, _) =>
        {
            if (_values is { } values)
            {
                values.SortColumn = column;
            }
        };
        return item;
    }

    private void SortBy(ValueColumn column)
    {
        if (_values is not { } values)
        {
            return;
        }

        if (values.SortColumn == column)
        {
            values.SortDescending = !values.SortDescending;
        }
        else
        {
            values.SortDescending = false;
            values.SortColumn = column;
        }
    }

    private void SaveWidth(ValueColumn column, double width)
    {
        _layout.Resize(column, width);
        _shell?.SettingsPage.Change(settings => ValueColumnWidths.With(settings, column, width));
    }

    private void ShowColumnsAndWidths()
    {
        if (_shell is not { } shell || _values is not { } values)
        {
            return;
        }

        if (!values.VisibleColumns.SequenceEqual(_layout.Columns))
        {
            _sortBy.Items.Clear();
            foreach (var column in values.VisibleColumns)
            {
                _sortBy.Items.Add(SortItem(column));
            }
        }

        _layout.Set(values.VisibleColumns, column => ValueColumnWidths.For(shell.Settings, column));
        foreach (var column in values.VisibleColumns)
        {
            _headings[column].Splitter.Value = _layout.WidthOf(column);
        }
    }

    private void ShowSort()
    {
        if (_values is not { } values)
        {
            return;
        }

        foreach (var (column, heading) in _headings)
        {
            var sorted = column == values.SortColumn;
            heading.Arrow.Visibility = sorted ? Visibility.Visible : Visibility.Collapsed;
            heading.Arrow.Glyph = (string)Application.Current.Resources[values.SortDescending ? "ChevronDownGlyph" : "ChevronUpGlyph"];
            var name = values.SortDescending ? "Values_Column_SortedDescending" : "Values_Column_SortedAscending";
            AutomationProperties.SetName(heading.Button, sorted ? Format(name, heading.Text) : heading.Text);
        }

        ToolTipService.SetToolTip(_headings[ValueColumn.LastWrite].Button, values.LastWriteTooltip);
    }

    private void ShowProblem()
    {
        Problem.Child = _values?.LoadProblem is { } problem ? NoticeBar.Create(problem, dismiss: null) : null;
        Problem.Visibility = Problem.Child is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowEmptyState(bool announce)
    {
        Empty.Text = _values?.EmptyStateText ?? string.Empty;
        Empty.Visibility = Empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (announce && Empty.Text.Length > 0 && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            FrameworkElementAutomationPeer.CreatePeerForElement(Empty)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void ShowSelected(bool focus)
    {
        if (_values?.Selected is not { } row)
        {
            List.SelectedItem = null;
        }
        else if (List.SelectedItem != row || focus)
        {
            ListRows.Select(List, row, focus);
        }
    }

    private void OnValuesChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ValueListViewModel.VisibleColumns):
                ShowColumnsAndWidths();
                break;
            case nameof(ValueListViewModel.SortColumn) or nameof(ValueListViewModel.SortDescending):
                ShowSort();
                break;
            case nameof(ValueListViewModel.FilterText) when _values is { } values && Filter.Text != values.FilterText:
                Filter.Text = values.FilterText;
                break;
            case nameof(ValueListViewModel.LoadProblem):
                ShowProblem();
                break;
            case nameof(ValueListViewModel.EmptyStateText):
                ShowEmptyState(announce: true);
                break;
            case nameof(ValueListViewModel.Selected):
                // After a reload this is the row with the old one's name (R158).
                var refocus = _refocus && _values?.Selected is not null;
                _refocus &= !refocus;
                ShowSelected(refocus);
                break;
        }
    }

    // Raised for each row, thousands for some keys, so it only looks at the one row.
    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _reselect = true;
            _refocus = VisualTree.HasFocus(List);
        }
        else if (_reselect && _values?.Selected is { } selected && e.NewItems?[0] == selected)
        {
            // The filter and the sort bring the same row back. The list hasn't seen it yet.
            _reselect = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                var refocus = _refocus;
                _refocus = false;
                ShowSelected(refocus);
            });
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_changingRows || _values is not { } values)
        {
            return;
        }

        if (List.SelectedItem is ValueRowViewModel row)
        {
            values.Selected = row;
        }
        else if (values.Rows.Count > 0 && values.Selected is not null)
        {
            // Ctrl+click on the selected row. A refill also clears the list's selection, and the two can't
            // be told apart later, so neither clears the tab's.
            DispatcherQueue.TryEnqueue(() => ShowSelected(focus: false));
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not ValueRowViewModel row)
        {
            return;
        }

        args.ItemContainer.MinHeight = _minHeight;
        AutomationProperties.SetName(args.ItemContainer, row.AutomationName);
        if (args.ItemContainer.ContentTemplateRoot is ColumnPanel cells)
        {
            cells.Columns = _layout;
        }

        ShowFont(args.ItemContainer);
    }

    private void ShowFont(SelectorItem container)
    {
        if (container.ContentTemplateRoot is not FrameworkElement cells)
        {
            return;
        }

        foreach (var name in new[] { "NameCell", "DataCell" })
        {
            if (cells.FindName(name) is TextBlock cell)
            {
                cell.FontFamily = _dataFont;
            }
        }
    }

    // Not Loaded: the window loads its content while it is still collapsed, before the list has its parts.
    private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_scroller is null && VisualTree.FindByName(List, "ScrollViewer") is ScrollViewer scroller)
        {
            _scroller = scroller;
            scroller.ViewChanged += (_, _) => Header.Offset = scroller.HorizontalOffset;
        }
    }

    // The header isn't in the list's scroll viewer, which holds only the rows.
    private void BringIntoView(ValueColumn column)
    {
        if (_scroller is not { } scroller)
        {
            return;
        }

        var start = _layout.StartOf(column);
        var end = start + _layout.WidthOf(column);
        var width = HeaderClip.ActualWidth;
        var offset = Header.Offset;
        if (end > offset + width)
        {
            offset = end - width;
        }

        offset = Math.Min(offset, start);
        if (offset == Header.Offset)
        {
            return;
        }

        if (offset <= scroller.ScrollableWidth)
        {
            scroller.ChangeView(offset, null, null, disableAnimation: true);
        }
        else
        {
            // Without rows the list has nothing to scroll.
            Header.Offset = offset;
        }
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (_values is { } values)
        {
            values.FilterText = Filter.Text;
        }
    }

    private void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && Filter.Text.Length > 0)
        {
            e.Handled = true;
            Filter.Text = string.Empty;
        }
    }

    private sealed record ColumnHeading(Grid Root, Button Button, TextBlock Label, FontIcon Arrow, Splitter Splitter, string Text);
}
