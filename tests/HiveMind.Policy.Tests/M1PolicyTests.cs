using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HiveMind.Testing;

namespace HiveMind.Policy.Tests;

// M1 browses read-only. M2 replaces Interop_DeclaresNoRegistryWriteApi with its architecture test
// (only the change engine and the broker reference write declarations).
public sealed partial class M1PolicyTests
{
    [Fact] public void Interop_DeclaresNoRegistryWriteApi()
    {
        // Reads src/HiveMind.Interop/NativeMethods.txt and every [LibraryImport] in src/HiveMind.Interop/**/*.cs.
        string[] forbidden = ["RegSetValue", "RegSetKeyValue", "RegCreateKey", "RegDeleteKey", "RegDeleteValue",
            "RegDeleteTree", "RegRenameKey", "RegSetKeySecurity", "RegLoadKey", "RegUnLoadKey", "RegRestoreKey",
            "RegReplaceKey", "RegSaveKey", "NtSetValueKey", "NtCreateKey", "NtDeleteKey", "NtDeleteValueKey",
            "NtRenameKey", "NtLoadKey", "NtUnloadKey", "NtSetSecurityObject"];
        Assert.DoesNotContain(
            DeclaredEntryPoints(), e => forbidden.Any(f => e.StartsWith(f, StringComparison.OrdinalIgnoreCase)));
    }

    // Guards the scan above: if it stopped finding declarations, the test would pass on nothing.
    [Fact] public void Interop_EntryPointScan_SeesTheReadApis()
    {
        var entries = DeclaredEntryPoints().ToList();
        Assert.Contains("RegOpenKeyEx", entries);
        Assert.Contains("NtOpenKeyEx", entries);
        Assert.Contains("NtQueryValueKey", entries);
    }

    [Fact] public void LiveSource_OpensKeysWithReadAccessOnly()
    {
        // Reads src/HiveMind.Interop/Registry/*.cs. Whole tokens only (R121): ERROR_KEY_DELETED and
        // STATUS_KEY_DELETED stay allowed, because '_' is a word character.
        var rights = new Regex(@"\b(DELETE|KEY_WRITE|KEY_SET_VALUE|KEY_CREATE_SUB_KEY|KEY_ALL_ACCESS|"
            + @"WRITE_DAC|WRITE_OWNER|GENERIC_WRITE|GENERIC_ALL|MAXIMUM_ALLOWED)\b");
        Assert.NotEmpty(RegistrySourceFiles());
        Assert.DoesNotContain(RegistrySourceFiles(), f => rights.IsMatch(File.ReadAllText(f)));
    }

    // ViewModels hold every screen's logic and run on Linux: they reach the registry only through
    // Core's IRegistrySource, and WinUI stays in the App.
    [Fact] public void ViewModels_ReferencesNeitherInteropNorWinUI()
    {
        string[] forbidden = ["HiveMind.Interop", "Microsoft.WindowsAppSDK", "Microsoft.Windows.SDK.NET"];
        var dependencies = ViewModelsDependencies();
        Assert.DoesNotContain(dependencies, d => forbidden.Any(f => d.StartsWith(f, StringComparison.OrdinalIgnoreCase)));

        // Guards the scan above: the closure holds Core and the toolkit.
        Assert.Contains(dependencies, d => d.Equals("HiveMind.Core", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(dependencies, d => d.Equals("CommunityToolkit.Mvvm", StringComparison.OrdinalIgnoreCase));
    }

    // The names the ViewModels project depends on: its csproj's references, its tracked lock file's
    // closure, and project.assets.json's libraries and framework references once a restore has
    // written it (the Linux job runs these tests before it restores the project). Only those entries
    // are read: the assets file also lists every central package version in the repo, WinUI's among
    // them. A Windows target framework brings the Windows SDK projection, which appears only as a
    // framework reference and a download dependency, never in the lock file or the libraries.
    static HashSet<string> ViewModelsDependencies()
    {
        var project = RepoFiles.Path(Path.Combine("src", "HiveMind.ViewModels"));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var csproj = XDocument.Load(Path.Combine(project, "HiveMind.ViewModels.csproj"));
        foreach (var element in csproj.Descendants())
        {
            var include = (string?)element.Attribute("Include");
            if (include is not null && element.Name.LocalName is "PackageReference" or "FrameworkReference") names.Add(include);

            // ..\HiveMind.Core\HiveMind.Core.csproj stands for the project HiveMind.Core.
            if (include is not null && element.Name.LocalName is "ProjectReference")
                names.Add(Path.GetFileNameWithoutExtension(include.Replace('\\', '/')));

            if (element.Name.LocalName is "TargetFramework" or "TargetFrameworks"
                && element.Value.Contains("-windows", StringComparison.OrdinalIgnoreCase))
                names.Add("Microsoft.Windows.SDK.NET.Ref");
        }

        using (var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(project, "packages.lock.json"))))
        {
            foreach (var framework in lockFile.RootElement.GetProperty("dependencies").EnumerateObject())
            {
                foreach (var package in framework.Value.EnumerateObject()) names.Add(package.Name);
            }
        }

        var assets = Path.Combine(project, "obj", "project.assets.json");
        if (File.Exists(assets))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(assets));
            foreach (var library in document.RootElement.GetProperty("libraries").EnumerateObject())
            {
                names.Add(library.Name.Split('/')[0]);
            }

            foreach (var framework in document.RootElement.GetProperty("project").GetProperty("frameworks").EnumerateObject())
            {
                if (framework.Value.TryGetProperty("frameworkReferences", out var references))
                {
                    foreach (var reference in references.EnumerateObject()) names.Add(reference.Name);
                }

                if (framework.Value.TryGetProperty("downloadDependencies", out var downloads))
                {
                    foreach (var download in downloads.EnumerateArray()) names.Add(download.GetProperty("name").GetString()!);
                }
            }
        }

        return names;
    }

    static string[] RegistrySourceFiles() =>
        Directory.GetFiles(RepoFiles.Path(Path.Combine("src", "HiveMind.Interop", "Registry")), "*.cs");

    static IEnumerable<string> DeclaredEntryPoints()
    {
        foreach (var line in RepoFiles.ReadLines(Path.Combine("src", "HiveMind.Interop", "NativeMethods.txt")))
        {
            var name = line.Trim();
            if (name.Length > 0 && !name.StartsWith("//", StringComparison.Ordinal)) yield return name;
        }

        var interop = RepoFiles.Path(Path.Combine("src", "HiveMind.Interop"));
        foreach (var file in Directory.EnumerateFiles(interop, "*.cs", SearchOption.AllDirectories))
        {
            var segments = Path.GetRelativePath(interop, file).Split(Path.DirectorySeparatorChar);
            if (segments.Contains("obj") || segments.Contains("bin")) continue;
            foreach (Match import in LibraryImport().Matches(File.ReadAllText(file)))
            {
                var entryPoint = EntryPoint().Match(import.Groups["args"].Value);
                yield return entryPoint.Success ? entryPoint.Groups["name"].Value : import.Groups["name"].Value;
            }
        }
    }

    [GeneratedRegex(@"\[LibraryImport\((?<args>[^\]]*)\)\][^;{]*?\bpartial\s+[\w\*\?<>]+\s+(?<name>\w+)\s*\(")]
    private static partial Regex LibraryImport();

    [GeneratedRegex(@"EntryPoint\s*=\s*""(?<name>\w+)""")]
    private static partial Regex EntryPoint();
}
