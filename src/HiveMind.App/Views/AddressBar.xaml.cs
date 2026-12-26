using System.ComponentModel;
using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Address;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HiveMind.App.Views;

/// <summary>
/// The bar above the panes (NAV-03, NAV-04): Back, Forward, Parent key and Refresh, the current key as
/// breadcrumbs or as text to edit, the path found on the clipboard, and the button of the inspector.
/// </summary>
public sealed partial class AddressBar : UserControl
{
    // The most of the bar's width that the clipboard's path takes, and its widest.
    private const double ChipShare = 0.3;
    private const double MaxChipWidth = 320;

    private ShellViewModel? _shell;
    private KeyTabViewModel? _tab;

    // The part of the box that has the keyboard, once the box's template is there.
    private TextBox? _editor;

    // Whether the box shows in place of the breadcrumbs: from when it gets the keyboard until it loses it.
    private bool _editing;

    // The text this view put into the box last. While the box holds it, the user hasn't changed it.
    private string _given = string.Empty;

    // The text the user pressed Enter on, until they type on.
    private string? _submitted;
    private int _submission;

    private CancellationTokenSource? _suggesting;
    private FlyoutBase? _siblings;

    /// <summary>Makes a bar that shows nothing yet.</summary>
    public AddressBar()
    {
        InitializeComponent();
        Describe(Back, CommandId.Back);
        Describe(Forward, CommandId.Forward);
        Describe(ParentKey, CommandId.Parent);
        Describe(Refresh, CommandId.Refresh);
        Describe(InspectorToggle, CommandId.ToggleInspector);
        Box.PlaceholderText = Localized.Get("Address_Placeholder");
        Trail.LevelChosen += OnLevelChosen;
        Trail.SiblingsRequested += OnSiblingsRequested;
        Trail.EmptyPartTapped += FocusBox;
        SizeChanged += (_, e) => ChipText.MaxWidth = Math.Min(e.NewSize.Width * ChipShare, MaxChipWidth);
    }

    /// <summary>The user is done here, and the tree gets the keyboard.</summary>
    internal event Action? Finished;

    /// <summary>Follows the shell's settings. <see cref="Show"/> comes next.</summary>
    /// <param name="shell">The window's shell.</param>
    internal void Attach(ShellViewModel shell)
    {
        _shell = shell;
        ShowSettings();
    }

    /// <summary>Shows a tab in place of the last one.</summary>
    /// <param name="tab">The tab.</param>
    internal void Show(KeyTabViewModel tab)
    {
        Leave();
        _tab = tab;
        tab.PropertyChanged += OnTabChanged;
        tab.Address.PropertyChanged += OnAddressChanged;
        Give(tab.Address.Text);
        if (_editing)
        {
            _editor?.SelectAll();
        }

        ShowCommands();
        ShowLevels();
        ShowChip();
    }

    /// <summary>Stops following the tab.</summary>
    internal void Leave()
    {
        CancelSuggestions();
        _siblings?.Hide();
        _siblings = null;
        _submission++;
        _submitted = null;
        if (_tab is { } tab)
        {
            _tab = null;
            tab.PropertyChanged -= OnTabChanged;
            tab.Address.PropertyChanged -= OnAddressChanged;

            // What the user typed and didn't go to is no part of the tab.
            tab.Address.Show(tab.CurrentKey);
        }
    }

    /// <summary>Shows what the settings say about the bar.</summary>
    internal void ShowSettings()
    {
        InspectorToggle.IsChecked = _shell?.Settings.ShowInspector == true;
        ShowChip();
    }

