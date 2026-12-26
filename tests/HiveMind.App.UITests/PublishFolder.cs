namespace HiveMind.App.UITests;

/// <summary>The folder eng/Publish-HiveMind.ps1 published the programs into.</summary>
internal static class PublishFolder
{
    /// <summary>The environment variable that names the folder.</summary>
    public const string Variable = "HIVEMIND_PUBLISH_DIR";

    /// <summary>The folder, or <see langword="null"/> when the variable isn't set.</summary>
    public static string? Path =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? path : null;

    /// <summary>Skips the test that calls it when there is no published program to run.</summary>
    public static void SkipUnlessSet() =>
        Assert.SkipUnless(OperatingSystem.IsWindows() && Path is not null, $"Windows only, with {Variable} set");
}
