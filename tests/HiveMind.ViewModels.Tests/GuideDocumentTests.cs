using System.Diagnostics;
using HiveMind.Testing;
using HiveMind.ViewModels.Help;

namespace HiveMind.ViewModels.Tests;

public sealed class GuideDocumentTests
{
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Parse_HeadingsParagraphsListsTablesCodeAndLinks(string newLine)
    {
        var markdown = string.Join(newLine, [
            "# The guide",
            "",
            "First line with **bold** and `code`,",
            "second line with [a link](https://example.com/a) and [a jump](#the-guide).",
            "",
            "- one",
            "  goes on",
            "- **two** `x`",
            "",
            "1. first",
            "2. second",
            "",
            "## A table",
            "| Name | Meaning |",
            "|---|:-:|",
            "| `a\\|b` | **bold** text |",
            "",
            "```text",
            "  code **stays**",
            "",
            "# as it is",
            "```",
            "",
            "### Last",
        ]);

        var guide = GuideDocument.Parse(markdown);

        Assert.Empty(guide.UnsupportedLines);
        Assert.Collection(
            guide.Blocks,
            block => Assert.Equal(new HeadingBlock(1, "The guide", "the-guide"), block),
            block => Assert.Equal(
                [
                    new TextRun("First line with ", Bold: false, Code: false),
                    new TextRun("bold", Bold: true, Code: false),
                    new TextRun(" and ", Bold: false, Code: false),
                    new TextRun("code", Bold: false, Code: true),
                    new TextRun(", second line with ", Bold: false, Code: false),
                    new LinkRun("a link", new Uri("https://example.com/a"), Anchor: null),
                    new TextRun(" and ", Bold: false, Code: false),
                    new LinkRun("a jump", Target: null, "the-guide"),
                    new TextRun(".", Bold: false, Code: false),
                ],
                Assert.IsType<ParagraphBlock>(block).Inlines),
            block =>
            {
                var list = Assert.IsType<ListBlock>(block);
                Assert.False(list.Ordered);
                Assert.Equal(["one goes on", "two x"], list.Items.Select(Text));
                Assert.Equal(new TextRun("two", Bold: true, Code: false), list.Items[1][0]);
            },
            block =>
            {
                var list = Assert.IsType<ListBlock>(block);
                Assert.True(list.Ordered);
                Assert.Equal(["first", "second"], list.Items.Select(Text));
            },
            block => Assert.Equal(new HeadingBlock(2, "A table", "a-table"), block),
            block =>
            {
                var table = Assert.IsType<TableBlock>(block);
                Assert.Equal(["Name", "Meaning"], table.Header);
                Assert.Equal(["a|b", "bold text"], Assert.Single(table.Rows));
            },
            block => Assert.Equal(new CodeBlock("  code **stays**\n\n# as it is"), block),
            block => Assert.Equal(new HeadingBlock(3, "Last", "last"), block));
    }

    [Fact]
    public void Parse_MarksThatDontClose_StayText()
    {
        var guide = GuideDocument.Parse("a ** b ** c, `e, [f and [g] (h), 2 * 3 < 4, **d");

        Assert.Equal(
            "a ** b ** c, `e, [f and [g] (h), 2 * 3 < 4, **d",
            Text(Assert.IsType<ParagraphBlock>(Assert.Single(guide.Blocks)).Inlines));
        Assert.Empty(guide.UnsupportedLines);
    }

    [Theory]
    [InlineData("<script>alert(1)</script> after")]
    [InlineData("Before <b>bold</b>")]
    [InlineData("<!-- a comment -->")]
    [InlineData("![an image](https://example.com/a.png)")]
    [InlineData("[![an image](https://example.com/a.png)](https://example.com)")]
    public void Parse_RawHtmlAndImages_StayText(string line)
    {
        var guide = GuideDocument.Parse(line);

        var inlines = Assert.IsType<ParagraphBlock>(Assert.Single(guide.Blocks)).Inlines;
        Assert.All(inlines, inline => Assert.IsType<TextRun>(inline));
        Assert.Equal(line, Text(inlines));
        Assert.Equal([1], guide.UnsupportedLines);
    }