    /// <summary>Gives the box the keyboard, with all of its text selected.</summary>
    internal void FocusBox()
    {
        if (_editor is { } editor)
        {
            editor.Focus(FocusState.Programmatic);
            editor.SelectAll();
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Group);

    private static void Describe(FrameworkElement button, CommandId id)
    {
        AutomationProperties.SetName(button, Localized.Get(CommandTable.Get(id).LabelKey));
        ToolTipService.SetToolTip(button, CommandTable.TooltipFor(id, Localized.Get));
    }

    private void OnBack(object sender, RoutedEventArgs e) => Execute(CommandId.Back);

    private void OnForward(object sender, RoutedEventArgs e) => Execute(CommandId.Forward);

    private void OnParent(object sender, RoutedEventArgs e) => Execute(CommandId.Parent);

    private void OnRefresh(object sender, RoutedEventArgs e) => Execute(CommandId.Refresh);

    private void Execute(CommandId id)
    {
        if (_shell is { } shell)
        {
            App.Run(shell.ExecuteAsync(id));
        }
    }

    // Runs what the user asked of the active tab.
    private void Guard(Func<Task> action)
    {
        if (_shell is { } shell)
        {
            App.Run(shell.GuardAsync(action));
        }
    }

    private void OnInspectorToggled(object sender, RoutedEventArgs e)
    {
        // The button also changes as it follows the setting.
        if (_shell is { } shell && InspectorToggle.IsChecked != shell.Settings.ShowInspector)
        {
            App.Run(ToggleInspectorAsync(shell));
        }
    }

    private async Task ToggleInspectorAsync(ShellViewModel shell)
    {
        await shell.ExecuteAsync(CommandId.ToggleInspector).ConfigureAwait(true);

        // The setting stays as it was when it can't be saved.
        ShowSettings();
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(KeyTabViewModel.CanGoBack) or nameof(KeyTabViewModel.CanGoForward) or nameof(KeyTabViewModel.CurrentKey))
        {
            ShowCommands();
        }
    }

