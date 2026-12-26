using System.Globalization;
using HiveMind.Core.Export;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Commands;
using HiveMind.ViewModels.Export;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Shell;

// What each command of the CommandTable does, and when it can.
public sealed partial class ShellViewModel
{
    /// <summary>
    /// Raised for a command the window carries out itself, such as opening a page or a dialog,
    /// focusing the address bar, or closing.
    /// </summary>
    public event EventHandler<CommandId>? ViewRequested;

    /// <summary>Whether a command can run now. Menus ask when they open: nothing tells when it changes.</summary>
    /// <param name="id">The command.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not a command.</exception>
    public bool CanExecute(CommandId id) => DisabledReason(id) is null;

    /// <summary>Why a command can't run now, as text to show.</summary>
    /// <param name="id">The command.</param>
    /// <returns>The reason, or <see langword="null"/> when the command can run.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not a command.</exception>
    public string? DisabledReason(CommandId id)
    {
        // Throws for an undefined command.
        _ = CommandTable.Get(id);
        if (HotkeyOf(id) is { } hotkey)
        {
            return Favorites.ForHotkey(hotkey) is null ? Text("Reason_NoFavorite", hotkey) : null;
        }

        var reasonKey = id switch
        {
            CommandId.CopyPath or CommandId.CopyPathShort or CommandId.CopyPathFull or CommandId.CopyPathPowerShell
                or CommandId.CopyPathRegHeader or CommandId.CopyPathNative or CommandId.CopyPathRegExe => CantCopyReason(id),
            CommandId.Export or CommandId.ExportReg or CommandId.ExportCsv or CommandId.ExportJson or CommandId.AddFavorite =>
                Unless(ActiveTab.CurrentKey is not null, "Reason_NeedsKey"),
            CommandId.RemoveFavorite when ActiveTab.CurrentKey is { } key =>
                Unless(Favorites.ForKey(key) is not null, "Reason_NotAFavorite"),
            CommandId.RemoveFavorite => "Reason_NeedsKey",
            CommandId.ExpandAllBelow => Unless(ActiveTab.Tree.Selected is not null, "Reason_NeedsTreeKey"),
            CommandId.Back => Unless(ActiveTab.CanGoBack, "Reason_NoEarlierKey"),
            CommandId.Forward => Unless(ActiveTab.CanGoForward, "Reason_NoLaterKey"),
            CommandId.Parent => Unless(ActiveTab.CurrentKey?.Parent is not null, "Reason_NoParent"),
            _ => null,
        };
        return reasonKey is null ? null : _services.Localize(reasonKey);
    }

    /// <summary>Whether a command that is a setting or a choice is on. Menus ask when they open.</summary>
    /// <param name="id">The command.</param>
    /// <returns>Its state, or <see langword="null"/> for a command that is neither on nor off.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not a command.</exception>
    public bool? IsChecked(CommandId id)
    {
        // Throws for an undefined command.
        _ = CommandTable.Get(id);
        return id switch
        {
            CommandId.ToggleInspector => Settings.ShowInspector,
            CommandId.ToggleStatusBar => Settings.ShowStatusBar,
            CommandId.ToggleExpertMode => Settings.Mode == UiMode.Expert,
            CommandId.DensityCompact => Settings.Density == Density.Compact,
            CommandId.DensityComfortable => Settings.Density == Density.Comfortable,
            CommandId.ThemeSystem => Settings.Theme == ThemeSetting.System,
            CommandId.ThemeLight => Settings.Theme == ThemeSetting.Light,
            CommandId.ThemeDark => Settings.Theme == ThemeSetting.Dark,
            CommandId.View64 => ActiveTab.Bitness == RegistryBitness.Bits64,
            CommandId.View32 => ActiveTab.Bitness == RegistryBitness.Bits32,
            _ => null,
        };
    }

