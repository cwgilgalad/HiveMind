using System.Text.Json;

namespace HiveMind.LicenseGate;

/// <summary>The gate's verdict on one package.</summary>
/// <param name="Package">The package.</param>
/// <param name="Allowed">Whether the package may ship.</param>
/// <param name="EffectiveLicense">The license the notices name: the override's, the nuspec's expression, or <c>none</c>.</param>
/// <param name="Reason">Why: <c>allowed</c>, an override's justification, or the violation.</param>
public sealed record LicenseDecision(PackageRef Package, bool Allowed, string EffectiveLicense, string Reason);

/// <summary>A reviewed exception from <c>eng/licenses/overrides.json</c>.</summary>
/// <param name="Id">The package ID, compared without regard to case.</param>
/// <param name="Version">The exact version, or <c>*</c> for every version.</param>
/// <param name="License">The license the review found, such as an SPDX ID or a <c>LicenseRef-</c> name.</param>
/// <param name="Justification">Why the package may ship, or why it never does.</param>
public sealed record LicenseOverride(string Id, string Version, string License, string Justification)
{
    /// <summary>Whether this override covers the package: same ID ignoring case, and the same version or <c>*</c>.</summary>
    /// <param name="package">The package.</param>
    public bool Matches(PackageRef package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return string.Equals(Id, package.Id, StringComparison.OrdinalIgnoreCase)
            && (Version == "*" || string.Equals(Version, package.Version, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// The license policy of spec section 8.3: the allowed and denied lists from
/// <c>eng/licenses/allowed.json</c> and the reviewed overrides from <c>eng/licenses/overrides.json</c>.
/// </summary>
public sealed class LicensePolicy
{
    /// <summary>The reason for a package whose SPDX expression the allowed list satisfies.</summary>
    public const string AllowedReason = "allowed";

    /// <summary>The reason for a package with neither an SPDX expression nor an override.</summary>
    public const string NoExpressionReason = "no SPDX license expression; add a reviewed override to eng/licenses/overrides.json";

    private readonly HashSet<string> _allowed;
    private readonly HashSet<string> _denied;

    private LicensePolicy(HashSet<string> allowed, HashSet<string> denied, IReadOnlyList<LicenseOverride> overrides)
    {
        _allowed = allowed;
        _denied = denied;
        Overrides = overrides;
    }

    /// <summary>The reviewed overrides, in file order.</summary>
    public IReadOnlyList<LicenseOverride> Overrides { get; }

    /// <summary>Loads the policy files. Throws <see cref="InvalidDataException"/> if either is malformed.</summary>
    /// <param name="allowedJsonPath">The <c>allowed.json</c> path.</param>
    /// <param name="overridesJsonPath">The <c>overrides.json</c> path.</param>
    public static LicensePolicy Load(string allowedJsonPath, string overridesJsonPath)
    {
        HashSet<string> allowed;
        HashSet<string> denied;
        using (var document = JsonDocument.Parse(File.ReadAllText(allowedJsonPath)))
        {
            allowed = ReadStrings(document.RootElement, "allowed", allowedJsonPath);
            denied = ReadStrings(document.RootElement, "denied", allowedJsonPath);
        }

        return new LicensePolicy(allowed, denied, LoadOverrides(overridesJsonPath));
    }

    /// <summary>Loads the reviewed overrides alone. Throws <see cref="InvalidDataException"/> if the file is malformed.</summary>
    /// <param name="overridesJsonPath">The <c>overrides.json</c> path.</param>
    public static IReadOnlyList<LicenseOverride> LoadOverrides(string overridesJsonPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(overridesJsonPath));
        if (!document.RootElement.TryGetProperty("overrides", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"{overridesJsonPath} has no overrides array.");
        }

        var overrides = new List<LicenseOverride>();
        foreach (var entry in entries.EnumerateArray())
        {
            overrides.Add(new LicenseOverride(
                RequiredString(entry, "id", overridesJsonPath),
                RequiredString(entry, "version", overridesJsonPath),
                RequiredString(entry, "license", overridesJsonPath),
                RequiredString(entry, "justification", overridesJsonPath)));
        }

        return overrides;
    }

    /// <summary>
    /// Decides whether a package may ship. A matching override wins over the nuspec. Otherwise a
    /// package needs an SPDX expression that the allowed list satisfies.
    /// </summary>
    /// <param name="license">What the package's nuspec says.</param>
    public LicenseDecision Evaluate(PackageLicense license)
    {
        ArgumentNullException.ThrowIfNull(license);
        var package = license.Package;

        var match = Overrides.FirstOrDefault(item => item.Matches(package));
        if (match is not null)
        {
            return new LicenseDecision(package, true, match.License, match.Justification);
        }

        if (license.Expression is not { } expression)
        {
            return new LicenseDecision(package, false, "none", NoExpressionReason);
        }

        if (SpdxExpression.IsSatisfiedBy(expression, _allowed))
        {
            return new LicenseDecision(package, true, expression, AllowedReason);
        }

        var denied = SpdxExpression.LicenseIds(expression).FirstOrDefault(_denied.Contains);
        return denied is not null
            ? new LicenseDecision(package, false, expression, $"denied license {denied}")
            : new LicenseDecision(package, false, expression, $"license {expression} is not on the allowed list");
    }

    private static HashSet<string> ReadStrings(JsonElement root, string name, string path)
    {
        if (!root.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"{path} has no {name} array.");
        }

        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in array.EnumerateArray())
        {
            values.Add(item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } value
                ? value
                : throw new InvalidDataException($"{path}: every {name} entry must be a non-empty string."));
        }

        return values;
    }

    private static string RequiredString(JsonElement entry, string name, string path) =>
        entry.ValueKind == JsonValueKind.Object
        && entry.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text
        && !string.IsNullOrWhiteSpace(text)
            ? text
            : throw new InvalidDataException($"{path}: every override needs a non-empty \"{name}\".");
}
