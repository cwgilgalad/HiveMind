using System.Text.Json;
using System.Xml;

namespace HiveMind.LicenseGate;

/// <summary>
/// The licence gate's command line. Exit codes: 0 when everything passes, 1 when there are
/// violations (each printed on its own line), 2 for a usage or input error.
/// </summary>
public static class Program
{
    private const string Usage = """
        usage:
          HiveMind.LicenseGate check-packages --assets <project.assets.json>... [--packages-root <dir>]
              --allowed <allowed.json> --overrides <overrides.json> --notices <THIRD-PARTY-NOTICES.md>
          HiveMind.LicenseGate check-artifacts --dir <publish folder> --forbidden <forbidden-binaries.txt>
              [--overrides <overrides.json> --build-only-license <license> [--packages-root <dir>]]
        exit codes: 0 passed, 1 violations, 2 usage or input error
        """;

    private static readonly string[] _packageOptions = ["--assets", "--packages-root", "--allowed", "--overrides", "--notices"];

    private static readonly string[] _artifactOptions = ["--dir", "--forbidden", "--overrides", "--build-only-license", "--packages-root"];

    /// <summary>Runs the gate with the console as output.</summary>
    /// <param name="args">The command and its options.</param>
    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Runs the gate.</summary>
    /// <param name="args">The command and its options.</param>
    /// <param name="output">Where results and violations go.</param>
    /// <param name="error">Where usage and input errors go.</param>
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        try
        {
            return args switch
            {
                ["check-packages", .. var options] => CheckPackages(Options.Parse(options, _packageOptions), output),
                ["check-artifacts", .. var options] => CheckArtifacts(Options.Parse(options, _artifactOptions), output),
                [var command, ..] => throw new ArgumentException($"unknown command '{command}'"),
                [] => throw new ArgumentException("no command"),
            };
        }
        catch (ArgumentException exception)
        {
            error.WriteLine($"error: {exception.Message}");
            error.WriteLine(Usage);
            return 2;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or InvalidDataException or JsonException or XmlException)
        {
            error.WriteLine($"error: {exception.Message}");
            return 2;
        }
    }

    private static int CheckPackages(Options options, TextWriter output)
    {
        var assetsFiles = options.Many("--assets");
        var packagesRoot = options.Optional("--packages-root") ?? DefaultPackagesRoot();
        var policy = LicensePolicy.Load(options.Single("--allowed"), options.Single("--overrides"));
        var notices = options.Single("--notices");

        var packages = new HashSet<PackageRef>();
        foreach (var assets in assetsFiles)
        {
            packages.UnionWith(AssetsReader.ReadPackages(assets));
        }

        var licenses = new List<PackageLicense>();
        var decisions = new List<LicenseDecision>();
        var violations = new List<LicenseDecision>();
        output.WriteLine($"check-packages: {packages.Count} packages from {assetsFiles.Count} assets files, NuGet root {packagesRoot}");
        foreach (var package in packages.OrderBy(item => item.Id, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Version, StringComparer.OrdinalIgnoreCase))
        {
            var license = NuspecReader.Read(package, packagesRoot);
            var decision = policy.Evaluate(license);
            licenses.Add(license);
            decisions.Add(decision);
            if (!decision.Allowed)
            {
                violations.Add(decision);
            }
            else
            {
                var kind = decision.Reason == LicensePolicy.AllowedReason ? "ok      " : "override";
                output.WriteLine($"  {kind} {package.Id} {package.Version}: {decision.EffectiveLicense}");
            }
        }

        foreach (var unused in policy.Overrides.Where(item => !packages.Any(item.Matches)))
        {
            output.WriteLine($"  note: the override for {unused.Id} {unused.Version} matched no package");
        }

        foreach (var violation in violations)
        {
            output.WriteLine($"{violation.Package.Id} {violation.Package.Version}: {violation.Reason}");
        }

        if (violations.Count > 0)
        {
            output.WriteLine($"check-packages: {violations.Count} violation(s); notices not written");
            return 1;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(notices));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllText(notices, NoticesWriter.Render(decisions, licenses));
        output.WriteLine($"check-packages: passed; wrote {notices}");
        return 0;
    }

    private static int CheckArtifacts(Options options, TextWriter output)
    {
        var directory = options.Single("--dir");
        var forbidden = File.ReadAllLines(options.Single("--forbidden"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();

        var result = ArtifactScanner.Scan(directory, forbidden);
        output.WriteLine($"check-artifacts: {directory}");
        output.WriteLine($"  native binaries ({result.NativeBinaries.Count}):");
        foreach (var native in result.NativeBinaries)
        {
            output.WriteLine($"    {native}");
        }

        foreach (var found in result.ForbiddenFound)
        {
            output.WriteLine($"forbidden binary: {found}");
        }

        var buildOnlyFiles = CheckBuildOnlyPackages(options, directory, output);
        foreach (var match in buildOnlyFiles)
        {
            output.WriteLine($"build-only package file: {match.Path} (same bytes as {match.Package.Id} {match.Package.Version}: {match.PackageFile})");
        }

        if (result.ForbiddenFound.Count > 0 || buildOnlyFiles.Count > 0)
        {
            output.WriteLine($"check-artifacts: {result.ForbiddenFound.Count} forbidden binary(ies), {buildOnlyFiles.Count} build-only package file(s)");
            return 1;
        }

        output.WriteLine("check-artifacts: passed; no forbidden binaries and no build-only package files");
        return 0;
    }

    // With --build-only-license, every override with that licence names a package that must leave
    // no file in the publish folder (R41): the packages a build needs but a user never gets.
    private static IReadOnlyList<PackageFileMatch> CheckBuildOnlyPackages(Options options, string directory, TextWriter output)
    {
        if (options.Optional("--build-only-license") is not { } license)
        {
            return options.Optional("--overrides") is null
                ? []
                : throw new ArgumentException("--overrides needs --build-only-license");
        }

        var overrides = LicensePolicy.LoadOverrides(options.Optional("--overrides") ?? throw new ArgumentException("--build-only-license needs --overrides"));
        var packagesRoot = options.Optional("--packages-root") ?? DefaultPackagesRoot();
        var packages = new List<PackageRef>();
        foreach (var item in overrides.Where(item => item.License == license))
        {
            if (item.Version == "*")
            {
                throw new InvalidDataException($"the build-only override for {item.Id} needs an exact version, not *");
            }

            packages.Add(new PackageRef(item.Id, item.Version));
        }

        if (packages.Count == 0)
        {
            throw new InvalidDataException($"no override has the licence {license}, so there is nothing to check");
        }

        var matches = ArtifactScanner.FindPackageFiles(directory, packages, packagesRoot);
        foreach (var package in packages)
        {
            if (!matches.Any(match => match.Package == package))
            {
                output.WriteLine($"  build-only package {package.Id} {package.Version}: {ArtifactScanner.CountPackageFiles(package, packagesRoot)} file(s), none in the publish folder");
            }
        }

        return matches;
    }

    private static string DefaultPackagesRoot() =>
        Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } root
            ? root
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    // "--name value..." pairs. Every option takes at least one value; only --assets takes several.
    private sealed class Options
    {
        private readonly Dictionary<string, List<string>> _values;

        private Options(Dictionary<string, List<string>> values) => _values = values;

        public static Options Parse(IReadOnlyList<string> args, IReadOnlyCollection<string> known)
        {
            var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            List<string>? current = null;
            foreach (var arg in args)
            {
                if (arg.StartsWith("--", StringComparison.Ordinal))
                {
                    if (!known.Contains(arg))
                    {
                        throw new ArgumentException($"unknown option {arg}");
                    }

                    if (!values.TryGetValue(arg, out current))
                    {
                        current = [];
                        values.Add(arg, current);
                    }

                    continue;
                }

                if (current is null)
                {
                    throw new ArgumentException($"unexpected argument '{arg}'");
                }

                current.Add(arg);
            }

            foreach (var (name, list) in values)
            {
                if (list.Count == 0)
                {
                    throw new ArgumentException($"{name} needs a value");
                }
            }

            return new Options(values);
        }

        public List<string> Many(string name) =>
            _values.TryGetValue(name, out var list) ? list : throw new ArgumentException($"{name} is required");

        public string Single(string name) =>
            Optional(name) ?? throw new ArgumentException($"{name} is required");

        public string? Optional(string name) =>
            !_values.TryGetValue(name, out var list) ? null
            : list.Count == 1 ? list[0]
            : throw new ArgumentException($"{name} takes one value");
    }
}
