using System.Text.Json;

namespace HiveMind.LicenseGate;

/// <summary>A NuGet package and its exact version.</summary>
/// <param name="Id">The package ID, as the assets file spells it.</param>
/// <param name="Version">The resolved version.</param>
public sealed record PackageRef(string Id, string Version);

/// <summary>Reads the packages a project's restore resolved.</summary>
public static class AssetsReader
{
    /// <summary>
    /// Returns every package in the <c>libraries</c> section of an <c>obj/project.assets.json</c>
    /// file. Project references (type <c>project</c>) are left out.
    /// </summary>
    /// <param name="assetsJsonPath">The path of the assets file.</param>
    public static IReadOnlySet<PackageRef> ReadPackages(string assetsJsonPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(assetsJsonPath));
        if (!document.RootElement.TryGetProperty("libraries", out var libraries) || libraries.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"{assetsJsonPath} has no libraries section.");
        }

        var packages = new HashSet<PackageRef>();
        foreach (var library in libraries.EnumerateObject())
        {
            if (!library.Value.TryGetProperty("type", out var type) || type.GetString() != "package")
            {
                continue;
            }

            // Library keys are "Id/Version".
            var separator = library.Name.IndexOf('/', StringComparison.Ordinal);
            if (separator <= 0 || separator == library.Name.Length - 1)
            {
                throw new InvalidDataException($"{assetsJsonPath}: library '{library.Name}' isn't of the form Id/Version.");
            }

            packages.Add(new PackageRef(library.Name[..separator], library.Name[(separator + 1)..]));
        }

        return packages;
    }
}
