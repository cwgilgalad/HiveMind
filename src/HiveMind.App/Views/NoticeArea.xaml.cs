using System.Collections.ObjectModel;
using System.Collections.Specialized;
using HiveMind.App.Composition;
using HiveMind.ViewModels.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>
/// Notices, the newest at the bottom. A window has two: one above the content for those that stay
/// until closed, and one over its corner for toasts.
/// </summary>
public sealed partial class NoticeArea : UserControl
{
    private InAppNotifications? _notices;
    private ReadOnlyObservableCollection<Notice> _shown = new([]);
    private bool _pointerOver;
    private bool _focusInside;

    /// <summary>Makes an area without notices.</summary>
    public NoticeArea() => InitializeComponent();

    /// <summary>Shows the notices that stay until the user closes them.</summary>
    /// <param name="notices">The window's notices.</param>
    internal void ShowActive(InAppNotifications notices) => Show(notices, notices.Active);

    /// <summary>Shows the toasts. They stay while the pointer is over one or the focus is in one (WCAG 2.2.1).</summary>
    /// <param name="notices">The window's notices.</param>
    internal void ShowToasts(InAppNotifications notices)
    {
        // At most three, so nothing scrolls.
        Scroller.MaxHeight = double.PositiveInfinity;
        Show(notices, notices.Toasts);
        Bars.PointerEntered += (_, _) => Hold(pointerOver: true, _focusInside);
        Bars.PointerExited += (_, _) => Hold(pointerOver: false, _focusInside);
        Bars.GotFocus += (_, _) => Hold(_pointerOver, focusInside: true);
        Bars.LostFocus += (_, _) => Hold(_pointerOver, focusInside: false);
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Group);

    private void Show(InAppNotifications notices, ReadOnlyObservableCollection<Notice> shown)
    {
        _notices = notices;
        _shown = shown;
        ((INotifyCollectionChanged)shown).CollectionChanged += OnNoticesChanged;
        Fill();
    }

    private void OnNoticesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                Bars.Children.Insert(e.NewStartingIndex, Bar(_shown[e.NewStartingIndex]));
                break;
            case NotifyCollectionChangedAction.Remove:
                Bars.Children.RemoveAt(e.OldStartingIndex);
                break;
            default:
                Fill();
                break;
        }

        if (_shown.Count == 0)
        {
            // The last one closed under the pointer or the focus, and nothing says that they left it.
            _pointerOver = false;
            _focusInside = false;
        }
    }

    private void Fill()
    {
        Bars.Children.Clear();
        foreach (var notice in _shown)
        {
            Bars.Children.Add(Bar(notice));
        }
    }

    private void Hold(bool pointerOver, bool focusInside)
    {
        _pointerOver = pointerOver;
        _focusInside = focusInside;
        if (pointerOver || focusInside)
        {
            _notices?.HoldToasts();
        }
        else
        {
            _notices?.ReleaseToasts();
        }
    }

    // The view models made every text here ready to display.
    private InfoBar Bar(Notice notice)
    {
        var bar = new InfoBar
        {
            Severity = notice.Severity switch
            {
                NoticeSeverity.Success => InfoBarSeverity.Success,
                NoticeSeverity.Warning => InfoBarSeverity.Warning,
                NoticeSeverity.Error => InfoBarSeverity.Error,
                _ => InfoBarSeverity.Informational,
            },
            Title = notice.Title,
            Message = notice.Message,
            IsOpen = true,
        };
        if (notice.Details is { } details)
        {
            bar.Content = new Expander
            {
                Header = Localized.Get("Notice_Details"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 12),
                Content = new TextBlock { Text = details, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap },
            };
        }

        if (notice is { ActionLabel: { } label, Action: { } action })
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                action();
                _notices?.Dismiss(notice);
            };
            bar.ActionButton = button;
        }

        bar.Closed += (_, _) => _notices?.Dismiss(notice);
        bar.Loaded += (_, _) => bar.StartBringIntoView();
        return bar;
    }
}
