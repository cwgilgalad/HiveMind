using System.Text.RegularExpressions;
using HiveMind.Testing;

namespace HiveMind.Policy.Tests;

public sealed partial class ThreatModelPolicyTests
{
    private const string ThreatModelPath = "docs/security/threat-model.md";

    private static readonly string[] _strideOrder = ["S", "T", "R", "I", "D", "E"];

    [Theory]
    [InlineData("## Scope")] [InlineData("## Assets")] [InlineData("## Trust boundaries")] [InlineData("## Data flow")]
    [InlineData("## Threats by element")] [InlineData("## Abuse cases")] [InlineData("## Open risks")]
    public void ThreatModel_HasRequiredSection(string heading) =>
        Assert.Contains(heading, File.ReadAllLines(RepoFiles.Path("docs/security/threat-model.md")));

    // Each element in the plan gets one table with a row per STRIDE category, in order. The columns
    // are STRIDE, threat, mitigation, spec section, phase and verification, and the spec column
    // cites a section ("spec 7.1").
    [Theory]
    [InlineData("User")]
    [InlineData("HiveMind.App")]
    [InlineData("the UI<->broker named pipe")]
    [InlineData("HiveMind.Broker")]
    [InlineData("the kernel registry")]
    [InlineData("the per-user data store (master key, journal, index, snapshots, captures, notes, drafts)")]
    [InlineData("the machine audit store and Event Log")]
    [InlineData("hive working copies")]
    [InlineData("knowledge packs")]
    [InlineData("plugins")]
    [InlineData("the remote worker with WinRM/SSH")]
    [InlineData("the build and release pipeline (GitHub Actions, SignPath)")]
    [InlineData("distribution channels")]
    public void ThreatModel_Element_HasOneRowPerStrideCategory(string element)
    {
        var rows = TableRows(Subsection("## Threats by element", element));

        Assert.Equal(_strideOrder, rows.Select(row => row[0]));
        Assert.All(rows, row =>
        {
            Assert.Equal(6, row.Length);
            Assert.All(row, cell => Assert.False(string.IsNullOrWhiteSpace(cell)));
            Assert.Matches(SpecSectionRegex(), row[3]);
        });
    }

    [Theory]
    [InlineData("A malicious .reg file")]
    [InlineData("A malicious pack")]
    [InlineData("A malicious hivemind:// link")]
    [InlineData("Malware launching the broker")]
    [InlineData("A rogue plugin")]
    [InlineData("A compromised dependency")]
    [InlineData("A compromised CI run")]
    [InlineData("A stolen journal file")]
    public void ThreatModel_HasAbuseCase(string abuseCase) =>
        Assert.Contains(Subsection("## Abuse cases", abuseCase), line => !string.IsNullOrWhiteSpace(line));

    // A mitigation marked "<phase> (built)", such as "0 (built)", exists on the branch, so its row
    // names the test or CI step that proves it.
    [Fact]
    public void ThreatModel_BuiltMitigations_NameTheirCheck()
    {
        var withoutCheck = ThreatModelLines()
            .Select(SplitRow)
            .Where(row => row is { Length: 6 } && BuiltRegex().IsMatch(row[4]))
            .Where(row => !TestNameRegex().IsMatch(row[5]) && !CiStepRegex().IsMatch(row[5]) && !ReleaseStepRegex().IsMatch(row[5]))
            .Select(row => row[1])
            .ToList();

        Assert.Empty(withoutCheck);
    }

