using System.Security.Cryptography;
using HiveMind.Core.Audit;
using HiveMind.Core.Registry;
using HiveMind.Core.Storage;
using HiveMind.Testing;
using HiveMind.Testing.Registry;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;
using Microsoft.Extensions.Time.Testing;

namespace HiveMind.ViewModels.Tests;

/// <summary>
/// A <see cref="ShellServices"/> built from fakes and from real stores and a real journal in a
/// temporary folder, with a test UI thread. Text comes from the en-US <c>.resw</c> (R122). Dispose it
/// to close the journal, stop the UI thread and delete the folder.
/// </summary>
internal sealed class TestServices : IDisposable
{
    // Bounds every wait, so a broken ViewModel fails the test instead of hanging it.
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    private readonly TempDirectory _directory = new();

    /// <summary>Builds the services over <paramref name="fake"/>, or over a new fake.</summary>
    /// <param name="fake">The fake registry, or <see langword="null"/> for an empty one.</param>
    /// <param name="source">
    /// What the services read the registry through, such as a recorder wrapped around
    /// <paramref name="fake"/>; <see langword="null"/> means the fake itself.
    /// </param>
    public TestServices(FakeRegistrySource? fake = null, IRegistrySource? source = null)
    {
        Fake = fake ?? new FakeRegistrySource();
        var dataRoot = Path.Combine(_directory.Path, "data");
        Directory.CreateDirectory(dataRoot);
        Journal = UserJournal.Open(
            Path.Combine(dataRoot, "journal"), JournalKey, FakeRegistrySource.CurrentUserSid, elevated: false, Time);
        Settings = new SettingsStore(dataRoot, Journal);
        Services = new ShellServices(
            Source: source ?? Fake,
            Dispatcher: Ui,
            Clipboard: Clipboard,
            FileDialogs: FileDialogs,
            Notices: Notices,
            Operations: new OperationRunner(Ui, Notices, Time, EnUs.Get),
            Audit: Journal,
            Settings: Settings,
            Favorites: new FavoritesStore(dataRoot),
            Session: new SessionStore(dataRoot),
            Resolver: null,
            Host: new HostInfo(
                IsElevated: false,
                InstallFolderAdminOnly: true,
                InstallFolderProblem: null,
                DataRoot: new DataRootInfo(dataRoot, IsPortable: false, DataRootFallback.None),
                DataVolumeFileSystem: "NTFS",
                UserSid: FakeRegistrySource.CurrentUserSid),
            ExportRecoveryKey: _ => throw new NotSupportedException("No test here exports the recovery key."),
            Localize: EnUs.Get,
            Time: Time);
    }

    /// <summary>The fake registry behind the services.</summary>
    public FakeRegistrySource Fake { get; }

    /// <summary>The UI thread.</summary>
    public TestDispatcher Ui { get; } = new();

    public RecordingNotices Notices { get; } = new();

    public FakeClipboard Clipboard { get; } = new();

    public FakeFileDialogs FileDialogs { get; } = new();

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));

    /// <summary>The journal's key, for reading its records back.</summary>
    public byte[] JournalKey { get; } = RandomNumberGenerator.GetBytes(32);

    /// <summary>The real per-user journal the services record to; Verbose audit is off.</summary>
    public UserJournal Journal { get; }

    public SettingsStore Settings { get; }

    public ShellServices Services { get; }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A new tab over the services, showing This PC.</summary>
    public KeyTabViewModel NewTab(RegistryBitness bitness = RegistryBitness.Bits64) => new(Services, bitness);

    /// <summary>Runs a call on the UI thread, as the view makes it, and returns what it returned.</summary>
    public async Task<T> RunOnUiAsync<T>(Func<T> call)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Ui.Post(() =>
        {
            try
            {
                result.SetResult(call());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return await result.Task.WaitAsync(_timeout, Token);
    }

    /// <summary>Starts a call on the UI thread and waits for the task it returns.</summary>
    public async Task<T> AwaitOnUiAsync<T>(Func<Task<T>> call) => await (await RunOnUiAsync(call)).WaitAsync(_timeout, Token);

    /// <summary>Starts a call on the UI thread and waits for the task it returns.</summary>
    public async Task AwaitOnUiAsync(Func<Task> call) => await (await RunOnUiAsync(call)).WaitAsync(_timeout, Token);

    public void Dispose()
    {
        Journal.Dispose();
        Ui.Dispose();
        _directory.Dispose();
    }
}
