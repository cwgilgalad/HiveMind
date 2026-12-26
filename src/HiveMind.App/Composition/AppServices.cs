using System.ComponentModel;
using System.Security.Cryptography;
using System.Security.Principal;
using HiveMind.Core.Audit;
using HiveMind.Core.Crypto;
using HiveMind.Core.Storage;
using HiveMind.Interop.Crypto;
using HiveMind.Interop.Platform;
using HiveMind.Interop.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace HiveMind.App.Composition;

/// <summary>What all windows of the process share: the key, the journal, the stores and the registry.</summary>
internal sealed class AppServices : IAsyncDisposable
{
    private readonly Opened _opened;
    private readonly IUiDispatcher _dispatcher;
    private readonly QueuedReadAudit _audit;
    private readonly Func<string, string> _localize;

    // UI thread: the audit queue looks its strings up here.
    private AppServices(Opened opened, IUiDispatcher dispatcher, INotificationService notices, Func<string, string> localize)
    {
        _opened = opened;
        _dispatcher = dispatcher;
        _localize = localize;
        _audit = new QueuedReadAudit(opened.Journal, dispatcher, notices, localize);
    }

    /// <summary>Whether the session is elevated.</summary>
    public bool IsElevated => _opened.Host.IsElevated;

    /// <summary>Opens the services. Call it on the UI thread; everything slow runs on the thread pool.</summary>
    /// <param name="appDirectory">The folder that holds the exe.</param>
    /// <param name="dispatcher">The UI thread.</param>
    /// <param name="notices">Where the audit queue says that it can't write: the first window's notices.</param>
    /// <param name="localize">Looks up a string by its key.</param>
    /// <exception cref="JournalInUseException">HiveMind is already open for this account.</exception>
    /// <exception cref="MasterKeyUnavailableException">Windows can't open the key.</exception>
    /// <exception cref="IOException">The data folder or a file in it can't be used.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the data folder is denied.</exception>
    public static async Task<AppServices> OpenAsync(
        string appDirectory, IUiDispatcher dispatcher, INotificationService notices, Func<string, string> localize)
    {
        var opened = await Task.Run(() => OpenStoresAsync(appDirectory)).ConfigureAwait(true);
        return new AppServices(opened, dispatcher, notices, localize);
    }

    /// <summary>The services of one window. Call it on the UI thread.</summary>
    /// <param name="window">The window.</param>
    /// <param name="notices">Its notices.</param>
    public ShellServices ForWindow(Window window, INotificationService notices) => new(
        _opened.Source,
        _dispatcher,
        new WinUiClipboard(notices, _localize),
        new WinUiFileDialogs(WindowNative.GetWindowHandle(window), _dispatcher, notices, _localize),
        notices,
        new OperationRunner(_dispatcher, notices, TimeProvider.System, _localize),
        _audit,
        _opened.Settings,
        _opened.Favorites,
        _opened.Session,
        _opened.Resolver,
        _opened.Host,

        // The key that is open now. Loading it again would make a new one if the file were gone (R170).
        passphrase => MasterKeyBackup.Export(_opened.MasterKey, passphrase),
        _localize,
        TimeProvider.System);

    /// <summary>Writes what the audit queue still holds, then closes the journal and the key.</summary>
    public async ValueTask DisposeAsync()
    {
        await _audit.FlushAsync().ConfigureAwait(false);
        await Task.Run(() =>
        {
            _opened.Journal.Dispose();
            _opened.MasterKey.Dispose();
        }).ConfigureAwait(false);
    }

    // A pool thread.
    private static async Task<Opened> OpenStoresAsync(string appDirectory)
    {
        var sid = CurrentUserSid();
        var elevated = ElevationStatus.IsElevated();

        // Seconds for a folder on a slow disk, so beside the rest. Only the elevated banner needs it (R155).
        var audit = elevated ? Task.Run(() => InstallFolderAudit.Check(appDirectory)) : null;

        var root = DataRoot.Resolve(appDirectory, LocalAppData(), sid, folder => PortableDataFolder.Secure(folder, sid));
        MasterKey? masterKey = null;
        UserJournal? journal = null;
        var complete = false;
        try
        {
            masterKey = MasterKeyStore.LoadOrCreate(
                Path.Combine(root.Path, "master.key"), new DpapiKeyProtector(DataProtectionScope.CurrentUser));

            // Before any store reads or writes: it keeps a second HiveMind out (R139).
            journal = OpenJournal(Path.Combine(root.Path, "journal"), masterKey, sid, elevated);
            var fileSystem = FileSystemOf(root.Path);
            var verdict = audit is null ? null : await audit.ConfigureAwait(false);
            var host = new HostInfo(elevated, verdict?.AdminOnly ?? false, verdict?.Problem, root, fileSystem, sid)
            {
                JournalRecoveredFrom = journal.RecoveredFrom,
            };

            // Read here, so that the first window doesn't read them on the UI thread (R72).
            var settings = new SettingsStore(root.Path, journal);
            settings.Load();
            var favorites = new FavoritesStore(root.Path);
            favorites.Load();

            var opened = new Opened(
                masterKey,
                journal,
                host,
                LiveSource.Create(),
                new IndirectStringResolver(),
                settings,
                favorites,
                new SessionStore(root.Path));
            complete = true;
            return opened;
        }
        finally
        {
            if (!complete)
            {
                journal?.Dispose();
                masterKey?.Dispose();
            }
        }
    }

    private static string CurrentUserSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("The process token names no user.");
    }

    private static string LocalAppData() =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } folder
            ? folder
            : throw new DirectoryNotFoundException("Windows names no local app data folder for this account.");

    private static UserJournal OpenJournal(string directory, MasterKey masterKey, string sid, bool elevated)
    {
        var storeKey = KeyDerivation.DeriveStoreKey(masterKey, StoreKind.Journal);
        try
        {
            return UserJournal.Open(directory, storeKey, sid, elevated);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(storeKey);
        }
    }

    private static string? FileSystemOf(string folder)
    {
        try
        {
            return VolumeInfo.GetFileSystemName(folder);
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    private sealed record Opened(
        MasterKey MasterKey,
        UserJournal Journal,
        HostInfo Host,
        LiveSource Source,
        IndirectStringResolver Resolver,
        SettingsStore Settings,
        FavoritesStore Favorites,
        SessionStore Session);
}
