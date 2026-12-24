using System.Reflection;

namespace HiveMind.Core;

/// <summary>The product name, the publisher and the version of this build.</summary>
public static class BuildInfo
{
    /// <summary>The product name.</summary>
    public const string ProductName = "HiveMind";

    /// <summary>
    /// The publisher, the same name as the <c>Company</c> in Directory.Build.props. It is not the name
    /// in a release's signature: SignPath Foundation signs for the projects in its program.
    /// </summary>
    public const string Publisher = "Varangian Forge";

    /// <summary>
    /// The informational version of this build, such as <c>0.0.0-dev+&lt;commit&gt;</c>, read from the
    /// assembly's <see cref="AssemblyInformationalVersionAttribute"/>. It is empty if the assembly has
    /// no such attribute.
    /// </summary>
    public static string InformationalVersion { get; } =
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? string.Empty;
}
