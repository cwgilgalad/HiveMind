using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.ViewModels.Services;
using HiveMind.ViewModels.Shell;

namespace HiveMind.ViewModels.Help;

/// <summary>
/// The Help page: a Markdown file of HiveMind's own folder, and what its links do. Every member runs
/// on the UI thread; reading and parsing don't (R72).
/// </summary>
public sealed class HelpViewModel : ObservableObject
{
    private readonly bool _isElevated;
    private readonly IClipboard _clipboard;
    private readonly Func<string, string> _localize;

    private int _load;
    private GuideDocument? _guide;
    private string? _loadError;
    private string? _copyableAddress;

    /// <summary>Creates an empty page.</summary>
    /// <param name="host">Says whether this session is elevated, where no browser may start.</param>
    /// <param name="clipboard">Where <see cref="CopyAddress"/> puts an address.</param>
    /// <param name="localize">Maps a <c>.resw</c> key to its text (R122).</param>
    public HelpViewModel(HostInfo host, IClipboard clipboard, Func<string, string> localize)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(localize);
        _isElevated = host.IsElevated;
        _clipboard = clipboard;
        _localize = localize;
    }

    /// <summary>Raised with the <c>https</c> address of a link to open in the browser.</summary>
    public event EventHandler<Uri>? LaunchRequested;

    /// <summary>Raised with the <see cref="HeadingBlock.Anchor"/> of the heading to bring into view.</summary>
    public event EventHandler<string>? AnchorRequested;

    /// <summary>The file that shows, or <see langword="null"/> before the first load ends and when it failed.</summary>
    public GuideDocument? Guide
    {
        get => _guide;
        private set => SetProperty(ref _guide, value);
    }

    /// <summary>Why the file can't be shown and what the user can do, or <see langword="null"/>.</summary>
    public string? LoadError
    {
        get => _loadError;
        private set => SetProperty(ref _loadError, value);
    }

    /// <summary>An address to show with a Copy button, because HiveMind didn't open it, or <see langword="null"/>.</summary>
    public string? CopyableAddress
    {
        get => _copyableAddress;
        private set => SetProperty(ref _copyableAddress, value);
    }

    /// <summary>Reads a file and shows it, or says why it can't. A later load wins, whichever ends first.</summary>
    /// <param name="guidePath">The full path of a Markdown file.</param>
    public async Task LoadAsync(string guidePath)
    {
        ArgumentNullException.ThrowIfNull(guidePath);
        CopyableAddress = null;
        var load = ++_load;
        var (guide, errorKey) = await Task.Run(() => Read(guidePath));
        if (load == _load)
        {
            LoadError = errorKey is null ? null : _localize(errorKey);
            Guide = guide;
        }
    }

    /// <summary>
    /// Goes to a link's heading, or asks for its address to be opened. In an elevated session the
    /// browser would start elevated too, so there the address only shows (R114). A link that leads
    /// nowhere does nothing.
    /// </summary>
    /// <param name="link">The link the user clicked.</param>
    public void FollowLink(LinkRun link)
    {
        ArgumentNullException.ThrowIfNull(link);
        CopyableAddress = null;
        if (link.Anchor is { } anchor)
        {
            AnchorRequested?.Invoke(this, anchor);
        }
        else if (link.Target is { IsAbsoluteUri: true } target && target.Scheme == Uri.UriSchemeHttps)
        {
            if (_isElevated)
            {
                ShowAddress(target);
            }
            else
            {
                LaunchRequested?.Invoke(this, target);
            }
        }
    }

    /// <summary>Shows an address with a Copy button, because Windows couldn't open it.</summary>
    /// <param name="address">The address.</param>
    public void ShowAddress(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        CopyableAddress = address.AbsoluteUri;
    }

    /// <summary>Puts <see cref="CopyableAddress"/> on the clipboard, if there is one.</summary>
    public void CopyAddress()
    {
        if (CopyableAddress is { } address)
        {
            _clipboard.SetText(address);
        }
    }

    private static (GuideDocument? Guide, string? ErrorKey) Read(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

            // One byte more than allowed tells a file that is too large, without trusting the length it says it has.
            var bytes = new byte[GuideDocument.MaxBytes + 1];
            var count = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            return count > GuideDocument.MaxBytes
                ? (null, "Help_TooLarge")
                : (GuideDocument.Parse(Encoding.UTF8.GetString(bytes, 0, count)), null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return (null, "Help_Missing");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, "Help_Unreadable");
        }
    }
}
