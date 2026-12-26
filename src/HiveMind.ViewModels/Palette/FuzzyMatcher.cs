namespace HiveMind.ViewModels.Palette;

/// <summary>
/// Scores how well a typed query matches a label in the command palette (NAV-11). A prefix beats
/// a word start, which beats the query's characters appearing in order.
/// </summary>
public static class FuzzyMatcher
{
    /// <summary>Scores a candidate against a query.</summary>
    /// <param name="query">What the user typed; leading and trailing spaces are ignored.</param>
    /// <param name="candidate">The label to score.</param>
    /// <returns>
    /// 0 for an empty query, 3 when the candidate starts with the query, 2 when a word inside it
    /// does, 1 when the query's characters appear in it in order, or null when it doesn't match.
    /// Case is ignored.
    /// </returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static int? Score(string query, string candidate)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(candidate);

        var q = query.Trim();
        if (q.Length == 0)
        {
            return 0;
        }

        if (candidate.StartsWith(q, StringComparison.OrdinalIgnoreCase))
        {
            return 3;
        }

        for (var i = 1; i < candidate.Length; i++)
        {
            i = candidate.IndexOf(q, i, StringComparison.OrdinalIgnoreCase);
            if (i < 0)
            {
                break;
            }

            if (!char.IsLetterOrDigit(candidate[i - 1]))
            {
                return 2;
            }
        }

        return IsSubsequence(q, candidate) ? 1 : null;
    }

    private static bool IsSubsequence(string q, string candidate)
    {
        var next = 0;
        foreach (var c in candidate)
        {
            if (char.ToUpperInvariant(c) == char.ToUpperInvariant(q[next]) && ++next == q.Length)
            {
                return true;
            }
        }

        return false;
    }
}
