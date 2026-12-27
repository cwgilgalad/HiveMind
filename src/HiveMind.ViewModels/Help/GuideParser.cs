using System.Globalization;
using System.Text;

namespace HiveMind.ViewModels.Help;

/// <summary>Splits a <see cref="GuideDocument"/>'s text into blocks, one line at a time.</summary>
internal sealed class GuideParser
{
    // Every short row is filled up to the header's width, so an unlimited width would let a small file
    // take a lot of memory.
    private const int MaxColumns = 32;

    private const int MinFence = 3;
    private const int CodeIndent = 4;

    private readonly List<string> _lines;

    // For each line, the longest closing fence at or below it, so an open fence knows at once whether it closes.
    private readonly int[] _longestCloser;

    private readonly List<GuideBlock> _blocks = [];
    private readonly SortedSet<int> _unsupported = [];
    private readonly Dictionary<string, int> _anchors = new(StringComparer.Ordinal);

    // What is open: a paragraph, or a list, or neither.
    private JoinedLines? _paragraph;
    private List<JoinedLines>? _items;
    private bool _ordered;
    private bool _blankInList;

    public GuideParser(string markdown)
    {
        _lines = SplitLines(markdown);
        _longestCloser = new int[_lines.Count + 1];
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            var line = _lines[i].AsSpan().Trim();
            var isCloser = line.Length >= MinFence && !line.ContainsAnyExcept('`');
            _longestCloser[i] = Math.Max(_longestCloser[i + 1], isCloser ? line.Length : 0);
        }
    }

    public GuideDocument Parse()
    {
        // A plain line right below a table or a list item is not a paragraph on GitHub.
        var afterTable = -1;
        for (var i = 0; i < _lines.Count; i++)
        {
            var text = _lines[i].Trim();
            if (text.Length == 0)
            {
                CloseParagraph();
                _blankInList = true;
                continue;
            }

            var indent = _lines[i].Length - _lines[i].AsSpan().TrimStart().Length;
            if (ContinueList(text, indent, i))
            {
                continue;
            }

            var belowItem = _items is not null && !_blankInList;
            CloseList();
            if (indent >= CodeIndent && _paragraph is null)
            {
                AddUnsupported(text, i);
            }
            else if (FenceLength(text) is var fence and > 0)
            {
                i = AddCode(text, fence, i);
            }
            else if (HeadingLevel(text) is var level and > 0)
            {
                AddHeading(text, level, i);
            }
            else if (TryAddTable(text, i, out var next))
            {
                afterTable = next;
                i = next - 1;
            }
            else if (IsOutsideTheSubset(text))
            {
                AddUnsupported(text, i);
            }
            else if (TryReadMarker(text, out var number, out var content) && number is null or 1)
            {
                CloseParagraph();
                _items = [];
                _ordered = number is not null;
                AddItem(content, i);
            }
            else
            {
                // GitHub keeps the first number of a list; this list always counts from 1.
                if (belowItem || i == afterTable || (_paragraph is null && number is not null))
                {
                    _unsupported.Add(i + 1);
                }

                (_paragraph ??= new()).Add(text, i + 1);
            }
        }

        CloseParagraph();
        CloseList();
        return new GuideDocument(_blocks.AsReadOnly(), [.. _unsupported]);
    }

    private static List<string> SplitLines(string markdown)
    {
        // A NUL ends the text in a WinUI control, so it becomes the replacement character, as CommonMark has it.
        var text = markdown.TrimStart('\uFEFF').Replace('\0', '\uFFFD');
        var lines = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var length = text.AsSpan(start).IndexOfAny('\r', '\n');
            if (length < 0)
            {
                break;
            }

            lines.Add(text.Substring(start, length));
            start += length + 1;
            if (text[start - 1] == '\r' && start < text.Length && text[start] == '\n')
            {
                start++;
            }
        }

        lines.Add(text[start..]);
        return lines;
    }

    // Adds a line to the open list, as its next item or as more of the last one.
    private bool ContinueList(string text, int indent, int index)
    {
        if (_items is null)
        {
            return false;
        }

        if (indent > 0)
        {
            if (_blankInList || StartsBlock(text))
            {
                _unsupported.Add(index + 1);
            }

            _items[^1].Add(text, index + 1);
            _blankInList = false;
            return true;
        }

        if (IsOutsideTheSubset(text) || !TryReadMarker(text, out var number, out var content) || (number is not null) != _ordered)
        {
            return false;
        }

        AddItem(content, index);
        return true;
    }

    private void AddItem(string content, int index)
    {
        if (StartsBlock(content))
        {
            _unsupported.Add(index + 1);
        }

        var item = new JoinedLines();
        item.Add(content, index + 1);
        _items!.Add(item);
        _blankInList = false;
    }

    private void CloseParagraph()
    {
        if (_paragraph is { } paragraph)
        {
            _paragraph = null;
            _blocks.Add(new ParagraphBlock(paragraph.Parse(_unsupported)));
        }
    }

    private void CloseList()
    {
        if (_items is { } items)
        {
            _items = null;
            _blocks.Add(new ListBlock(_ordered, Array.AsReadOnly([.. items.Select(item => item.Parse(_unsupported))])));
        }
    }

    // Shows a line as it is written, in a paragraph of its own.
    private void AddUnsupported(string text, int index)
    {
        CloseParagraph();
        _unsupported.Add(index + 1);
        _paragraph = new();
        _paragraph.Add(text, index + 1);
        CloseParagraph();
    }

    // Returns the last line it used.
    private int AddCode(string text, int fence, int index)
    {
        if (_longestCloser[index + 1] < fence)
        {
            AddUnsupported(text, index);
            return index;
        }

        CloseParagraph();
        var end = index + 1;
        while (!ClosesFence(_lines[end], fence))
        {
            end++;
        }

        _blocks.Add(new CodeBlock(string.Join('\n', _lines.GetRange(index + 1, end - index - 1))));
        return end;
    }

    private static bool ClosesFence(string line, int fence)
    {
        var text = line.AsSpan().Trim();
        return text.Length >= fence && !text.ContainsAnyExcept('`');
    }

    private void AddHeading(string text, int level, int index)
    {
        CloseParagraph();
        var heading = PlainText(text[level..].Trim(), index);
        _blocks.Add(new HeadingBlock(level, heading, UniqueAnchor(heading)));
    }

    // The anchor GitHub gives the heading: "-1", "-2" and so on after one that is taken.
    private string UniqueAnchor(string heading)
    {
        var builder = new StringBuilder(heading.Length);
        foreach (var character in heading)
        {
            if (character == ' ')
            {
                builder.Append('-');
            }
            else if (char.IsLetterOrDigit(character) || character is '-' or '_')
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        var first = builder.ToString();
        var anchor = first;
        while (_anchors.ContainsKey(anchor))
        {
            anchor = string.Create(CultureInfo.InvariantCulture, $"{first}-{++_anchors[first]}");
        }

        _anchors.Add(anchor, 0);
        return anchor;
    }

    private bool TryAddTable(string text, int index, out int next)
    {
        next = index;
        if (!text.Contains('|') || index + 1 >= _lines.Count || !IsTableRule(_lines[index + 1]))
        {
            return false;
        }

        var header = SplitRow(text);
        if (header.Count > MaxColumns || header.Count != SplitRow(_lines[index + 1].Trim()).Count)
        {
            return false;
        }

        CloseParagraph();
        var rows = new List<IReadOnlyList<string>>();
        for (next = index + 2; next < _lines.Count; next++)
        {
            var line = _lines[next].Trim();
            if (!line.Contains('|') || (line[0] != '|' && StartsBlock(line)))
            {
                break;
            }

            var cells = SplitRow(line);
            if (cells.Count != header.Count)
            {
                _unsupported.Add(next + 1);
            }

            var row = new string[header.Count];
            for (var column = 0; column < row.Length; column++)
            {
                row[column] = column < cells.Count ? PlainText(cells[column], next) : string.Empty;
            }

            rows.Add(Array.AsReadOnly(row));
        }

        _blocks.Add(new TableBlock(Array.AsReadOnly([.. header.Select(cell => PlainText(cell, index))]), rows.AsReadOnly()));
        return true;
    }

    private static bool IsTableRule(string line) =>
        line.Contains('|') && line.Contains('-') && !line.AsSpan().ContainsAnyExcept("|-: \t");

    // The cells of a row, at most one more than a table may have.
    private static List<string> SplitRow(string text)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var start = text[0] == '|' ? 1 : 0;
        for (var i = start; i < text.Length && cells.Count <= MaxColumns; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] == '|')
            {
                cell.Append('|');
                i++;
            }
            else if (text[i] == '|')
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(text[i]);
            }
        }

        // A row may leave out its last pipe.
        if (cells.Count <= MaxColumns && cell.Length > 0)
        {
            cells.Add(cell.ToString().Trim());
        }

        return cells;
    }

    private string PlainText(string text, int index) =>
        new GuideInlineParser(text, _ => _unsupported.Add(index + 1)).ParsePlainText();

    // 0 when the line opens no fence.
    private static int FenceLength(string text)
    {
        var length = text.AsSpan().IndexOfAnyExcept('`');
        length = length < 0 ? text.Length : length;
        return length >= MinFence && !text.AsSpan(length).Contains('`') ? length : 0;
    }

    // 1 to 3, or 0 when the line is no heading that the subset has.
    private static int HeadingLevel(string text)
    {
        var level = CountHashes(text);
        return level is >= 1 and <= 3 && level < text.Length && text[level] is ' ' or '\t' ? level : 0;
    }

    private static int CountHashes(string text)
    {
        var count = text.AsSpan().IndexOfAnyExcept('#');
        return count < 0 ? text.Length : count;
    }

    // Whether the text begins with something that can't be in a list item here.
    private static bool StartsBlock(string text) =>
        FenceLength(text) > 0 || HeadingLevel(text) > 0 || IsOutsideTheSubset(text) || TryReadMarker(text, out _, out _);

    // A block that Markdown has and the subset doesn't: a deep or empty heading, a quote, another list
    // mark, another fence, a rule, or what is left of a table.
    private static bool IsOutsideTheSubset(string text) =>
        text[0] is '>' or '|'
        || text.StartsWith("* ", StringComparison.Ordinal)
        || text.StartsWith("+ ", StringComparison.Ordinal)
        || text.StartsWith("~~~", StringComparison.Ordinal)
        || (CountHashes(text) is >= 1 and <= 6 and var level && (level == text.Length || (level > 3 && text[level] is ' ' or '\t')))
        || IsRule(text)
        || IsTableRule(text);

    private static bool IsRule(string text)
    {
        var mark = text[0];
        return mark is '-' or '*' or '_' or '='
            && !text.AsSpan().ContainsAnyExcept(mark, ' ', '\t')
            && text.AsSpan().Count(mark) >= 3;
    }

    // Reads "- text" or "12. text". The number is null for the first.
    private static bool TryReadMarker(string text, out int? number, out string content)
    {
        number = null;
        content = string.Empty;
        var digits = text.AsSpan().IndexOfAnyExceptInRange('0', '9');
        var mark = digits < 0 ? text.Length : digits;
        if (mark + 1 >= text.Length || text[mark] != (mark == 0 ? '-' : '.') || text[mark + 1] is not (' ' or '\t'))
        {
            return false;
        }

        if (mark > 0)
        {
            if (!int.TryParse(text.AsSpan(0, mark), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            number = value;
        }

        content = text[(mark + 1)..].Trim();
        return true;
    }

    /// <summary>The lines of a paragraph or a list item, joined with spaces, that remember where they came from.</summary>
    private sealed class JoinedLines
    {
        private readonly StringBuilder _text = new();
        private readonly List<int> _starts = [];
        private readonly List<int> _numbers = [];

        public void Add(string line, int number)
        {
            if (_text.Length > 0)
            {
                _text.Append(' ');
            }

            _starts.Add(_text.Length);
            _numbers.Add(number);
            _text.Append(line);
        }

        public IReadOnlyList<GuideInline> Parse(SortedSet<int> unsupported) =>
            new GuideInlineParser(_text.ToString(), position => unsupported.Add(LineAt(position))).Parse();

        private int LineAt(int position)
        {
            var index = _starts.BinarySearch(position);
            return _numbers[index < 0 ? ~index - 1 : index];
        }
    }
}