    // Every test the document names, written in backticks as `Class` or `Class.Method`, exists.
    [Fact]
    public void ThreatModel_NamedTests_Exist()
    {
        var sources = Directory.EnumerateFiles(RepoFiles.Path("tests"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Select(File.ReadAllText)
            .ToList();

        var missing = TestNameRegex().Matches(File.ReadAllText(RepoFiles.Path(ThreatModelPath)))
            .Select(match => (Class: match.Groups["class"].Value, Method: match.Groups["method"].Value))
            .Distinct()
            .Where(name => !sources.Any(source =>
                Regex.IsMatch(source, $@"\bclass\s+{name.Class}\b") &&
                (name.Method.Length == 0 || source.Contains(name.Method + "(", StringComparison.Ordinal))))
            .Select(name => name.Method.Length == 0 ? name.Class : $"{name.Class}.{name.Method}")
            .ToList();

        Assert.Empty(missing);
    }

    // Every CI step the document names, written as CI: "Step name", is a step in the CI workflow.
    [Fact]
    public void ThreatModel_NamedCiSteps_Exist() =>
        Assert.Empty(MissingSteps(CiStepRegex(), ".github/workflows/ci.yml"));

    // Every release step the document names, written as Release: "Step name", is a step or job in
    // the release workflow.
    [Fact]
    public void ThreatModel_NamedReleaseSteps_Exist() =>
        Assert.Empty(MissingSteps(ReleaseStepRegex(), ".github/workflows/release.yml"));

    [Fact]
    public void ThreatModel_IsAscii()
    {
        var text = File.ReadAllText(RepoFiles.Path(ThreatModelPath));
        var index = text.AsSpan().IndexOfAnyExceptInRange('\0', '\x7F');
        Assert.True(index < 0, $"Non-ASCII character at offset {index}.");
    }

    private static string[] ThreatModelLines() => RepoFiles.ReadLines(ThreatModelPath);

    // The names the document cites with the given pattern that aren't a step or job name in the
    // given workflow.
    private static List<string> MissingSteps(Regex citation, string workflow)
    {
        var steps = RepoFiles.ReadLines(workflow)
            .Select(line => StepNameRegex().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);

        return citation.Matches(File.ReadAllText(RepoFiles.Path(ThreatModelPath)))
            .Select(match => match.Groups["name"].Value)
            .Distinct()
            .Where(name => !steps.Contains(name))
            .ToList();
    }

    // The lines under the one "### " heading in the given "## " section whose text is the given
    // name. A numbering prefix such as "E1. " or "AC3. " and backticks are ignored, as is case.
    private static List<string> Subsection(string section, string name)
    {
        var lines = ThreatModelLines()
            .SkipWhile(line => line != section)
            .Skip(1)
            .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))
            .ToList();

        var headings = lines
            .Select((line, index) => (line, index))
            .Where(item => item.line.StartsWith("### ", StringComparison.Ordinal))
            .Where(item => string.Equals(HeadingText(item.line), name.Replace("`", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var start = Assert.Single(headings).index;
        return lines.Skip(start + 1).TakeWhile(line => !line.StartsWith("### ", StringComparison.Ordinal)).ToList();
    }

    private static string HeadingText(string heading) =>
        NumberingRegex().Replace(heading["### ".Length..], "").Replace("`", "", StringComparison.Ordinal).Trim();

    // The body rows of the first table in the given lines: the header and separator rows are left out.
    private static List<string[]> TableRows(List<string> lines) =>
        lines
            .SkipWhile(line => !line.StartsWith('|'))
            .TakeWhile(line => line.StartsWith('|'))
            .Skip(2)
            .Select(SplitRow)
            .ToList();

    private static string[] SplitRow(string line) =>
        line.StartsWith('|')
            ? line.Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray()
            : [];

    [GeneratedRegex(@"^[A-Z]{0,2}\d+\.\s+")]
    private static partial Regex NumberingRegex();

    [GeneratedRegex(@"\b\d+ \(built\)")]
    private static partial Regex BuiltRegex();

    [GeneratedRegex(@"\bspec \d+(\.\d+)?\b")]
    private static partial Regex SpecSectionRegex();

    [GeneratedRegex(@"`(?<class>[A-Z][A-Za-z0-9]*Tests)(\.(?<method>[A-Za-z0-9_]+))?`")]
    private static partial Regex TestNameRegex();

    [GeneratedRegex("CI: \"(?<name>[^\"]+)\"")]
    private static partial Regex CiStepRegex();

    [GeneratedRegex("Release: \"(?<name>[^\"]+)\"")]
    private static partial Regex ReleaseStepRegex();

    [GeneratedRegex(@"^\s*(-\s+)?name:\s*(?<name>.+?)\s*$")]
    private static partial Regex StepNameRegex();
}
