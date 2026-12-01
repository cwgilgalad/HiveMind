using System.Xml;
using System.Xml.Linq;

namespace HiveMind.LicenseGate;

/// <summary>What a package's nuspec says about its license.</summary>
/// <param name="Package">The package.</param>
/// <param name="Expression">
/// The SPDX expression from <c>&lt;license type="expression"&gt;</c>, or <see langword="null"/>
/// when the nuspec declares a license file, or only a URL, instead.
/// </param>
/// <param name="LicenseUrl">The nuspec's <c>licenseUrl</c>, if any.</param>
/// <param name="ProjectUrl">The nuspec's <c>projectUrl</c>, if any.</param>
public sealed record PackageLicense(PackageRef Package, string? Expression, string? LicenseUrl, string? ProjectUrl);

/// <summary>Reads license metadata from the nuspec files in a NuGet global packages folder.</summary>
public static class NuspecReader
{
    /// <summary>
    /// Reads <c>&lt;root&gt;/&lt;id&gt;/&lt;version&gt;/&lt;id&gt;.nuspec</c>, with the ID and the
    /// version in lower case, as NuGet lays the folder out.
    /// </summary>
    /// <param name="package">The package to read.</param>
    /// <param name="packagesRoot">The global packages folder, such as <c>~/.nuget/packages</c>.</param>
    public static PackageLicense Read(PackageRef package, string packagesRoot)
    {
        ArgumentNullException.ThrowIfNull(package);
        var path = Path.Combine(PackageFolder(package, packagesRoot), LowerCase(package.Id) + ".nuspec");

        XDocument document;
        using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
        {
            document = XDocument.Load(reader);
        }

        var metadata = document.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "metadata")
            ?? throw new InvalidDataException($"{path} has no metadata element.");

        var license = Element(metadata, "license");
        var expression = license is not null && (string?)license.Attribute("type") == "expression" ? Text(license) : null;
        return new PackageLicense(package, expression, Text(Element(metadata, "licenseUrl")), Text(Element(metadata, "projectUrl")));
    }

    /// <summary>The package's folder: <c>&lt;root&gt;/&lt;id&gt;/&lt;version&gt;</c>, both in lower case.</summary>
    /// <param name="package">The package.</param>
    /// <param name="packagesRoot">The global packages folder.</param>
    internal static string PackageFolder(PackageRef package, string packagesRoot) =>
        Path.Combine(packagesRoot, LowerCase(package.Id), LowerCase(package.Version));

    // NuGet names the folders in lower case; ToLowerInvariant follows that layout, it isn't a comparison.
#pragma warning disable CA1308
    private static string LowerCase(string text) => text.ToLowerInvariant();
#pragma warning restore CA1308

    // Nuspec files use several schema namespaces, so elements are matched by local name.
    private static XElement? Element(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(element => element.Name.LocalName == name);

    private static string? Text(XElement? element) =>
        element?.Value.Trim() is { Length: > 0 } text ? text : null;
}
