using System.Text;

namespace HiveMind.Core.Registry;

/// <summary>
/// Recognises a registry key path in pasted text (NAV-04): abbreviated and full root names, regedit's
/// address bar, PowerShell drives and provider paths, native paths, <c>.reg</c> headers, and
/// <c>reg.exe</c> and PowerShell command lines.
/// </summary>
public static class PathParser
{
    // Longer text is refused before it is trimmed or scanned.
    private const int MaxTextLength = 65_536;

    private const string RegeditPrefix = "Computer\\";
    private const string ProviderPrefix = "Registry::";
    private const string QualifiedProviderPrefix = "Microsoft.PowerShell.Core\\Registry::";
    private const string PowerShellDefaultValueName = "(default)";

    private static readonly RootKey[] _roots = Enum.GetValues<RootKey>();

    /// <summary>
    /// Finds the registry key, and the value if one is named, in <paramref name="text"/>. Whitespace
    /// and one pair of surrounding quotes are ignored, and runs of backslashes count as one separator.
    /// Key names are otherwise kept exactly: <c>/</c> and <c>..</c> are ordinary characters.
    /// </summary>
    /// <param name="text">The text to read, such as the clipboard's contents.</param>
    /// <param name="currentUserSid">
    /// The current user's SID. A native path below <c>\REGISTRY\USER\</c> and this SID maps to HKCU;
    /// without it, every native user path maps to HKU.
    /// </param>
    /// <returns>
    /// The key, value and syntax found, or <see langword="null"/> when the text is not a registry path,
    /// a key name is longer than 255 characters, or the text is longer than 65,536 characters.
    /// </returns>
    public static PathParseResult? Parse(string text, string? currentUserSid = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length > MaxTextLength)
        {
            return null;
        }

        var trimmed = text.Trim();
        var command = FirstToken(trimmed);
        if (command.Equals("reg", StringComparison.OrdinalIgnoreCase)
            || command.Equals("reg.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ParseRegExeLine(trimmed, currentUserSid);
        }

        if (IsVerbNoun(command))
        {
            return ParsePowerShellLine(trimmed, currentUserSid);
        }

        return ParsePath(StripQuotes(trimmed), currentUserSid);
    }

    /// <summary>
    /// Finds the registry key in a path that was saved or listed, not typed: like <see cref="Parse"/>,
    /// but white space at the end belongs to the last key's name. The registry allows such a name,
    /// beside one without the white space.
    /// </summary>
    /// <param name="text">The saved path.</param>
    /// <param name="currentUserSid">The current user's SID, as for <see cref="Parse"/>.</param>
    /// <returns>What was found, or <see langword="null"/> when the text is not a registry path.</returns>
    public static PathParseResult? ParseSaved(string text, string? currentUserSid = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        // The separator keeps the white space from being trimmed. Text it spoils, such as a quoted
        // path in a file edited by hand, is read as typed.
        return Parse(text + '\\', currentUserSid) ?? Parse(text, currentUserSid);
    }

    // reg <operation> <key> [/v <name> | /ve] ...
    private static PathParseResult? ParseRegExeLine(string line, string? currentUserSid)
    {
        var tokens = Tokenize(line, singleQuotes: false);
        if (tokens.Count < 3 || ParsePath(tokens[2], currentUserSid) is not { } key)
        {
            return null;
        }

        string? valueName = null;
        for (var i = 3; i < tokens.Count; i++)
        {
            if (tokens[i].Equals("/ve", StringComparison.OrdinalIgnoreCase))
            {
                valueName = string.Empty;
                break;
            }

            if (tokens[i].Equals("/v", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count)
            {
                valueName = tokens[i + 1];
                break;
            }
        }

        return key with { ValueName = valueName, Syntax = PathSyntax.RegExeCommand };
    }

    // Verb-Noun [-Path | -LiteralPath] <key> [-Name <value>] ... The key may also be the first
    // positional argument. -Name names a value only for the *-ItemProperty cmdlets. Elsewhere, as in
    // New-Item, it names a key to create, and the result is the existing key it goes under.
    private static PathParseResult? ParsePowerShellLine(string line, string? currentUserSid)
    {
        var tokens = Tokenize(line, singleQuotes: true);
        string? pathToken = null;
        string? name = null;
        for (var i = 1; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Equals("-Path", StringComparison.OrdinalIgnoreCase)
                || tokens[i].Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase))
            {
                pathToken ??= tokens[i + 1];
            }
            else if (tokens[i].Equals("-Name", StringComparison.OrdinalIgnoreCase))
            {
                name ??= tokens[i + 1];
            }
        }

        if (pathToken is null && tokens.Count > 1 && !tokens[1].StartsWith('-'))
        {
            pathToken = tokens[1];
        }

        if (pathToken is null || ParsePath(pathToken, currentUserSid) is not { } key)
        {
            return null;
        }

        var noun = tokens[0][(tokens[0].IndexOf('-', StringComparison.Ordinal) + 1)..];
        if (!noun.StartsWith("ItemProperty", StringComparison.OrdinalIgnoreCase))
        {
            name = null;
        }

        // The registry provider names the default value "(default)".
        if (name is not null && name.Equals(PowerShellDefaultValueName, StringComparison.OrdinalIgnoreCase))
        {
            name = string.Empty;
        }

