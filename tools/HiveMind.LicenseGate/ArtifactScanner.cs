using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace HiveMind.LicenseGate;

/// <summary>What a publish folder holds that the gate cares about.</summary>
/// <param name="ForbiddenFound">Files whose names are on the forbidden list, relative to the folder.</param>
/// <param name="NativeBinaries">PE files with no CLI metadata, relative to the folder.</param>
public sealed record ArtifactScanResult(IReadOnlyList<string> ForbiddenFound, IReadOnlyList<string> NativeBinaries);

/// <summary>A publish file with the same bytes as a file in a build-only package.</summary>
/// <param name="Path">The publish file, relative to the publish folder, with <c>/</c>.</param>
/// <param name="Package">The build-only package.</param>
/// <param name="PackageFile">The package file, relative to the package folder, with <c>/</c>.</param>
public sealed record PackageFileMatch(string Path, PackageRef Package, string PackageFile);

/// <summary>Scans a publish folder for forbidden binaries and lists its native code.</summary>
public static class ArtifactScanner
{
    /// <summary>
    /// Scans every file under <paramref name="directory"/>. A file is forbidden if its name matches
    /// the list, ignoring case, in any subfolder. A file is native if it is a PE image without CLI
    /// metadata. Paths are relative, use <c>/</c> and are sorted.
    /// </summary>
    /// <param name="directory">The publish folder.</param>
    /// <param name="forbiddenFileNames">File names that must never ship.</param>
    public static ArtifactScanResult Scan(string directory, IReadOnlyCollection<string> forbiddenFileNames)
    {
        var forbidden = new HashSet<string>(forbiddenFileNames, StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        var native = new List<string>();

        foreach (var path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var relative = Relative(directory, path);
            if (forbidden.Contains(Path.GetFileName(path)))
            {
                found.Add(relative);
            }

            if (IsNativeImage(path))
            {
                native.Add(relative);
            }
        }

        found.Sort(StringComparer.OrdinalIgnoreCase);
        native.Sort(StringComparer.OrdinalIgnoreCase);
        return new ArtifactScanResult(found, native);
    }

    /// <summary>
    /// Finds publish files whose bytes match a file in one of the packages, whatever either is
    /// called: proof that a build-only package left nothing in the publish folder. Empty files are
    /// skipped, since NuGet's <c>_._</c> placeholders match any empty file. Throws
    /// <see cref="DirectoryNotFoundException"/> when a package isn't in the packages folder, since
    /// then nothing is proven.
    /// </summary>
    /// <param name="directory">The publish folder.</param>
    /// <param name="packages">The build-only packages.</param>
    /// <param name="packagesRoot">The global packages folder that holds them.</param>
    public static IReadOnlyList<PackageFileMatch> FindPackageFiles(string directory, IReadOnlyCollection<PackageRef> packages, string packagesRoot)
    {
        ArgumentNullException.ThrowIfNull(packages);

        // Hash only files whose size some publish file shares; most package files are never read.
        var publishFiles = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => new FileInfo(path))
            .Where(file => file.Length > 0)
            .ToLookup(file => file.Length);
        var publishHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var matches = new List<PackageFileMatch>();

        foreach (var package in packages)
        {
            var folder = NuspecReader.PackageFolder(package, packagesRoot);
            if (!Directory.Exists(folder))
            {
                throw new DirectoryNotFoundException($"{package.Id} {package.Version} isn't in {packagesRoot}; restore first.");
            }

            foreach (var packageFile in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(path => new FileInfo(path)))
            {
                if (packageFile.Length == 0 || !publishFiles.Contains(packageFile.Length))
                {
                    continue;
                }

                var packageHash = Hash(packageFile.FullName);
                foreach (var publishFile in publishFiles[packageFile.Length])
                {
                    if (!publishHashes.TryGetValue(publishFile.FullName, out var publishHash))
                    {
                        publishHash = Hash(publishFile.FullName);
                        publishHashes.Add(publishFile.FullName, publishHash);
                    }

                    if (publishHash == packageHash)
                    {
                        matches.Add(new PackageFileMatch(Relative(directory, publishFile.FullName), package, Relative(folder, packageFile.FullName)));
                    }
                }
            }
        }

        return matches
            .OrderBy(match => match.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(match => match.PackageFile, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The number of files in a package's folder, for the log.</summary>
    /// <param name="package">The package.</param>
    /// <param name="packagesRoot">The global packages folder that holds it.</param>
    public static int CountPackageFiles(PackageRef package, string packagesRoot) =>
        Directory.EnumerateFiles(NuspecReader.PackageFolder(package, packagesRoot), "*", SearchOption.AllDirectories).Count();

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static bool IsNativeImage(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length < 2 || stream.ReadByte() != 'M' || stream.ReadByte() != 'Z')
        {
            return false;
        }

        stream.Position = 0;
        try
        {
            using var reader = new PEReader(stream, PEStreamOptions.LeaveOpen);
            return !reader.HasMetadata;
        }
        catch (BadImageFormatException)
        {
            // An MZ file whose PE headers don't parse is still executable code to someone; list it
            // as native so it gets a human look rather than slipping through.
            return true;
        }
    }
}
