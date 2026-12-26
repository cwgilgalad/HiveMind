using System.Text.RegularExpressions;
using System.Xml.Linq;
using HiveMind.Testing;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HiveMind.Policy.Tests;

// A key the App misspells shows up on screen as the key itself. The ViewModels' keys are covered by
// their own tests, which look every string up in the same file (R122).
public sealed partial class ResourcePolicyTests
{
    private const string App = "src/HiveMind.App";

    [Fact]
    public void App_EveryStringKeyItNames_IsInTheEnUsResources()
    {
        var named = KeysNamedByTheApp();

        // Guards the scan: if it stopped finding keys, the test would pass on nothing.
        Assert.Contains("Start_Progress", named);
        Assert.Contains("Navigation_NoFavorites", named);
        Assert.Empty(named.Except(ResourceKeys(), StringComparer.Ordinal));
    }

    [Fact]
    public void EnUsResources_NoKeyIsThereTwice() =>
        Assert.Empty(ResourceKeys().GroupBy(key => key, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).Select(group => group.Key));

    private static List<string> ResourceKeys() =>
        [.. XDocument.Load(RepoFiles.Path($"{App}/Strings/en-US/Resources.resw")).Root!.Elements("data").Select(data => data.Attribute("name")!.Value)];

    // A key is a literal such as "Start_Progress" in C#, or 'Start_Progress' in an x:Bind function in XAML.
    private static HashSet<string> KeysNamedByTheApp()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles("*.cs"))
        {
            keys.UnionWith(CSharpSyntaxTree.ParseText(File.ReadAllText(file), cancellationToken: cancellationToken).GetRoot(cancellationToken)
                .DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Select(literal => literal.Token.ValueText)
                .Where(text => StringKey().IsMatch(text)));
        }

        foreach (var file in SourceFiles("*.xaml"))
        {
            keys.UnionWith(QuotedText().Matches(File.ReadAllText(file))
                .Select(match => match.Groups[1].Value)
                .Where(text => StringKey().IsMatch(text)));
        }

        return keys;
    }

    private static IEnumerable<string> SourceFiles(string pattern)
    {
        var root = RepoFiles.Path(App);
        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(file => Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"));
    }

    [GeneratedRegex("^[A-Z][A-Za-z0-9]*(_[A-Z][A-Za-z0-9]*)+$")]
    private static partial Regex StringKey();

    [GeneratedRegex("'([^'\r\n]*)'")]
    private static partial Regex QuotedText();
}
