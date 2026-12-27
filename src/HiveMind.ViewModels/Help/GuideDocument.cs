namespace HiveMind.ViewModels.Help;

/// <summary>
/// The user guide, or another short Markdown file of HiveMind's own folder, parsed into blocks the
/// Help page can draw (R114). It understands a fixed subset: headings of level 1 to 3, paragraphs,
/// lists of one level, pipe tables, fenced code, inline code, bold and links. The file counts as
/// untrusted: parsing never throws, takes time in proportion to the length, and only an absolute
/// <c>https</c> address becomes a link's target.
/// </summary>
public sealed class GuideDocument
{
    /// <summary>The largest file the Help page reads, in bytes.</summary>
    public const int MaxBytes = 1_048_576;

    internal GuideDocument(IReadOnlyList<GuideBlock> blocks, IReadOnlyList<int> unsupportedLines)
    {
        Blocks = blocks;
        UnsupportedLines = unsupportedLines;
    }

    /// <summary>The blocks, top to bottom.</summary>
    public IReadOnlyList<GuideBlock> Blocks { get; }

    /// <summary>
    /// The lines, counted from 1, that hold something outside the subset, such as HTML, an image or a
    /// link that leads nowhere. Their text still shows. A test keeps the user guide free of them.
    /// </summary>
    public IReadOnlyList<int> UnsupportedLines { get; }

    /// <summary>Parses a file's text. It never throws, whatever the text holds.</summary>
    /// <param name="markdown">The text, with any line ends.</param>
    public static GuideDocument Parse(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return new GuideParser(markdown).Parse();
    }
}