    [Theory]
    [InlineData("https://example.com/a?b=c#d", "https://example.com/a?b=c#d", null, true)]
    [InlineData("HTTPS://example.com/", "https://example.com/", null, true)]
    [InlineData("#some-heading", null, "some-heading", true)]
    [InlineData("http://example.com/", null, null, false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", null, null, false)]
    [InlineData("javascript:alert`1`", null, null, false)]
    [InlineData("ms-settings:about", null, null, false)]
    [InlineData("other.md", null, null, false)]
    [InlineData("//example.com/share", null, null, false)]
    [InlineData("\\\\server\\share", null, null, false)]
    [InlineData("C:\\Windows", null, null, false)]
    [InlineData("#", null, null, false)]
    [InlineData("", null, null, false)]
    public void Parse_OnlyHttpsLinksGetATarget(string target, string? address, string? anchor, bool supported)
    {
        var guide = GuideDocument.Parse($"[text]({target})");

        var link = Assert.IsType<LinkRun>(Assert.Single(Assert.IsType<ParagraphBlock>(Assert.Single(guide.Blocks)).Inlines));
        Assert.Equal("text", link.Text);
        Assert.Equal(address, link.Target?.AbsoluteUri);
        Assert.Equal(anchor, link.Anchor);

        // A target that is dropped is not dropped in silence.
        Assert.Equal(supported ? [] : [1], guide.UnsupportedLines);
    }

    [Fact]
    public void Parse_LinesOutsideTheSubset_AreReported()
    {
        var guide = GuideDocument.Parse(string.Join('\n', [
            "# Title", // 1
            "Plain", // 2
            "with <kbd>F1</kbd>", // 3
            "plain", // 4
            "#### Deep", // 5
            "> quote", // 6
            "---", // 7
            "- item", // 8
            "  - nested", // 9
            "- item", // 10
            "* star", // 11
            "", // 12
            "![image](a.png)", // 13
            "", // 14
            "3. three", // 15
            "| not | a table |", // 16
            "", // 17
            "## With [a link](https://example.com)", // 18
            "[titled](https://example.com \"title\")", // 19
            "", // 20
            "    indented", // 21
            "", // 22
            "```", // 23
            "after the fence", // 24
        ]));

        Assert.Equal([3, 5, 6, 7, 9, 11, 13, 15, 16, 18, 19, 21, 23], guide.UnsupportedLines);

        // Each of them still shows, as it was written.
        var text = string.Join('\n', guide.Blocks.Select(ShownText));
        Assert.All(
            [
                "<kbd>F1</kbd>", "#### Deep", "> quote", "---", "- nested", "* star", "![image](a.png)", "3. three",
                "| not | a table |", "[a link](https://example.com)", "[titled](https://example.com \"title\")", "indented",
                "```", "after the fence",
            ],
            part => Assert.Contains(part, text, StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_RepeatedHeadings_GetNumberedAnchors()
    {
        var guide = GuideDocument.Parse(
            "# Tabs & views\n## Tabs & views\n## Tabs & views\n## What this version doesn't do\n## A_b-c `D`\n## Tabs\n## Tabs-1\n## Tabs\n");

        Assert.Equal(
            ["tabs--views", "tabs--views-1", "tabs--views-2", "what-this-version-doesnt-do", "a_b-c-d", "tabs", "tabs-1", "tabs-2"],
            guide.Blocks.Cast<HeadingBlock>().Select(heading => heading.Anchor));
    }

    [Fact]
    public void Parse_TableWithUnevenRows_KeepsTheColumns()
    {
        var guide = GuideDocument.Parse("| a | b |\n|---|---|\n| 1 |\n| 1 | 2 | 3 |\n| 1 | |\nx | y\nafter");

        var table = Assert.IsType<TableBlock>(guide.Blocks[0]);
        Assert.Equal(["a", "b"], table.Header);
        Assert.Collection(
            table.Rows,
            row => Assert.Equal(["1", ""], row),
            row => Assert.Equal(["1", "2"], row),
            row => Assert.Equal(["1", ""], row),
            row => Assert.Equal(["x", "y"], row));

        // GitHub makes "after" one more row, so that line isn't in the subset either.
        Assert.Equal([3, 4, 7], guide.UnsupportedLines);
        Assert.Equal("after", ShownText(guide.Blocks[1]));
    }

    [Fact]
    public void Parse_TableWithTooManyColumns_StaysText()
    {
        // Filling every short row of a very wide table would need far more memory than the file has bytes.
        var columns = 1000;
        var guide = GuideDocument.Parse(
            string.Concat(Enumerable.Repeat("|a", columns)) + "|\n" + string.Concat(Enumerable.Repeat("|-", columns)) + "|\n|1|");

        Assert.All(guide.Blocks, block => Assert.IsType<ParagraphBlock>(block));
        Assert.Equal([1, 2, 3], guide.UnsupportedLines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\r\n\r")]
    [InlineData("```\n```\n```")]
    [InlineData("````\n```")]
    [InlineData("[")]
    [InlineData("](")]
    [InlineData("[](")]
    [InlineData("[]()")]
    [InlineData("**")]
    [InlineData("****")]
    [InlineData("** **")]
    [InlineData("`")]
    [InlineData("``")]
    [InlineData("#")]
    [InlineData("# ")]
    [InlineData("- ")]
    [InlineData("-")]
    [InlineData("1.")]
    [InlineData("99999999999999999999. x")]
    [InlineData("|")]
    [InlineData("|\n|")]
    [InlineData("|\n|-|")]
    [InlineData("| a |\n|-|\n\\")]
    [InlineData("<")]
    [InlineData("![")]
    [InlineData("\uD800")]
    [InlineData("# \uDC00\uD800")]
    [InlineData("[\uD800](https://\uD800/)")]
    [InlineData("[a](https://)")]
    [InlineData("[a](https://[)")]
    [InlineData("\0")]
    [InlineData("a\0b")]
    [InlineData("\uFEFF")]
    public void Parse_OddText_NeverThrows(string markdown)
    {
        var guide = GuideDocument.Parse(markdown);

        // A NUL would end the text in a control, so none gets through.
        Assert.All(guide.Blocks, block => Assert.DoesNotContain('\0', ShownText(block)));
    }

    [Fact]
    public void Parse_ByteOrderMark_IsNotPartOfTheFirstLine() =>
        Assert.Equal(new HeadingBlock(1, "Title", "title"), Assert.Single(GuideDocument.Parse("\uFEFF# Title").Blocks));

    [Theory]
    [InlineData("[")]
    [InlineData("`")]
    [InlineData("*")]
    [InlineData("**a ")]
    [InlineData("](")]
    [InlineData("[a](")]
    [InlineData("![")]
    [InlineData("<a")]
    [InlineData("` `` ")]
    [InlineData("|")]
    [InlineData("|-")]
    [InlineData("```\n")]
    [InlineData("````\n```\n")]
    [InlineData("# a\n")]
    [InlineData("- a\n")]
    public async Task Parse_ManyOpeningMarks_Finishes(string marks)
    {
        var markdown = string.Concat(Enumerable.Repeat(marks, GuideDocument.MaxBytes / marks.Length));

        // A scan that starts again at each mark needs hours for this. The wait ends the test then.
        var guide = await Task.Run(() => GuideDocument.Parse(markdown), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotEmpty(guide.Blocks);
    }

    [Fact]
    public void Parse_UnclosedFencesOfFallingLength_Finishes()
    {
        var markdown = string.Join('\n', Enumerable.Range(3, 1400).Reverse().Select(length => new string('`', length)));

        Assert.NotEmpty(GuideDocument.Parse(markdown).Blocks);
    }

    [Fact]
    public void UserGuide_UsesOnlyTheSupportedSubset()
    {
        var guide = GuideDocument.Parse(File.ReadAllText(RepoFiles.Path("docs/user-guide.md")));

        Assert.Empty(guide.UnsupportedLines);
        Assert.Equal(new HeadingBlock(1, "HiveMind user guide", "hivemind-user-guide"), guide.Blocks[0]);

        // Each link inside the guide leads to a heading it has.
        var anchors = guide.Blocks.OfType<HeadingBlock>().Select(heading => heading.Anchor).ToHashSet(StringComparer.Ordinal);
        var links = guide.Blocks.SelectMany(InlinesOf).OfType<LinkRun>();
        Assert.All(links.Where(link => link.Anchor is not null), link => Assert.Contains(link.Anchor!, anchors));
    }

    private static IEnumerable<GuideInline> InlinesOf(GuideBlock block) => block switch
    {
        ParagraphBlock paragraph => paragraph.Inlines,
        ListBlock list => list.Items.SelectMany(item => item),
        _ => [],
    };

    private static string Text(IReadOnlyList<GuideInline> inlines) => string.Concat(inlines.Select(inline => inline switch
    {
        TextRun run => run.Text,
        LinkRun link => link.Text,
        _ => throw new UnreachableException(),
    }));

    private static string ShownText(GuideBlock block) => block switch
    {
        HeadingBlock heading => heading.Text,
        ParagraphBlock paragraph => Text(paragraph.Inlines),
        ListBlock list => string.Join('\n', list.Items.Select(Text)),
        TableBlock table => string.Join('\n', table.Rows.Prepend(table.Header).Select(row => string.Join('|', row))),
        CodeBlock code => code.Text,
        _ => throw new UnreachableException(),
    };
}
