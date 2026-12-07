using System.Text.RegularExpressions;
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
