using System.Globalization;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;

namespace HiveMind.ViewModels.Tree;

/// <summary>
/// One visible row of the registry tree (NAV-01): a key, with what is known about it so far. The
/// tree changes rows on the UI thread only (R72); the view binds to them.
/// </summary>
public sealed class TreeRowViewModel : ObservableObject
{
    private readonly Func<string, string> _localize;
    private bool _isExpanded;
    private bool? _hasChildren;
    private bool _isLoading;
    private KeyAccess _access;
    private KeyAttributes _flags;
    private DateTimeOffset? _lastWriteTime;
    private bool _changedExternally;

    internal TreeRowViewModel(RegistryPath path, DateTimeOffset? lastWriteTime, Func<string, string> localize)
    {
        Path = path;
        DisplayName = RegistryNames.ForDisplay(path.Leaf);
        Wow64 = Wow64Keys.Classify(path);
        _lastWriteTime = lastWriteTime;
        _localize = localize;

        // SEC-06: SAM and SECURITY show a lock from the start and are never asked anything.
        if (ProtectedHives.IsProtected(path))
        {
            _access = KeyAccess.Locked;
            _hasChildren = false;
        }
    }

    /// <summary>The key's path.</summary>
    public RegistryPath Path { get; }

    /// <summary>The key's name as shown, with any NUL drawn as U+2400.</summary>
    public string DisplayName { get; }

    /// <summary>How deep the row sits: 0 for a root key.</summary>
    public int Depth => Path.Depth;

    /// <summary>How 32-bit redirection treats the key.</summary>
    public Wow64Status Wow64 { get; }

    /// <summary>Whether the key's subkeys are listed, as rows below it.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => SetSpoken(ref _isExpanded, value);
    }

    /// <summary>Whether the key has subkeys, or <see langword="null"/> until that is known.</summary>
    public bool? HasChildren
    {
        get => _hasChildren;
        internal set => SetSpoken(ref _hasChildren, value);
    }

    /// <summary>Whether the key's subkeys are being listed.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        internal set => SetProperty(ref _isLoading, value);
    }

    /// <summary>
    /// What the user may do with the key: <see cref="KeyAccess.Denied"/> once reading it failed,
    /// <see cref="KeyAccess.Locked"/> for SAM and SECURITY.
    /// </summary>
    public KeyAccess Access
    {
        get => _access;
        internal set
        {
            if (SetSpoken(ref _access, value))
            {
                OnPropertyChanged(nameof(AccessNote));
            }
        }
    }

    /// <summary>What kind of key it is; the view draws these as badges.</summary>
    public KeyAttributes Flags
    {
        get => _flags;
        internal set => SetSpoken(ref _flags, value);
    }

    /// <summary>When the key was last written, or <see langword="null"/> when the source can't tell.</summary>
    public DateTimeOffset? LastWriteTime
    {
        get => _lastWriteTime;
        internal set => SetProperty(ref _lastWriteTime, value);
    }

    /// <summary>Whether another program changed the key since it was shown; the watcher sets it.</summary>
    public bool ChangedExternally
    {
        get => _changedExternally;
        set => SetSpoken(ref _changedExternally, value);
    }

    /// <summary>Why the row shows a lock, or <see langword="null"/> when it shows none.</summary>
    public string? AccessNote => Access switch
    {
        KeyAccess.Locked => _localize("Tree_Note_Locked"),
        KeyAccess.Denied => _localize("Tree_Note_Denied"),
        _ => null,
    };

    /// <summary>
    /// What a screen reader says for the row: its name, whether it is expanded, its level and its
    /// badges, each from the <c>.resw</c> (R149).
    /// </summary>
    public string AutomationName
    {
        get
        {
            var name = DisplayName;
            if (IsExpanded)
            {
                name = Join(name, "Tree_Row_Expanded");
            }
            else if (HasChildren != false)
            {
                name = Join(name, "Tree_Row_Collapsed");
            }

            name = JoinText(name, string.Format(CultureInfo.CurrentCulture, _localize("Tree_Row_Level"), Depth + 1));
            if ((Flags & KeyAttributes.Volatile) != 0)
            {
                name = Join(name, "Tree_Badge_Volatile");
            }

            if ((Flags & KeyAttributes.SymbolicLink) != 0)
            {
                name = Join(name, "Tree_Badge_SymbolicLink");
            }

            if ((Flags & KeyAttributes.HiveRoot) != 0)
            {
                name = Join(name, "Tree_Badge_HiveRoot");
            }

            if (Access == KeyAccess.Denied)
            {
                name = Join(name, "Tree_Badge_Denied");
            }
            else if (Access == KeyAccess.Locked)
            {
                name = Join(name, "Tree_Badge_Locked");
            }

            if (ChangedExternally)
            {
                name = Join(name, "Tree_Badge_ChangedExternally");
            }

            return name;
        }
    }

    // The tree's bookkeeping, read and written under its lock. Generation counts the expands and
    // collapses of this row, so an older one sees it has been overtaken; Cancellation stops the
    // listing in flight; Listed says the rows below are this key's current subkeys.
    internal int Generation { get; set; }

    internal CancellationTokenSource? Cancellation { get; set; }

    internal bool Listed { get; set; }

    // UI thread only: the view has shown the row, so its details have been asked for once.
    internal bool Queried { get; set; }

    private string Join(string name, string key) => JoinText(name, _localize(key));

    private string JoinText(string name, string part) =>
        string.Format(CultureInfo.CurrentCulture, _localize("Tree_Row_Join"), name, part);

    // Sets a property the screen-reader name is built from, and says that name changed too.
    private bool SetSpoken<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        OnPropertyChanged(nameof(AutomationName));
        return true;
    }
}
