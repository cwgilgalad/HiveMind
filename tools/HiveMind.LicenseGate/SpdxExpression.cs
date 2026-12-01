namespace HiveMind.LicenseGate;

/// <summary>Evaluates SPDX license expressions, such as <c>(MIT OR Apache-2.0) AND BSD-3-Clause</c>.</summary>
public static class SpdxExpression
{
    private const string And = "AND";
    private const string Or = "OR";
    private const string With = "WITH";

    /// <summary>
    /// Returns whether the expression can be met using allowed licenses alone. <c>OR</c> passes if
    /// any branch passes, <c>AND</c> passes if all do, and parentheses nest. <c>A WITH B</c> passes
    /// only if the whole string <c>A WITH B</c> is allowed. License identifiers compare without
    /// regard to case, as SPDX specifies; the operators must be upper case. A malformed expression
    /// never passes.
    /// </summary>
    /// <param name="expression">The expression from a package's nuspec.</param>
    /// <param name="allowed">The allowed license identifiers.</param>
    public static bool IsSatisfiedBy(string expression, IReadOnlySet<string> allowed)
    {
        try
        {
            return new Evaluator(Tokenize(expression), allowed).Evaluate();
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// The license identifiers in the expression, in order: every operand except the exception
    /// after <c>WITH</c>.
    /// </summary>
    /// <param name="expression">The expression from a package's nuspec.</param>
    internal static IReadOnlyList<string> LicenseIds(string expression)
    {
        var tokens = Tokenize(expression);
        return tokens
            .Where((token, index) => !IsReserved(token) && (index == 0 || tokens[index - 1] != With))
            .ToList();
    }

    private static List<string> Tokenize(string expression)
    {
        var tokens = new List<string>();
        var start = -1;
        for (var index = 0; index <= expression.Length; index++)
        {
            var end = index == expression.Length || char.IsWhiteSpace(expression[index]) || expression[index] is '(' or ')';
            if (!end)
            {
                start = start < 0 ? index : start;
                continue;
            }

            if (start >= 0)
            {
                tokens.Add(expression[start..index]);
                start = -1;
            }

            if (index < expression.Length && expression[index] is '(' or ')')
            {
                tokens.Add(expression[index].ToString());
            }
        }

        return tokens;
    }

    private static bool IsReserved(string token) => token is And or Or or With or "(" or ")";

    // A recursive-descent evaluator: expression = term { OR term }, term = factor { AND factor },
    // factor = "(" expression ")" | id [ WITH id ]. AND binds tighter than OR, as in SPDX. Every
    // branch is read, so a malformed tail fails even after a passing branch.
    private sealed class Evaluator(List<string> tokens, IReadOnlySet<string> allowed)
    {
        private int _position;

        public bool Evaluate()
        {
            var result = Expression();
            if (_position != tokens.Count)
            {
                throw new FormatException($"Unexpected '{tokens[_position]}'.");
            }

            return result;
        }

        private bool Expression()
        {
            var result = Term();
            while (Accept(Or))
            {
                result |= Term();
            }

            return result;
        }

        private bool Term()
        {
            var result = Factor();
            while (Accept(And))
            {
                result &= Factor();
            }

            return result;
        }

        private bool Factor()
        {
            if (Accept("("))
            {
                var result = Expression();
                if (!Accept(")"))
                {
                    throw new FormatException("Missing ')'.");
                }

                return result;
            }

            var license = Identifier();
            return Accept(With) ? IsAllowed($"{license} {With} {Identifier()}") : IsAllowed(license);
        }

        private string Identifier()
        {
            if (_position == tokens.Count || IsReserved(tokens[_position]))
            {
                throw new FormatException("Expected a license identifier.");
            }

            return tokens[_position++];
        }

        private bool Accept(string token)
        {
            if (_position < tokens.Count && tokens[_position] == token)
            {
                _position++;
                return true;
            }

            return false;
        }

        private bool IsAllowed(string license) =>
            allowed.Contains(license) || allowed.Any(item => string.Equals(item, license, StringComparison.OrdinalIgnoreCase));
    }
}
