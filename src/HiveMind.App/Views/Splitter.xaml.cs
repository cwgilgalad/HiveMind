using HiveMind.App.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HiveMind.App.Views;

/// <summary>
/// The line beside a pane or a column, which changes its width: by dragging, with the Left and Right
/// keys, and from a menu, for those who can't drag (WCAG 2.5.7). It holds no width of its own; whoever
/// uses it sets <see cref="Value"/> and listens.
/// </summary>
public sealed partial class Splitter : UserControl
{
    private const double Step = 16;

    private double _value;
    private double? _dragStart;
    private double _valueAtStart;
    private bool _pointerOver;

    /// <summary>Makes a splitter.</summary>
    public Splitter()
    {
        InitializeComponent();
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        var menu = new MenuFlyout();
        AddItems(menu.Items);
        ContextFlyout = menu;
    }

    /// <summary>Raised with each new width while the user drags.</summary>
    internal event Action<double>? Resizing;

    /// <summary>Raised with the new width when a resize has ended, which is when to save it.</summary>
    internal event Action<double>? Resized;

    /// <summary>Raised when the user wants the width nobody has changed.</summary>
    internal event Action? ResetRequested;

    /// <summary>The narrowest the pane or column gets.</summary>
    internal double Minimum { get; set; }

    /// <summary>The widest the pane or column gets.</summary>
    internal double Maximum { get; set; } = double.MaxValue;

    /// <summary>Whether the pane is on the splitter's right, so that moving it right makes the pane narrower.</summary>
    internal bool IsPaneOnRight { get; set; }

    /// <summary>The width of the pane or column, in device-independent pixels.</summary>
    internal double Value
    {
        get => _value;
        set
        {
            var old = _value;
            _value = value;
            if (old != value
                && AutomationPeer.ListenerExists(AutomationEvents.PropertyChanged)
                && FrameworkElementAutomationPeer.FromElement(this) is { } peer)
            {
                peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, old, value);
            }
        }
    }

    /// <summary>Adds the items that change the width to a menu.</summary>
    /// <param name="items">The items of the menu.</param>
    internal void AddItems(IList<MenuFlyoutItemBase> items)
    {
        items.Add(Item("Splitter_Wider", () => End(Value + Step)));
        items.Add(Item("Splitter_Narrower", () => End(Value - Step)));
        items.Add(Item("Splitter_Reset", () => ResetRequested?.Invoke()));
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <inheritdoc/>
    protected override void OnPointerEntered(PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        _pointerOver = true;
        ShowStrength();
    }

    /// <inheritdoc/>
    protected override void OnPointerExited(PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        _pointerOver = false;
        ShowStrength();
    }

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(null);
        if (point.Properties.IsRightButtonPressed || point.Properties.IsMiddleButtonPressed || !CapturePointer(e.Pointer))
        {
            return;
        }

        e.Handled = true;
        _dragStart = point.Position.X;
        _valueAtStart = Value;
        if (IsTabStop)
        {
            Focus(FocusState.Pointer);
        }

        ShowStrength();
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerRoutedEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragStart is { } start)
        {
            e.Handled = true;
            var moved = e.GetCurrentPoint(null).Position.X - start;
            var wanted = Limit(_valueAtStart + (IsPaneOnRight ? -moved : moved));
            if (wanted != Value)
            {
                Value = wanted;
                Resizing?.Invoke(wanted);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragStart is not null)
        {
            e.Handled = true;

            // Raises PointerCaptureLost, which ends the drag.
            ReleasePointerCapture(e.Pointer);
        }
    }

    /// <inheritdoc/>
    protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragStart is null)
        {
            return;
        }

        _dragStart = null;
        ShowStrength();
        if (Value != _valueAtStart)
        {
            Resized?.Invoke(Value);
        }
    }

    /// <inheritdoc/>
    protected override void OnDoubleTapped(DoubleTappedRoutedEventArgs e)
    {
        base.OnDoubleTapped(e);
        e.Handled = true;
        ResetRequested?.Invoke();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyRoutedEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key is not (VirtualKey.Left or VirtualKey.Right) || Keys.AnyModifier())
        {
            return;
        }

        e.Handled = true;
        End(Value + ((e.Key == VirtualKey.Right) == IsPaneOnRight ? -Step : Step));
    }

    private static MenuFlyoutItem Item(string key, Action action)
    {
        var item = new MenuFlyoutItem { Text = Localized.Get(key) };
        item.Click += (_, _) => action();
        return item;
    }

    private double Limit(double wanted) => Math.Max(Minimum, Math.Min(wanted, Maximum));

    private void End(double wanted)
    {
        var limited = Limit(wanted);
        if (limited != Value)
        {
            Value = limited;
            Resized?.Invoke(limited);
        }
    }

    private void ShowStrength() =>
        Strong.Visibility = _pointerOver || _dragStart is not null ? Visibility.Visible : Visibility.Collapsed;

    private sealed partial class Peer(Splitter owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => false;

        public double Value => owner.Value;

        public double Minimum => owner.Minimum;

        public double Maximum => owner.Maximum;

        public double SmallChange => Step;

        public double LargeChange => Step;

        public void SetValue(double value)
        {
            if (double.IsFinite(value))
            {
                owner.End(value);
            }
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Separator;

        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);
    }
}
