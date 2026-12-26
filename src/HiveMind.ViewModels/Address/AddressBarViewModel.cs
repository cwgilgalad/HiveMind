using CommunityToolkit.Mvvm.ComponentModel;
using HiveMind.Core.Registry;
using HiveMind.ViewModels.Services;

namespace HiveMind.ViewModels.Address;

/// <summary>One level of the breadcrumb address bar (NAV-03).</summary>
/// <param name="Text">The level's name as shown: a root's name in the display form, or a key's name with NULs drawn as U+2400.</param>
/// <param name="Path">The key this level stands for.</param>
public sealed record BreadcrumbSegment(string Text, RegistryPath Path);

/// <summary>A registry path found on the clipboard, which the address bar offers to go to (NAV-04).</summary>
/// <param name="Text">The key's path as the chip shows it, in the display form.</param>
/// <param name="Target">The key, and the value if the text named one.</param>
public sealed record ClipboardChip(string Text, PathParseResult Target);

/// <summary>
/// The address bar (NAV-03, NAV-04): the current path as text and as breadcrumbs, a drop-down of
/// each level's siblings, autocomplete, the paths the user went to, and a chip for a path on the
/// clipboard. Every text it holds is a path or a key name, so it needs no <c>.resw</c> strings.
/// </summary>
/// <remarks>
/// Call every member on the UI thread. Suggestions and siblings are read from the source on the
/// thread pool (R72), and SAM and SECURITY are never listed (SEC-06).
/// </remarks>
public sealed class AddressBarViewModel : ObservableObject
{
    /// <summary>The most suggestions <see cref="GetSuggestionsAsync"/> returns.</summary>
    public const int MaxSuggestions = 50;

    /// <summary>The most paths <see cref="PathHistory"/> keeps (R143).</summary>
    public const int MaxPathHistory = 50;

    /// <summary>The longest clipboard text <see cref="CheckClipboardAsync"/> reads, in UTF-16 code units: 64 KiB of characters.</summary>
    public const int MaxClipboardChars = 64 * 1024;

    private const char Separator = '\\';

    private readonly IRegistrySource _source;
    private readonly string _currentUserSid;
    private PathFormat _displayFormat = PathFormat.Abbreviated;
    private RegistryPath? _shown;
    private string _text = string.Empty;
    private IReadOnlyList<BreadcrumbSegment> _segments = [];
    private IReadOnlyList<string> _pathHistory = [];
    private ClipboardChip? _chip;

