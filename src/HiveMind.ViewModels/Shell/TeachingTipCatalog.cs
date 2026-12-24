namespace HiveMind.ViewModels.Shell;

/// <summary>A teaching tip: a short hint shown once beside the control it explains (UX-04).</summary>
/// <param name="Id">Names the tip in the settings, which keep the tips already shown.</param>
/// <param name="TitleKey">The <c>.resw</c> key of its title.</param>
/// <param name="BodyKey">The <c>.resw</c> key of its text.</param>
/// <param name="Target">The name of the control it points at.</param>
public sealed record TeachingTip(string Id, string TitleKey, string BodyKey, string Target);

/// <summary>Every teaching tip, in the order they are shown.</summary>
public static class TeachingTipCatalog
{
    /// <summary>The tips; M1 has one.</summary>
    public static IReadOnlyList<TeachingTip> All { get; } = Array.AsReadOnly<TeachingTip>(
    [
        new("inspector", "Tip_Inspector_Title", "Tip_Inspector_Body", "InspectorToggle"),
    ]);
}
