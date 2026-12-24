using HiveMind.Core.Audit;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Shell;

/// <summary>
/// The services every screen's ViewModel uses, which the App builds once at startup. Later
/// milestones add their services here.
/// </summary>
/// <param name="Source">Where the registry is read from.</param>
/// <param name="Dispatcher">The UI thread, the only thread that changes what the view binds (R72).</param>
/// <param name="Clipboard">The system clipboard.</param>
/// <param name="FileDialogs">The system's open and save dialogs.</param>
/// <param name="Notices">Where notices and toasts go.</param>
/// <param name="Operations">Runs long operations off the UI thread (UX-06).</param>
/// <param name="Audit">
/// The per-user journal, which the App wraps in a <see cref="QueuedReadAudit"/>; it drops navigation
/// unless Verbose audit is on.
/// </param>
/// <param name="Settings">The user's settings.</param>
/// <param name="Favorites">The user's favorites.</param>
/// <param name="Session">The tabs and path history kept between runs.</param>
/// <param name="Resolver">Resolves indirect strings, or <see langword="null"/> where there is none.</param>
/// <param name="Host">What the App found out about the machine and the install.</param>
/// <param name="ExportRecoveryKey">
/// Takes a passphrase and returns the recovery key's backup file, sealed with it: Phase 0's
/// <c>MasterKeyBackup.Export</c>, which the App wires.
/// </param>
/// <param name="Localize">
/// Maps a <c>.resw</c> key to its text: the App wires the <c>.resw</c> loader and the tests pass
/// the en-US file's text. Every ViewModel that shows text takes it through this (R122).
/// </param>
/// <param name="Time">The clock.</param>
public sealed record ShellServices(
    IRegistrySource Source,
    IUiDispatcher Dispatcher,
    IClipboard Clipboard,
    IFileDialogs FileDialogs,
    INotificationService Notices,
    IOperationRunner Operations,
    IAuditSink Audit,
    SettingsStore Settings,
    FavoritesStore Favorites,
    SessionStore Session,
    IIndirectStringResolver? Resolver,
    HostInfo Host,
    Func<string, byte[]> ExportRecoveryKey,
    Func<string, string> Localize,
    TimeProvider Time);
