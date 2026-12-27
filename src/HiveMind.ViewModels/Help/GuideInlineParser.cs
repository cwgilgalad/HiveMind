using System.Buffers;
using System.Text;

namespace HiveMind.ViewModels.Help;

/// <summary>
/// Finds the code, the bold text and the links in one paragraph, list item, heading or table cell.
/// It goes over the text once: whatever would have to look ahead uses a position that only moves
/// forward, so a file full of opening marks takes no longer than any other.
/// </summary>
internal sealed class GuideInlineParser
{
    private const string BoldMark = "**";

    private static readonly SearchValues<char> _marks = SearchValues.Create("`*[]<");

    // What ends a link's address. Only the first of them ends one that the subset has.
    private static readonly SearchValues<char> _addressEnds = SearchValues.Create(")(<> \t");

    private readonly string _text;
    private readonly Action<int> _reportUnsupported;
    private readonly Dictionary<int, Queue<int>> _backticks = [];
    private readonly int _lastTagEnd;

    private readonly List<Token> _tokens = [];
    private readonly StringBuilder _pending = new();

    // The token of the last '[' that no ']' has followed yet, or -1.
    private int _bracket = -1;

    /// <summary>Creates a parser for one text.</summary>
    /// <param name="text">The text, on one line.</param>
    /// <param name="reportUnsupported">Called with the position of each thing outside the subset.</param>
    public GuideInlineParser(string text, Action<int> reportUnsupported)
    {
        _text = text;
        _reportUnsupported = reportUnsupported;
        _lastTagEnd = text.LastIndexOf('>');
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '`')
            {
                var length = RunLength(i);
                if (!_backticks.TryGetValue(length, out var starts))
                {
                    _backticks.Add(length, starts = new());
                }

                starts.Enqueue(i);
                i += length;
            }
        }
    }

    private enum TokenKind
    {
        Text,
        Code,
        Bold,
        Link,
    }

    /// <summary>The text with its styles and links.</summary>
    public IReadOnlyList<GuideInline> Parse()
    {
        ReadTokens(withLinks: true);
        return ToInlines(0).AsReadOnly();
    }

    /// <summary>The text without its marks. A link stays as it is written and is reported.</summary>
    public string ParsePlainText()
    {
        ReadTokens(withLinks: false);
        return ToPlainText(0);
    }

    private void ReadTokens(bool withLinks)
    {
        var position = 0;
        while (position < _text.Length)
        {
            var length = _text.AsSpan(position).IndexOfAny(_marks);
            if (length != 0)
            {
                length = length < 0 ? _text.Length - position : length;
                _pending.Append(_text, position, length);
                position += length;
                continue;
            }

            position = _text[position] switch
            {
                '`' => ReadBackticks(position),
                '*' => ReadStars(position),
                '[' => ReadOpenBracket(position),
                ']' => ReadCloseBracket(position, withLinks),
                _ => ReadLessThan(position),
            };
        }

        FlushText();
    }

    private int ReadBackticks(int position)
    {
        var length = RunLength(position);
        var starts = _backticks[length];
        while (starts.TryPeek(out var start) && start <= position)
        {
            starts.Dequeue();
        }

        if (!starts.TryDequeue(out var end))
        {
            return AppendText(position, length);
        }

        var code = _text[(position + length)..end];

        // One space at each end only keeps a backtick in the code away from the mark.
        if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.AsSpan().ContainsAnyExcept(' '))
        {
            code = code[1..^1];
        }

        AddToken(new(TokenKind.Code, code, position, Link: null));
        return end + length;
    }

    private int ReadStars(int position)
    {
        var length = RunLength(position);
        if (length != BoldMark.Length)
        {
            return AppendText(position, length);
        }

        AddToken(new(TokenKind.Bold, BoldMark, position, Link: null));
        return position + length;
    }

    private int ReadOpenBracket(int position)
    {
        AddToken(new(TokenKind.Text, "[", position, Link: null));
        _bracket = _tokens.Count - 1;
        return position + 1;
    }

    private int ReadCloseBracket(int position, bool withLinks)
    {
        var bracket = _bracket;
        _bracket = -1;
        if (bracket < 0 || position + 1 >= _text.Length || _text[position + 1] != '(')
        {
            return AppendText(position, 1);
        }

        var open = _tokens[bracket].Position;
        var isImage = open > 0 && _text[open - 1] == '!';
        var start = position + 2;
        var length = _text.AsSpan(start).IndexOfAny(_addressEnds);
        if (withLinks && !isImage && length >= 0 && _text[start + length] == ')')
        {
            FlushText();
            var label = ToPlainText(bracket + 1);
            if (label.Length > 0)
            {
                _tokens.RemoveRange(bracket, _tokens.Count - bracket);
                AddToken(new(TokenKind.Link, label, open, ToLink(label, _text.Substring(start, length), open)));
                return start + length + 1;
            }
        }

        _reportUnsupported(open);
        return AppendText(position, 1);
    }

    private LinkRun ToLink(string label, string address, int position)
    {
        if (address.Length > 1 && address[0] == '#')
        {
            return new LinkRun(label, Target: null, address[1..]);
        }

        if (Uri.TryCreate(address, UriKind.Absolute, out var target) && target.Scheme == Uri.UriSchemeHttps)
        {
            return new LinkRun(label, target, Anchor: null);
        }

        _reportUnsupported(position);
        return new LinkRun(label, Target: null, Anchor: null);
    }

    // HTML stays text. It is reported when it looks like a tag, a comment or an address in brackets.
    private int ReadLessThan(int position)
    {
        if (position + 1 < _text.Length
            && (char.IsAsciiLetter(_text[position + 1]) || _text[position + 1] is '/' or '!' or '?')
            && _lastTagEnd > position)
        {
            _reportUnsupported(position);
        }

        return AppendText(position, 1);
    }

    private int RunLength(int position)
    {
        var length = _text.AsSpan(position).IndexOfAnyExcept(_text[position]);
        return length < 0 ? _text.Length - position : length;
    }

    private int AppendText(int position, int length)
    {
        _pending.Append(_text, position, length);
        return position + length;
    }

    private void AddToken(Token token)
    {
        FlushText();
        _tokens.Add(token);
    }

    private void FlushText()
    {
        if (_pending.Length > 0)
        {
            _tokens.Add(new(TokenKind.Text, _pending.ToString(), Position: -1, Link: null));
            _pending.Clear();
        }
    }

    private string ToPlainText(int first) => string.Concat(ToInlines(first).OfType<TextRun>().Select(run => run.Text));

    // The tokens from the first one on, with neighbours of one style joined.
    private List<GuideInline> ToInlines(int first)
    {
        var pairs = PairBoldMarks(first);
        var inlines = new List<GuideInline>();
        var run = new StringBuilder();
        var bold = false;
        for (var i = first; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            if (token.Kind == TokenKind.Text || (token.Kind == TokenKind.Bold && !pairs.Contains(i)))
            {
                run.Append(token.Text);
                continue;
            }

            if (run.Length > 0)
            {
                inlines.Add(new TextRun(run.ToString(), bold, Code: false));
                run.Clear();
            }

            if (token.Kind == TokenKind.Bold)
            {
                bold = !bold;
            }
            else
            {
                inlines.Add(token.Link is { } link ? link : new TextRun(token.Text, bold, Code: true));
            }
        }

        if (run.Length > 0)
        {
            inlines.Add(new TextRun(run.ToString(), bold, Code: false));
        }

        return inlines;
    }

    // The bold marks that open or close bold text: an opening one has text right after it, a closing
    // one right before it. The others are text.
    private HashSet<int> PairBoldMarks(int first)
    {
        var pairs = new HashSet<int>();
        var open = -1;
        for (var i = first; i < _tokens.Count; i++)
        {
            if (_tokens[i].Kind != TokenKind.Bold)
            {
                continue;
            }

            var before = _tokens[i].Position - 1;
            var after = _tokens[i].Position + BoldMark.Length;
            if (open >= 0 && before >= 0 && !char.IsWhiteSpace(_text[before]))
            {
                pairs.Add(open);
                pairs.Add(i);
                open = -1;
            }
            else if (after < _text.Length && !char.IsWhiteSpace(_text[after]))
            {
                open = i;
            }
        }

        return pairs;
    }

    private readonly record struct Token(TokenKind Kind, string Text, int Position, LinkRun? Link);
}
