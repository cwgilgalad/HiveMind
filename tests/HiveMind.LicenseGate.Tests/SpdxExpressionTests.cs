namespace HiveMind.LicenseGate.Tests;

public sealed class SpdxExpressionTests
{
    private static readonly IReadOnlySet<string> _allowed = new HashSet<string> { "MIT", "Apache-2.0", "BSD-3-Clause" };

    [Theory]
    [InlineData("MIT", true)]
    [InlineData("Apache-2.0", true)]
    [InlineData("MIT OR GPL-3.0-only", true)]
    [InlineData("MIT AND GPL-3.0-only", false)]
    [InlineData("(BSD-3-Clause OR MIT) AND Apache-2.0", true)]
    [InlineData("GPL-2.0-only WITH Classpath-exception-2.0", false)]
    [InlineData("LicenseRef-Proprietary", false)]
    public void IsSatisfiedBy_EvaluatesExpressions(string expression, bool expected) =>
        Assert.Equal(expected, SpdxExpression.IsSatisfiedBy(expression, _allowed));
}
