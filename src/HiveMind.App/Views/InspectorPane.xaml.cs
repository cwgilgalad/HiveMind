using System.ComponentModel;
using HiveMind.App.Composition;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Shell;
using HiveMind.ViewModels.Values;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace HiveMind.App.Views;

/// <summary>What HiveMind knows about the active tab's key, beside its values (VIEW-04, VIEW-05).</summary>
public sealed partial class InspectorPane : UserControl
{
    private KeyTabViewModel? _tab;

    // The flag lines on screen are of this list.
    private IReadOnlyList<string> _flags = [];

    /// <summary>Makes a pane without a key.</summary>
    public InspectorPane()
    {
        InitializeComponent();
        var name = Localized.Get("Command_ToggleInspector_Label");
        Heading.Text = name;
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetName(Scroller, name);
        NoKey.Text = Localized.Get("Inspector_NoKey");
        SecurityHeading.Text = Localized.Get("Inspector_Security");
    }

    /// <summary>Shows a tab's key in place of the last one.</summary>
    /// <param name="tab">The tab.</param>
    internal void Show(KeyTabViewModel tab)
    {
        Leave();
        _tab = tab;
        tab.PropertyChanged += OnTabChanged;
        tab.Details.PropertyChanged += OnDetailsChanged;
        tab.Values.PropertyChanged += OnValuesChanged;
        ShowKey();
    }

    /// <summary>Stops following the tab.</summary>
    internal void Leave()
    {
        if (_tab is { } tab)
        {
            _tab = null;
            tab.PropertyChanged -= OnTabChanged;
            tab.Details.PropertyChanged -= OnDetailsChanged;
            tab.Values.PropertyChanged -= OnValuesChanged;
        }
    }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new ViewAutomationPeer(this, AutomationControlType.Pane);

    // Shows a line, or no line at all.
    private static void SetLine(TextBlock line, string? text)
    {
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (line.Text != text)
        {
            line.Text = text ?? string.Empty;
            ToolTipService.SetToolTip(line, text);
        }
    }

    private void OnTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(KeyTabViewModel.CurrentKey))
        {
            ShowKey();
        }
    }

    private void OnDetailsChanged(object? sender, PropertyChangedEventArgs e) => ShowKey();

    private void OnValuesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ValueListViewModel.LoadProblem))
        {
            ShowKey();
        }
    }

    // The name and the path are of the key that the other lines describe, not of the one that is loading.
    private void ShowKey()
    {
        var details = _tab?.CurrentKey is null ? null : _tab.Details;
        var key = details?.Key;
        NoKey.Visibility = key is null ? Visibility.Visible : Visibility.Collapsed;
        KeyLines.Visibility = key is null ? Visibility.Collapsed : Visibility.Visible;
        if (details is null || key is null)
        {
            return;
        }

        SetLine(KeyName, RegistryNames.ForDisplay(key.Leaf));
        SetLine(KeyPath, RegistryNames.ForDisplay(PathFormatter.Format(key, PathFormat.Full)));

        var read = details.Details;
        SetLine(SubKeys, read is null ? null : Localized.Format("Inspector_SubKeys", read.SubKeyCount));
        SetLine(ValueCount, read is null ? null : Localized.Format("Inspector_Values", read.ValueCount));
        SetLine(
            DataSize,
            details.IsLocked || _tab!.Values.LoadProblem is not null
                ? null
                : Localized.Format("Inspector_DataSize", Texts.Number(details.TotalDataSize)));
        SetLine(KeyClass, details.ClassName is { } className ? Localized.Format("Inspector_Class", className) : null);
        SetLine(LastWrite, read?.LastWriteTime is { } time ? Localized.Format("Inspector_LastWrite", Texts.LongDate(time)) : null);
        ShowFlags(details.FlagTexts);
        SetLine(Wow64, details.Wow64Text);

        Security.Visibility = details.ShowSecurity ? Visibility.Visible : Visibility.Collapsed;
        SetLine(Owner, details.OwnerText);
        SetLine(Access, details.AccessText);
        SetLine(Inheritance, details.InheritanceText);
    }

    private void ShowFlags(IReadOnlyList<string> texts)
    {
        if (_flags == texts)
        {
            return;
        }

        _flags = texts;
        Flags.Children.Clear();
        foreach (var text in texts)
        {
            var line = new TextBlock { Style = (Style)Resources["LineStyle"] };
            SetLine(line, text);
            Flags.Children.Add(line);
        }

        Flags.Visibility = texts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
