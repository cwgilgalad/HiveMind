using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Details;

/// <summary>
/// The details pane for the selected key (VIEW-04, VIEW-05): its counts, class name, last write
/// time, total data size, flags, WOW64 status, and who owns it and what the user can do with it.
/// Every property changes on the UI thread, and all of them change together when a load ends.
/// </summary>
public sealed class KeyDetailsViewModel : ObservableObject
{
    private readonly IRegistrySource _source;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<string, string> _localize;

    // Guards the load generation, which a load reads after its await.
    private readonly Lock _gate = new();
    private int _generation;

    // The rest is read and written on the UI thread only.
    private RegistryPath? _key;
    private KeyDetails? _details;
    private string? _className;
    private long _totalDataSize;
    private IReadOnlyList<string> _flagTexts = [];
    private string? _wow64Text;
    private bool _showSecurity;
    private string? _ownerText;
    private string? _accessText;
    private string? _inheritanceText;
    private bool _isLocked;

    /// <summary>Creates an empty pane.</summary>
    /// <param name="source">Where the details come from.</param>
    /// <param name="dispatcher">The UI thread, the only thread that changes the properties.</param>
    /// <param name="localize">Looks up a string by its <c>.resw</c> key. Called on the UI thread only.</param>
    public KeyDetailsViewModel(IRegistrySource source, IUiDispatcher dispatcher, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(localize);
        _source = source;
        _dispatcher = dispatcher;
        _localize = localize;
    }

    /// <summary>The key that everything else here describes, or null before the first load ends.</summary>
    public RegistryPath? Key
    {
        get => _key;
        private set => SetProperty(ref _key, value);
    }

    /// <summary>The key's class name, ready to show, or null when the key has none.</summary>
    public string? ClassName
    {
        get => _className;
        private set => SetProperty(ref _className, value);
    }

    /// <summary>The key's details, or null when the key is locked or couldn't be read.</summary>
    public KeyDetails? Details
    {
        get => _details;
        private set => SetProperty(ref _details, value);
    }

    /// <summary>The full size of every value's data, in bytes.</summary>
    public long TotalDataSize
    {
        get => _totalDataSize;
        private set => SetProperty(ref _totalDataSize, value);
    }

    /// <summary>One line for each flag the key has (volatile, link, hive root, virtualization), in a fixed order.</summary>
    public IReadOnlyList<string> FlagTexts
    {
        get => _flagTexts;
        private set => SetProperty(ref _flagTexts, value);
    }

    /// <summary>How WOW64 treats the key in this view, or null when it leaves the key alone.</summary>
    public string? Wow64Text
    {
        get => _wow64Text;
        private set => SetProperty(ref _wow64Text, value);
    }

    /// <summary>Whether the pane shows a security section: the source can read security.</summary>
    public bool ShowSecurity
    {
        get => _showSecurity;
        private set => SetProperty(ref _showSecurity, value);
    }

    /// <summary>Who owns the key, by name or, when the name is unknown, by SID.</summary>
    public string? OwnerText
    {
        get => _ownerText;
        private set => SetProperty(ref _ownerText, value);
    }

    /// <summary>What the current user can do with the key.</summary>
    public string? AccessText
    {
        get => _accessText;
        private set => SetProperty(ref _accessText, value);
    }

    /// <summary>Where the key's permissions come from: the parent key, the key itself, or both.</summary>
    public string? InheritanceText
    {
        get => _inheritanceText;
        private set => SetProperty(ref _inheritanceText, value);
    }

    /// <summary>Whether the key is in SAM or SECURITY, which HiveMind never reads (SEC-06).</summary>
    public bool IsLocked
    {
        get => _isLocked;
        private set => SetProperty(ref _isLocked, value);
    }

    /// <summary>
    /// Shows a key's details in place of the last key's. Nothing is cleared first: every property
    /// changes at once when the load ends. A newer load ends this one quietly, and so does
    /// cancelling it. A key that can't be read shows what could be read instead of throwing.
    /// Call it on the UI thread.
    /// </summary>
    /// <param name="key">The key to describe.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="values">The key's values, as the value list read them, for the total data size.</param>
    /// <param name="cancellationToken">Ends the load; the pane keeps what it showed.</param>
    /// <returns>A task that completes once the details are shown, or the load ended.</returns>
    public async Task LoadAsync(
        RegistryPath key, RegistryBitness bitness, IReadOnlyList<ValueEntry> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);

