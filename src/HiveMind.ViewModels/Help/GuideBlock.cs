namespace HiveMind.ViewModels.Help;

/// <summary>One block of a <see cref="GuideDocument"/>, top to bottom.</summary>
public abstract record GuideBlock;

/// <summary>A heading.</summary>
/// <param name="Level">1 to 3.</param>
/// <param name="Text">Its text, without marks.</param>
/// <param name="Anchor">What a link to it names, as GitHub makes it.</param>
public sealed record HeadingBlock(int Level, string Text, string Anchor) : GuideBlock;

/// <summary>A paragraph.</summary>
/// <param name="Inlines">Its text, first to last.</param>
public sealed record ParagraphBlock(IReadOnlyList<GuideInline> Inlines) : GuideBlock;

/// <summary>A list, one level deep.</summary>
/// <param name="Ordered">Whether the items are numbered, from 1.</param>
/// <param name="Items">The text of each item.</param>
public sealed record ListBlock(bool Ordered, IReadOnlyList<IReadOnlyList<GuideInline>> Items) : GuideBlock;

/// <summary>A table of plain text.</summary>
/// <param name="Header">The name of each column.</param>
/// <param name="Rows">The rows, each with as many cells as <paramref name="Header"/>.</param>
public sealed record TableBlock(IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows) : GuideBlock;

/// <summary>Lines shown as they are, in the data font.</summary>
/// <param name="Text">The lines, separated by <c>\n</c>.</param>
public sealed record CodeBlock(string Text) : GuideBlock;

/// <summary>A piece of a paragraph or of a list item.</summary>
public abstract record GuideInline;

/// <summary>Text in one style.</summary>
/// <param name="Text">The text, without marks.</param>
/// <param name="Bold">Whether it is bold.</param>
/// <param name="Code">Whether it is code, shown in the data font.</param>
public sealed record TextRun(string Text, bool Bold, bool Code) : GuideInline;

/// <summary>A link. With neither a target nor an anchor it leads nowhere, and only its text shows.</summary>
/// <param name="Text">The text, without marks.</param>
/// <param name="Target">An absolute <c>https</c> address, or <see langword="null"/>.</param>
/// <param name="Anchor">The <see cref="HeadingBlock.Anchor"/> of a heading in the same file, or <see langword="null"/>.</param>
public sealed record LinkRun(string Text, Uri? Target, string? Anchor) : GuideInline;