        return key with { ValueName = name, Syntax = PathSyntax.PowerShellCommand };
    }

    private static PathParseResult? ParsePath(string text, string? currentUserSid)
    {
        if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
        {
            var header = text[1..^1];
            return ParseRooted(header.StartsWith('-') ? header[1..] : header, PathSyntax.RegHeader);
        }

        if (text.StartsWith('\\'))
        {
            return ParseNative(text, currentUserSid);
        }

        if (text.StartsWith(QualifiedProviderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ParseRooted(text[QualifiedProviderPrefix.Length..], PathSyntax.PowerShellProvider);
        }

        if (text.StartsWith(ProviderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ParseRooted(text[ProviderPrefix.Length..], PathSyntax.PowerShellProvider);
        }

        if (text.StartsWith(RegeditPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ParseRooted(text[RegeditPrefix.Length..], PathSyntax.RegeditAddress);
        }

        return ParseRooted(text, prefixSyntax: null) ?? ParseTranslatedRegeditAddress(text);
    }

    // Regedit's address bar calls its root "Computer" only in English: other languages put their own
    // word there ("Ordinateur"), as older Windows did ("My Computer"), and regedit's favorites keep
    // that text. So one leading name, never a drive such as C:, before a full root name is read as
    // regedit's root.
    private static PathParseResult? ParseTranslatedRegeditAddress(string text)
    {
        var separator = text.IndexOf('\\', StringComparison.Ordinal);
        if (separator <= 0 || text.AsSpan(0, separator).Contains(':'))
        {
            return null;
        }

        var rest = text[(separator + 1)..].TrimStart('\\');
        return rest.StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase)
            ? ParseRooted(rest, PathSyntax.RegeditAddress)
            : null;
    }

    // A root name and the key names below it. A drive (HKLM:) stands only on its own, never after a
    // prefix such as Registry::.
    private static PathParseResult? ParseRooted(string text, PathSyntax? prefixSyntax)
    {
        var segments = text.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || !TryParseRoot(segments[0], out var root, out var rootSyntax))
        {
            return null;
        }

        if (prefixSyntax is not null && rootSyntax == PathSyntax.PowerShellDrive)
        {
            return null;
        }

        return Build(root, segments[1..], prefixSyntax ?? rootSyntax);
    }

    // \REGISTRY\MACHINE\... is HKLM; \REGISTRY\USER\<current user's SID>\... is HKCU; any other
    // \REGISTRY\USER\... is HKU.
    private static PathParseResult? ParseNative(string text, string? currentUserSid)
    {
        var segments = text.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2 || !segments[0].Equals("REGISTRY", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (segments[1].Equals("MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return Build(RootKey.LocalMachine, segments[2..], PathSyntax.Native);
        }

        if (!segments[1].Equals("USER", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(currentUserSid)
            && segments.Length > 2
            && segments[2].Equals(currentUserSid, StringComparison.OrdinalIgnoreCase))
        {
            return Build(RootKey.CurrentUser, segments[3..], PathSyntax.Native);
        }

        return Build(RootKey.Users, segments[2..], PathSyntax.Native);
    }

    // A full root name (HKEY_LOCAL_MACHINE), a short one (HKLM), or a short one with a colon, which is
    // a PowerShell drive (HKLM:). Any case.
    private static bool TryParseRoot(string token, out RootKey root, out PathSyntax syntax)
    {
        var isDrive = token.EndsWith(':');
        var name = isDrive ? token[..^1] : token;
        foreach (var candidate in _roots)
        {
            root = candidate;
            if (name.Equals(RegistryNames.RootShortName(candidate), StringComparison.OrdinalIgnoreCase))
            {
                syntax = isDrive ? PathSyntax.PowerShellDrive : PathSyntax.Abbreviated;
                return true;
            }

            if (!isDrive && name.Equals(RegistryNames.RootFullName(candidate), StringComparison.OrdinalIgnoreCase))
            {
                syntax = PathSyntax.Full;
                return true;
            }
        }

        root = default;
        syntax = default;
        return false;
    }

    private static PathParseResult? Build(RootKey root, string[] names, PathSyntax syntax)
    {
        foreach (var name in names)
        {
            if (!RegistryNames.IsValidKeyName(name, out _))
            {
                return null;
            }
        }

        return new PathParseResult(RegistryPath.Create(root, names), ValueName: null, syntax);
    }

    // One pair of surrounding double or single quotes, as a shell or PowerShell line would quote a path.
    private static string StripQuotes(string text) =>
        text.Length >= 2 && (text[0] == '"' || text[0] == '\'') && text[^1] == text[0] ? text[1..^1] : text;

    private static ReadOnlySpan<char> FirstToken(string text)
    {
        var end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }

        return text.AsSpan(0, end);
    }

    // A PowerShell cmdlet name: letters, one hyphen, then letters or digits, as in Get-ItemProperty.
    private static bool IsVerbNoun(ReadOnlySpan<char> token)
    {
        var dash = token.IndexOf('-');
        if (dash <= 0 || dash == token.Length - 1)
        {
            return false;
        }

        foreach (var c in token[..dash])
        {
            if (!char.IsAsciiLetter(c))
            {
                return false;
            }
        }

        foreach (var c in token[(dash + 1)..])
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    // Splits a command line on whitespace. Double quotes, and single quotes when singleQuotes is set
    // (PowerShell), group text into one token and are removed.
    private static List<string> Tokenize(string line, bool singleQuotes)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        var inToken = false;
        char? quote = null;
        foreach (var c in line)
        {
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"' || (singleQuotes && c == '\''))
            {
                quote = c;
                inToken = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inToken)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                    inToken = false;
                }
            }
            else
            {
                current.Append(c);
                inToken = true;
            }
        }

        if (inToken)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }
}