        // Every word the load needs is looked up here, on the UI thread, before the thread pool runs.
        var wording = new Wording(_localize);

        int generation;
        lock (_gate)
        {
            generation = ++_generation;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        long totalDataSize = 0;
        foreach (var value in values)
        {
            totalDataSize += value.DataLength;
        }

        var wow64Text = Wow64TextFor(key, bitness, wording);
        var showSecurity = (_source.Capabilities & SourceCapabilities.Security) != 0;

        Shown shown;
        if (ProtectedHives.IsProtected(key))
        {
            // SEC-06: SAM and SECURITY are never read, so the source is never asked.
            shown = new Shown(key, null, null, totalDataSize, [], wow64Text, showSecurity, null, wording.AccessLocked, null, IsLocked: true);
        }
        else
        {
            try
            {
                shown = await Task.Run(
                    () => Read(key, bitness, totalDataSize, wow64Text, showSecurity, wording), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }

        await ShowAsync(generation, shown, cancellationToken).ConfigureAwait(false);
    }

    // Thread pool. Reads the key's details and, when the source can, its security. A read that fails
    // leaves its part empty and the rest still shown.
    private Shown Read(
        RegistryPath key, RegistryBitness bitness, long totalDataSize, string? wow64Text, bool showSecurity, Wording wording)
    {
        KeyDetails? details = null;
        try
        {
            details = _source.QueryKey(key, bitness);
        }
        catch (RegistrySourceException)
        {
            // The key went away or was locked after its values were read: show the rest.
        }

        string? ownerText = null;
        string? accessText = null;
        string? inheritanceText = null;
        if (showSecurity)
        {
            try
            {
                var security = _source.GetSecuritySummary(key, bitness);
                ownerText = Format(wording.Owner, RegistryNames.ForDisplay(security.OwnerName ?? security.OwnerSid));
                accessText = AccessTextFor(security.CurrentUserAccess, wording);
                inheritanceText = security.InheritanceProtected ? wording.InheritanceProtected
                    : security.HasExplicitAces ? wording.InheritanceMixed
                    : wording.InheritanceInherited;
            }
            catch (RegistrySourceException)
            {
                accessText = wording.AccessUnreadable;
            }
        }

        var flagTexts = details is null ? [] : FlagTextsFor(details, wording);
        var className = string.IsNullOrEmpty(details?.ClassName) ? null : RegistryNames.ForDisplay(details.ClassName);
        return new Shown(
            key, details, className, totalDataSize, flagTexts, wow64Text, showSecurity, ownerText, accessText, inheritanceText, IsLocked: false);
    }

    private static string[] FlagTextsFor(KeyDetails details, Wording wording)
    {
        var flags = details.Flags;
        var texts = new List<string>();
        if ((flags & KeyAttributes.Volatile) != 0)
        {
            texts.Add(wording.FlagVolatile);
        }

        if ((flags & KeyAttributes.SymbolicLink) != 0)
        {
            texts.Add(details.LinkTarget is { } target
                ? Format(wording.FlagSymbolicLink, RegistryNames.ForDisplay(target))
                : wording.FlagSymbolicLinkUnnamed);
        }

        if ((flags & KeyAttributes.HiveRoot) != 0)
        {
            texts.Add(wording.FlagHiveRoot);
        }

        if ((flags & KeyAttributes.VirtualizationEnabled) != 0)
        {
            texts.Add(wording.FlagVirtualizationOn);
        }
        else if ((flags & KeyAttributes.VirtualizationCandidate) != 0)
        {
            texts.Add(wording.FlagVirtualizationOff);
        }

        if ((flags & KeyAttributes.VirtualTarget) != 0)
        {
            texts.Add(wording.FlagVirtualTarget);
        }

        if ((flags & KeyAttributes.VirtualStore) != 0)
        {
            texts.Add(wording.FlagVirtualStore);
        }

        if ((flags & KeyAttributes.VirtualSource) != 0)
        {
            texts.Add(wording.FlagVirtualSource);
        }

        return [.. texts];
    }

    private static string? Wow64TextFor(RegistryPath key, RegistryBitness bitness, Wording wording) => Wow64Keys.Classify(key) switch
    {
        Wow64Status.Redirected => bitness == RegistryBitness.Bits32 ? wording.Wow64Redirected32 : wording.Wow64Redirected64,
        Wow64Status.Shared => wording.Wow64Shared,
        Wow64Status.Wow64Node => wording.Wow64Node,
        _ => null,
    };

    private static string AccessTextFor(KeyAccess access, Wording wording) => access switch
    {
        KeyAccess.ReadWrite => wording.AccessReadWrite,
        KeyAccess.ReadOnly => wording.AccessReadOnly,
        KeyAccess.Denied => wording.AccessDenied,
        KeyAccess.Locked => wording.AccessLocked,
        _ => wording.AccessUnknown,
    };

    private static string Format(string format, object arg) => string.Format(CultureInfo.CurrentCulture, format, arg);

    // Posts the load's result, which is shown only if no newer load came first and the load wasn't
    // cancelled, and completes once the post has run.
    private Task ShowAsync(int generation, Shown shown, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Post(() =>
        {
            try
            {
                if (IsCurrent(generation) && !cancellationToken.IsCancellationRequested)
                {
                    Apply(shown);
                }

                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    // UI thread.
    private void Apply(Shown shown)
    {
        Key = shown.Key;
        Details = shown.Details;
        ClassName = shown.ClassName;
        TotalDataSize = shown.TotalDataSize;
        FlagTexts = shown.FlagTexts;
        Wow64Text = shown.Wow64Text;
        ShowSecurity = shown.ShowSecurity;
        OwnerText = shown.OwnerText;
        AccessText = shown.AccessText;
        InheritanceText = shown.InheritanceText;
        IsLocked = shown.IsLocked;
    }

    private bool IsCurrent(int generation)
    {
        lock (_gate)
        {
            return _generation == generation;
        }
    }

    // Everything one load shows.
    private sealed record Shown(
        RegistryPath Key,
        KeyDetails? Details,
        string? ClassName,
        long TotalDataSize,
        IReadOnlyList<string> FlagTexts,
        string? Wow64Text,
        bool ShowSecurity,
        string? OwnerText,
        string? AccessText,
        string? InheritanceText,
        bool IsLocked);

    // Every word a load shows, looked up on the UI thread when the load starts, so the thread pool
    // never calls the localize function.
    private sealed class Wording(Func<string, string> localize)
    {
        public string FlagVolatile { get; } = localize("Details_Flag_Volatile");

        public string FlagSymbolicLink { get; } = localize("Details_Flag_SymbolicLink");

        public string FlagSymbolicLinkUnnamed { get; } = localize("Details_Flag_SymbolicLinkUnnamed");

        public string FlagHiveRoot { get; } = localize("Details_Flag_HiveRoot");

        public string FlagVirtualizationOn { get; } = localize("Details_Flag_VirtualizationOn");

        public string FlagVirtualizationOff { get; } = localize("Details_Flag_VirtualizationOff");

        public string FlagVirtualTarget { get; } = localize("Details_Flag_VirtualTarget");

        public string FlagVirtualStore { get; } = localize("Details_Flag_VirtualStore");

        public string FlagVirtualSource { get; } = localize("Details_Flag_VirtualSource");

        public string Wow64Redirected64 { get; } = localize("Details_Wow64_Redirected64");

        public string Wow64Redirected32 { get; } = localize("Details_Wow64_Redirected32");

        public string Wow64Shared { get; } = localize("Details_Wow64_Shared");

        public string Wow64Node { get; } = localize("Details_Wow64_Node");

        public string Owner { get; } = localize("Details_Owner");

        public string AccessReadWrite { get; } = localize("Details_Access_ReadWrite");

        public string AccessReadOnly { get; } = localize("Details_Access_ReadOnly");

        public string AccessDenied { get; } = localize("Details_Access_Denied");

        public string AccessUnknown { get; } = localize("Details_Access_Unknown");

        public string AccessUnreadable { get; } = localize("Details_Access_Unreadable");

        public string AccessLocked { get; } = localize("Details_Access_Locked");

        public string InheritanceProtected { get; } = localize("Details_Inheritance_Protected");

        public string InheritanceMixed { get; } = localize("Details_Inheritance_Mixed");

        public string InheritanceInherited { get; } = localize("Details_Inheritance_Inherited");
    }
}