    /// <summary>
    /// Runs a command under <see cref="GuardAsync"/>. One that can't run now shows why in a toast and
    /// does nothing else; Back, Forward and Parent stay silent, as they do in other apps.
    /// </summary>
    /// <param name="id">The command.</param>
    /// <returns>A task that completes when the command has finished.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="id"/> is not a command.</exception>
    public Task ExecuteAsync(CommandId id)
    {
        if (DisabledReason(id) is not { } reason)
        {
            return GuardAsync(() => RunAsync(id));
        }

        if (id is not (CommandId.Back or CommandId.Forward or CommandId.Parent))
        {
            _services.Notices.Toast(new Notice(
                NoticeSeverity.Info, _services.Localize(CommandTable.Get(id).LabelKey), reason));
        }

        return Task.CompletedTask;
    }

    // UI thread, for a command that can run.
    private Task RunAsync(CommandId id)
    {
        switch (id)
        {
            case CommandId.Exit or CommandId.Export or CommandId.Columns or CommandId.Font or CommandId.AddressBar
                or CommandId.CommandPalette or CommandId.OrganizeFavorites or CommandId.Settings
                or CommandId.KeyboardShortcuts or CommandId.HelpTopics or CommandId.About:
                ViewRequested?.Invoke(this, id);
                break;

            case CommandId.NewTab:
                NewTab();
                break;
            case CommandId.CloseTab:
                CloseTab(ActiveTab);
                break;
            case CommandId.NextTab:
                ActiveTab = Tabs[(Tabs.IndexOf(ActiveTab) + 1) % Tabs.Count];
                break;
            case CommandId.PreviousTab:
                ActiveTab = Tabs[(Tabs.IndexOf(ActiveTab) + Tabs.Count - 1) % Tabs.Count];
                break;
            case CommandId.SourcesThisPc:
                ShowThisPc();
                break;

            case CommandId.CopyPath or CommandId.CopyPathShort or CommandId.CopyPathFull or CommandId.CopyPathPowerShell
                or CommandId.CopyPathRegHeader or CommandId.CopyPathNative or CommandId.CopyPathRegExe:
                ActiveTab.CopyPath(FormatOf(id));
                break;

            case CommandId.ExportReg:
                return ExportAsync(ExportKind.RegFile5);
            case CommandId.ExportCsv:
                return ExportAsync(ExportKind.Csv);
            case CommandId.ExportJson:
                return ExportAsync(ExportKind.Json);

            case CommandId.ToggleInspector:
                Change(current => current with { ShowInspector = !current.ShowInspector });
                break;
            case CommandId.ToggleStatusBar:
                Change(current => current with { ShowStatusBar = !current.ShowStatusBar });
                break;
            case CommandId.ToggleExpertMode:
                Change(current => current with { Mode = current.Mode == UiMode.Expert ? UiMode.Simple : UiMode.Expert });
                break;
            case CommandId.DensityCompact:
                Change(current => current with { Density = Density.Compact });
                break;
            case CommandId.DensityComfortable:
                Change(current => current with { Density = Density.Comfortable });
                break;
            case CommandId.ThemeSystem:
                Change(current => current with { Theme = ThemeSetting.System });
                break;
            case CommandId.ThemeLight:
                Change(current => current with { Theme = ThemeSetting.Light });
                break;
            case CommandId.ThemeDark:
                Change(current => current with { Theme = ThemeSetting.Dark });
                break;

            case CommandId.View64:
                return ActiveTab.SetBitnessAsync(RegistryBitness.Bits64);
            case CommandId.View32:
                return ActiveTab.SetBitnessAsync(RegistryBitness.Bits32);
            case CommandId.ExpandAllBelow:
                return ExpandAllBelowAsync();
            case CommandId.Refresh:
                return ActiveTab.RefreshAsync();
            case CommandId.Back:
                return ActiveTab.GoBackAsync();
            case CommandId.Forward:
                return ActiveTab.GoForwardAsync();
            case CommandId.Parent:
                return ActiveTab.GoToParentAsync();

            case CommandId.AddFavorite:
                Favorites.Add(ActiveTab.CurrentKey!);
                break;
            case CommandId.RemoveFavorite:
                Favorites.Remove(Favorites.ForKey(ActiveTab.CurrentKey!)!.Id);
                break;
            case CommandId.ImportRegeditFavorites:
                return Favorites.ImportRegeditAsync(_services.Source);
            case CommandId.ShowTipsAgain:
                Onboarding.ShowTipsAgain();
                break;

            default:
                return HotkeyOf(id) is { } hotkey
                    ? ActiveTab.NavigateToSavedPathAsync(Favorites.ForHotkey(hotkey)!.Path)
                    : throw new ArgumentOutOfRangeException(nameof(id), id, "The shell doesn't map this command.");
        }

        return Task.CompletedTask;
    }