    /// <summary>Creates an empty address bar, as for This PC.</summary>
    /// <param name="source">Where suggestions and siblings are read from.</param>
    /// <param name="currentUserSid">
    /// The current user's SID, so a native path below <c>\REGISTRY\USER\</c> and this SID reads as HKCU.
    /// </param>
    public AddressBarViewModel(IRegistrySource source, string currentUserSid)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(currentUserSid);
        _source = source;
        _currentUserSid = currentUserSid;
    }

    /// <summary>
    /// The form paths are shown in: <see cref="PathFormat.Abbreviated"/> (the default, as the
    /// <c>UseAbbreviations</c> setting is) or <see cref="PathFormat.Full"/>. Changing it shows the
    /// current path again in the new form; the path history keeps the form each entry was written in.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is another form.</exception>
    public PathFormat DisplayFormat
    {
        get => _displayFormat;
        set
        {
            if (value is not (PathFormat.Abbreviated or PathFormat.Full))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "The address bar shows paths abbreviated or in full.");
            }

            if (SetProperty(ref _displayFormat, value))
            {
                Show(_shown);
            }
        }
    }

    /// <summary>The text in the address box: the current path, or what the user is typing.</summary>
    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value ?? string.Empty);
    }

    /// <summary>The breadcrumbs, one per level from the root; empty for This PC.</summary>
    public IReadOnlyList<BreadcrumbSegment> Segments
    {
        get => _segments;
        private set => SetProperty(ref _segments, value);
    }

    /// <summary>
    /// The paths the user went to, most recent first, at most <see cref="MaxPathHistory"/>, each once
    /// (R143). The shell saves it with the session.
    /// </summary>
    public IReadOnlyList<string> PathHistory
    {
        get => _pathHistory;
        private set => SetProperty(ref _pathHistory, value);
    }

    /// <summary>The registry path found on the clipboard, or <see langword="null"/> when there is none.</summary>
    public ClipboardChip? Chip
    {
        get => _chip;
        private set => SetProperty(ref _chip, value);
    }

    /// <summary>
    /// Shows <paramref name="path"/> in <see cref="Text"/> and <see cref="Segments"/>, in
    /// <see cref="DisplayFormat"/>; <see langword="null"/> (This PC) empties both.
    /// </summary>
    /// <param name="path">The key the tab shows, or <see langword="null"/> for This PC.</param>
    public void Show(RegistryPath? path)
    {
        _shown = path;
        Text = path is null ? string.Empty : FormatForDisplay(path);
        Segments = path is null ? [] : BuildSegments(path);
    }

    /// <summary>
    /// <paramref name="path"/> as the address bar shows it: in <see cref="DisplayFormat"/>, with each
    /// NUL drawn as U+2400 (R133).
    /// </summary>
    /// <param name="path">The key path to write.</param>
    /// <returns>The path as shown.</returns>
    public string FormatForDisplay(RegistryPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return RegistryNames.ForDisplay(PathFormatter.Format(path, _displayFormat, _currentUserSid));
    }

    /// <summary>
    /// Completes what the user typed. With no backslash, it offers the roots whose full or short name
    /// starts with the text, ignoring case, by full name. Otherwise it lists the subkeys of the key
    /// before the last backslash whose names, NULs drawn as U+2400, start with the text after it,
    /// ignoring case, and offers the typed text up to that backslash followed by each name.
    /// </summary>
    /// <param name="text">What the user typed.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="cancellationToken">Stops the listing, as when the user types on.</param>
    /// <returns>
    /// At most <see cref="MaxSuggestions"/> suggestions, sorted ignoring case; none when the text is
    /// not a path, the key can't be read, or it is in SAM or SECURITY.
    /// </returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<IReadOnlyList<string>> GetSuggestionsAsync(
        string text, RegistryBitness bitness, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var slash = text.LastIndexOf(Separator);
        if (slash < 0)
        {
            // The roots are the source's fixed list: reading it does not touch the registry.
            return
            [
                .. _source.Roots
                    .Where(root => RegistryNames.RootFullName(root).StartsWith(text, StringComparison.OrdinalIgnoreCase)
                        || RegistryNames.RootShortName(root).StartsWith(text, StringComparison.OrdinalIgnoreCase))
                    .Select(RegistryNames.RootFullName)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Take(MaxSuggestions),
            ];
        }

        var typed = text[..(slash + 1)];
        var prefix = text[(slash + 1)..];
        if (PathParser.ParseSaved(text[..slash], _currentUserSid) is not { ValueName: null } parent
            || ProtectedHives.IsProtected(parent.Key))
        {
            return [];
        }

        return await Task.Run(
            () => (IReadOnlyList<string>)
            [
                .. ListNames(parent.Key, bitness, cancellationToken)
                    .Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Take(MaxSuggestions)
                    .Select(name => typed + name),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Lists the keys beside a breadcrumb, for its drop-down: the subkeys of its parent, or the roots
    /// for a root, named as the breadcrumbs name them.
    /// </summary>
    /// <param name="segment">The breadcrumb.</param>
    /// <param name="bitness">Which registry view to read.</param>
    /// <param name="cancellationToken">Stops the listing, as when the drop-down closes.</param>
    /// <returns>The names, sorted ignoring case; none when the parent can't be read or is in SAM or SECURITY.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async Task<IReadOnlyList<string>> GetSiblingsAsync(
        BreadcrumbSegment segment, RegistryBitness bitness, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(segment);
        cancellationToken.ThrowIfCancellationRequested();
        if (segment.Path.Parent is not { } parent)
        {
            return [.. _source.Roots.Select(RootName).Order(StringComparer.OrdinalIgnoreCase)];
        }

        if (ProtectedHives.IsProtected(parent))
        {
            return [];
        }

        return await Task.Run(
            () => ListNames(parent, bitness, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts <paramref name="path"/>, in <see cref="DisplayFormat"/>, first in <see cref="PathHistory"/>.
    /// An entry that names the same key, in any letter case or form, is dropped, so the key moves to
    /// the front; past <see cref="MaxPathHistory"/>, the oldest goes.
    /// </summary>
    /// <param name="path">The key the user went to.</param>
    public void Remember(RegistryPath path)
    {
        var entry = FormatForDisplay(path);
        PathHistory =
        [
            entry,
            .. _pathHistory
                .Where(old => !string.Equals(old, entry, StringComparison.OrdinalIgnoreCase)
                    && PathParser.ParseSaved(old, _currentUserSid)?.Key != path)
                .Take(MaxPathHistory - 1),
        ];
    }

    /// <summary>
    /// Replaces <see cref="PathHistory"/> with saved paths, most recent first, as the session kept them
    /// (R143). It keeps, in order, the first <see cref="MaxPathHistory"/> that are registry paths and
    /// name different keys; the rest are dropped.
    /// </summary>
    /// <param name="paths">The saved paths.</param>
    public void RestorePathHistory(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var seen = new HashSet<RegistryPath>();
        var kept = new List<string>(MaxPathHistory);
        foreach (var path in paths)
        {
            if (kept.Count == MaxPathHistory)
            {
                break;
            }

            if (path is not null && PathParser.ParseSaved(path, _currentUserSid) is { } parsed && seen.Add(parsed.Key))
            {
                kept.Add(path);
            }
        }

        PathHistory = kept.AsReadOnly();
    }

    /// <summary>
    /// Reads the clipboard's text and sets <see cref="Chip"/> when it is a registry path in any form
    /// <see cref="PathParser"/> knows. No text, more than <see cref="MaxClipboardChars"/> characters, or
    /// text that is not a path clears the chip. The shell decides whether the chip is shown.
    /// </summary>
    /// <param name="clipboard">The clipboard to read.</param>
    /// <returns>A task that completes when <see cref="Chip"/> is set.</returns>
    public async Task CheckClipboardAsync(IClipboard clipboard)
    {
        ArgumentNullException.ThrowIfNull(clipboard);

        // The chip is set where the clipboard was read: on the UI thread.
        var text = await clipboard.GetTextAsync().ConfigureAwait(true);
        Chip = string.IsNullOrEmpty(text) || text.Length > MaxClipboardChars
            || PathParser.Parse(text, _currentUserSid) is not { } parsed
            ? null
            : new ClipboardChip(FormatForDisplay(parsed.Key), parsed);
    }

    // Thread pool. The names of the key's subkeys as shown, NULs drawn as U+2400 (R133), sorted
    // ignoring case; none when the key can't be read.
    private List<string> ListNames(RegistryPath key, RegistryBitness bitness, CancellationToken cancellationToken)
    {
        try
        {
            var names = _source.EnumerateSubKeys(key, bitness, cancellationToken)
                .Select(entry => RegistryNames.ForDisplay(entry.Name))
                .ToList();
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
        catch (RegistrySourceException)
        {
            return [];
        }
    }

    private string RootName(RootKey root) =>
        _displayFormat == PathFormat.Full ? RegistryNames.RootFullName(root) : RegistryNames.RootShortName(root);

    private BreadcrumbSegment[] BuildSegments(RegistryPath path)
    {
        var segments = new BreadcrumbSegment[path.Depth + 1];
        var level = RegistryPath.ForRoot(path.Root);
        segments[0] = new BreadcrumbSegment(RootName(path.Root), level);
        for (var i = 0; i < path.Depth; i++)
        {
            level = level.Child(path.Segments[i]);
            segments[i + 1] = new BreadcrumbSegment(RegistryNames.ForDisplay(path.Segments[i]), level);
        }

        return segments;
    }
}
