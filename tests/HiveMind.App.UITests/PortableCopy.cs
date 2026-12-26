using HiveMind.App.UITests;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(PortableCopy))]

// Two windows would fight over the keyboard and, from one copy, over the journal.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace HiveMind.App.UITests;

/// <summary>
/// A portable copy of the published programs, made at the first start of a test run and deleted when
/// the run ends. HiveMind keeps its data inside the copy, so the tests write neither into the publish
/// folder (R57) nor into the user's own data.
/// </summary>
public sealed class PortableCopy : IDisposable
{
    private const string MarkerFileName = "HiveMind.portable";
    private const string DataFolderName = "HiveMind-data";

    private static readonly Lazy<string> _folder = new(Create);

    /// <summary>The copy's folder. The first call copies.</summary>
    internal static string Folder => _folder.Value;

    /// <summary>Whether HiveMind has put its data into the copy.</summary>
    internal static bool HasData =>
        Directory.Exists(DataFolder) && Directory.EnumerateDirectories(DataFolder, "journal", SearchOption.AllDirectories).Any();

    private static string DataFolder => Path.Combine(Folder, DataFolderName);

    /// <summary>Deletes what earlier starts of the copy kept.</summary>
    internal static void DeleteData()
    {
        if (Directory.Exists(DataFolder))
        {
            Directory.Delete(DataFolder, recursive: true);
        }
    }

    /// <summary>Deletes the copy, if there is one.</summary>
    public void Dispose()
    {
        if (_folder.IsValueCreated)
        {
            Directory.Delete(Folder, recursive: true);
        }
    }

    private static string Create()
    {
        var source = PublishFolder.Path ?? throw new InvalidOperationException($"{PublishFolder.Variable} isn't set.");
        var target = Directory.CreateTempSubdirectory("HiveMind-UI-").FullName;
        foreach (var folder in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, folder)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
        }

        File.WriteAllBytes(Path.Combine(target, MarkerFileName), []);
        return target;
    }
}