    // A tab still waiting for its restored key is not at This PC, though it shows it.
    private void ShowThisPc()
    {
        if (Tabs.FirstOrDefault(tab => tab.CurrentKey is null && !tab.IsWaitingToRestore) is { } tab)
        {
            ActiveTab = tab;
        }
        else
        {
            NewTab();
        }
    }

    private Task<ExportResult?> ExportAsync(ExportKind kind) =>
        Export.ExportAsync(new ExportScope(ActiveTab.CurrentKey!, ActiveTab.Bitness, true), kind);

    private void Change(Func<HiveMindSettings, HiveMindSettings> change) => SettingsPage.Change(change);

    private async Task ExpandAllBelowAsync()
    {
        var tree = ActiveTab.Tree;
        var row = tree.Selected!;
        var limit = tree.ExpandAllLimit;
        int expanded;
        try
        {
            // The runner's work is synchronous, so it waits on its own pool thread for the walk, which
            // needs the UI thread for its rows.
            expanded = await _services.Operations.RunAsync(
                _services.Localize("Tree_ExpandAll_Title"),
                (progress, token) => tree.ExpandAllBelowAsync(row, progress, token).GetAwaiter().GetResult(),
                toastWhenDone: false).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The user cancelled; the keys expanded so far stay.
            return;
        }

        if (expanded >= limit)
        {
            await _services.Dispatcher.RunAsync(() => _services.Notices.Toast(new Notice(
                NoticeSeverity.Info,
                _services.Localize(CommandTable.Get(CommandId.ExpandAllBelow).LabelKey),
                Text("Tree_ExpandAll_LimitReached", expanded)))).ConfigureAwait(false);
        }
    }

    // The .resw key of why the current key's path can't be copied; null when it can.
    private string? CantCopyReason(CommandId id)
    {
        if (ActiveTab.CurrentKey is not { } key)
        {
            return "Reason_NeedsKey";
        }

        // The clipboard's text ends at a NUL, so no format can carry one (R133).
        if (key.Segments.Any(name => name.Contains('\0', StringComparison.Ordinal)))
        {
            return "CopyPath_NameHasNul";
        }

        return PathFormatter.CanFormat(key, FormatOf(id) ?? ActiveTab.Address.DisplayFormat, _services.Host.UserSid)
            ? null
            : id switch
            {
                CommandId.CopyPathRegExe => "CopyPath_CantRegExe",
                CommandId.CopyPathRegHeader => "CopyPath_CantRegHeader",
                _ => "CopyPath_CantNative",
            };
    }

    // The format a copy command names; null for the one the address bar shows.
    private static PathFormat? FormatOf(CommandId id) => id switch
    {
        CommandId.CopyPathShort => PathFormat.Abbreviated,
        CommandId.CopyPathFull => PathFormat.Full,
        CommandId.CopyPathPowerShell => PathFormat.PowerShell,
        CommandId.CopyPathRegHeader => PathFormat.RegHeader,
        CommandId.CopyPathNative => PathFormat.Native,
        CommandId.CopyPathRegExe => PathFormat.RegExe,
        _ => null,
    };

    // 1 to 9 for the commands that go to a favorite, null for the others.
    private static int? HotkeyOf(CommandId id) =>
        id is >= CommandId.Favorite1 and <= CommandId.Favorite9 ? id - CommandId.Favorite1 + 1 : null;

    private static string? Unless(bool enabled, string reasonKey) => enabled ? null : reasonKey;

    private string Text(string key, int argument) =>
        string.Format(CultureInfo.CurrentCulture, _services.Localize(key), argument);
}
