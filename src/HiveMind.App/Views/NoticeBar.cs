using HiveMind.App.Composition;
using HiveMind.ViewModels.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>Draws a notice. The view models made every text in one ready to display.</summary>
internal static class NoticeBar
{
    /// <summary>Makes the bar of a notice.</summary>
    /// <param name="notice">The notice.</param>
    /// <param name="dismiss">Called when the user closes it or uses its action; null for one that can't be closed.</param>
    public static InfoBar Create(Notice notice, Action? dismiss)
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
            IsClosable = dismiss is not null,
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
                dismiss?.Invoke();
            };
            bar.ActionButton = button;
        }

        if (dismiss is not null)
        {
            bar.Closed += (_, _) => dismiss();
        }

        return bar;
    }
}
