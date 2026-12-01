using System.Text;

namespace HiveMind.LicenseGate;

/// <summary>Writes the third-party notices: one Markdown table row per shipped package.</summary>
public static class NoticesWriter
{
    /// <summary>
    /// Renders the notices as Markdown with <c>\n</c> line endings, sorted by package ID (ordinal,
    /// ignoring case). The License column is each decision's effective license; the Project column
    /// is the nuspec's project URL.
    /// </summary>
    /// <param name="decisions">The gate's decisions, one per package.</param>
    /// <param name="licenses">The nuspec data for the same packages.</param>
    public static string Render(IEnumerable<LicenseDecision> decisions, IEnumerable<PackageLicense> licenses)
    {
        var projectUrls = new Dictionary<PackageRef, string?>();
        foreach (var license in licenses)
        {
            projectUrls[license.Package] = license.ProjectUrl;
        }

        var builder = new StringBuilder()
            .Append("# Third-party notices\n")
            .Append('\n')
            .Append("Every NuGet package the shipped projects restore, build-time-only ones included. The License\n")
            .Append("column is the package's SPDX expression, or the license a reviewed override in\n")
            .Append("eng/licenses/overrides.json records; the notes under the table give each override's reason.\n")
            .Append('\n')
            .Append("| Package | Version | License | Project |\n")
            .Append("|---|---|---|---|\n");

        var rows = decisions
            .OrderBy(decision => decision.Package.Id, StringComparer.OrdinalIgnoreCase)
            .ThenBy(decision => decision.Package.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var decision in rows)
        {
            var project = projectUrls.GetValueOrDefault(decision.Package) ?? string.Empty;
            builder.Append("| ")
                .Append(Cell(decision.Package.Id)).Append(" | ")
                .Append(Cell(decision.Package.Version)).Append(" | ")
                .Append(Cell(decision.EffectiveLicense)).Append(" | ")
                .Append(Cell(project)).Append(" |\n");
        }

        // An override's reason is its justification; a package the allowed list passes has "allowed".
        var notes = rows.Where(decision => decision.Reason != LicensePolicy.AllowedReason).ToList();
        if (notes.Count > 0)
        {
            builder.Append('\n').Append("## Notes\n").Append('\n');
            foreach (var decision in notes)
            {
                builder.Append("- ").Append(decision.Package.Id).Append(' ').Append(decision.Package.Version)
                    .Append(": ").Append(decision.Reason).Append('\n');
            }
        }

        return builder.ToString();
    }

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal);
}
