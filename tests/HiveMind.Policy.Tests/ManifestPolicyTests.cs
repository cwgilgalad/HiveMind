using System.Xml.Linq;
using HiveMind.Testing;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace HiveMind.Policy.Tests;

public sealed class ManifestPolicyTests
{
    private static string Level(string manifest) =>
        XDocument.Load(RepoFiles.Path(manifest)).Descendants().Single(e => e.Name.LocalName == "requestedExecutionLevel").Attribute("level")!.Value;

    [Fact] public void BrokerManifest_RequestsRequireAdministrator() => Assert.Equal("requireAdministrator", Level("src/HiveMind.Broker/app.manifest"));
    [Fact] public void AppManifest_RequestsAsInvoker() => Assert.Equal("asInvoker", Level("src/HiveMind.App/app.manifest"));

    [Theory]
    [InlineData("src/HiveMind.App/Program.cs")]
    [InlineData("src/HiveMind.Broker/Program.cs")]
    public void Main_CallsProcessHardeningFirst(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var main = CSharpSyntaxTree.ParseText(File.ReadAllText(RepoFiles.Path(path)), cancellationToken: cancellationToken).GetRoot(cancellationToken)
            .DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.Text == "Main");
        Assert.Contains("ProcessHardening.Apply()", main.Body!.Statements.First().ToString());
    }
}