    private void OnAddressChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AddressBarViewModel.Text) when _tab is { } tab && tab.Address.Text != Box.Text:
                // What the user is typing stays, whatever the tab does meanwhile.
                if (!_editing || Box.Text == _given || Box.Text == _submitted)
                {
                    Give(tab.Address.Text);
                }

                break;
            case nameof(AddressBarViewModel.Segments):
                ShowLevels();
                break;
            case nameof(AddressBarViewModel.Chip):
                ShowChip();
                break;
        }
    }

    // Nothing tells when a command can run, but only the tab's moves change these.
    private void ShowCommands()
    {
        if (_shell is { } shell)
        {
            Back.IsEnabled = shell.CanExecute(CommandId.Back);
            Forward.IsEnabled = shell.CanExecute(CommandId.Forward);
            ParentKey.IsEnabled = shell.CanExecute(CommandId.Parent);
        }
    }

    private void ShowLevels()
    {
        if (_tab is { } tab)
        {
            Trail.Show(tab.Address.Segments, segment => tab.Address.FormatForDisplay(segment.Path));
            Trail.Fit(Area.ActualWidth);
        }
    }

    private void OnAreaSizeChanged(object sender, SizeChangedEventArgs e) => Trail.Fit(e.NewSize.Width);

    private void OnLevelChosen(BreadcrumbSegment? segment)
    {
        if (segment is null)
        {
            Execute(CommandId.SourcesThisPc);
        }
        else if (_tab is { } tab)
        {
            Guard(() => tab.NavigateAsync(segment.Path));
        }
    }

    private void OnSiblingsRequested(BreadcrumbSegment segment, FrameworkElement button)
    {
        if (_shell is { } shell && _tab is { } tab)
        {
            _siblings = SiblingList.Open(shell, tab, segment, button);
        }
    }

    private void ShowChip()
    {
        var chip = _shell?.Settings.ShowClipboardChip == true ? _tab?.Address.Chip : null;
        Chip.Visibility = chip is null ? Visibility.Collapsed : Visibility.Visible;
        if (chip is not null)
        {
            var path = RegistryNames.ForDisplay(chip.Text);
            ChipText.Text = Localized.Format("Address_Chip_Label", path);
            AutomationProperties.SetName(Chip, ChipText.Text);
            ToolTipService.SetToolTip(Chip, path);
        }
    }

    private void OnChip(object sender, RoutedEventArgs e)
    {
        if (_tab is { Address.Chip.Target: { } target } tab)
        {
            Guard(() => tab.NavigateAsync(target.Key, target.ValueName));
        }
    }

    // Not Loaded: the window loads its content while it is still collapsed, before the box has its parts.
    private void OnBoxSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_editor is not null || VisualTree.FindByName(Box, "TextBox") is not TextBox editor)
        {
            return;
        }

        _editor = editor;
        editor.IsSpellCheckEnabled = false;
        AutomationProperties.SetAutomationId(editor, "AddressBox");
        AutomationProperties.SetName(editor, Localized.Get("Address_Name"));

        // Its own, not the one every text box shares: while this menu has the keyboard, the text stays.
        var menu = new TextCommandBarFlyout();
        menu.Closed += (_, _) => DispatcherQueue.TryEnqueue(EndEditingWithoutFocus);
        editor.ContextFlyout = menu;
    }

    private void OnBoxGotFocus(object sender, RoutedEventArgs e)
    {
        // The event comes late: the keyboard may have gone on by now.
        if (_editing || !VisualTree.HasFocus(Box))
        {
            return;
        }

        _editing = true;
        Trail.Visibility = Visibility.Collapsed;
        Box.Opacity = 1;
        Box.IsHitTestVisible = true;
        _editor?.SelectAll();
        if (Box.Text.Length == 0)
        {
            Suggest(string.Empty);
        }
    }

    private void OnBoxLostFocus(object sender, RoutedEventArgs e) => EndEditingWithoutFocus();

    private void EndEditingWithoutFocus()
    {
        // The box loses the keyboard to its own buttons and menu too, and to another program's window.
        if (!_editing || VisualTree.HasFocus(Box) || _editor?.ContextFlyout?.IsOpen == true)
        {
            return;
        }

        _editing = false;
        Restore();
        Box.Opacity = 0;
        Box.IsHitTestVisible = false;
        Trail.Visibility = Visibility.Visible;
        Trail.Fit(Area.ActualWidth);
    }

    // Puts the current key's path back.
    private void Restore()
    {
        CancelSuggestions();
        _submission++;
        _submitted = null;
        if (_tab is { } tab)
        {
            tab.Address.Show(tab.CurrentKey);
            Give(tab.Address.Text);
        }
    }

    private void Give(string text)
    {
        _given = text;
        if (Box.Text != text)
        {
            Box.Text = text;
        }
    }

    private void OnBoxPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            Restore();
            Finished?.Invoke();
        }
    }

    // The box raises this a moment after a change, so the text may be one that was already gone to.
    private void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (!_editing || _tab is not { } tab || Box.Text == _submitted)
        {
            return;
        }

        if (args.Reason != AutoSuggestionBoxTextChangeReason.ProgrammaticChange)
        {
            _submission++;
            _submitted = null;
            tab.Address.Text = Box.Text;
        }

        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            Suggest(Box.Text);
        }
    }

    private void OnQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (_tab is not { } tab)
        {
            return;
        }

        // A path HiveMind wrote is read as it is; one the user typed or pasted may have spaces around it.
        var chosen = args.ChosenSuggestion as string;
        var text = chosen ?? args.QueryText;
        var isSaved = chosen is not null || text == _given;
        CancelSuggestions();
        _submitted = text;
        tab.Address.Text = text;
        var submission = ++_submission;
        Guard(() => SubmitAsync(tab, text, isSaved, submission));
    }

    private async Task SubmitAsync(KeyTabViewModel tab, string text, bool isSaved, int submission)
    {
        var isPath = await (isSaved ? tab.NavigateToSavedPathAsync(text) : tab.NavigateToTextAsync(text)).ConfigureAwait(true);

        // The user may have typed on, or gone elsewhere, before the key showed.
        if (isPath && submission == _submission && VisualTree.HasFocus(Box))
        {
            Finished?.Invoke();
        }
    }

    private void Suggest(string text)
    {
        CancelSuggestions();
        if (_tab is { } tab)
        {
            Guard(() => SuggestAsync(tab, text));
        }
    }

    private async Task SuggestAsync(KeyTabViewModel tab, string text)
    {
        using var cancellation = new CancellationTokenSource();
        _suggesting = cancellation;
        IReadOnlyList<string> suggestions;
        try
        {
            suggestions = text.Length == 0
                ? [.. tab.Address.PathHistory.Select(RegistryNames.ForDisplay)]
                : await tab.Address.GetSuggestionsAsync(text, tab.Bitness, cancellation.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            if (_suggesting == cancellation)
            {
                _suggesting = null;
            }
        }

        if (!cancellation.IsCancellationRequested && _editing)
        {
            Box.ItemsSource = suggestions;
            Box.IsSuggestionListOpen = suggestions.Count > 0;
        }
    }

    // Closes the list too: it is about a text that is no longer there.
    private void CancelSuggestions()
    {
        _suggesting?.Cancel();
        _suggesting = null;
        Box.IsSuggestionListOpen = false;
    }
}
