namespace HiveMind.Interop.Platform;

/// <summary>Says whether this process runs with administrator rights.</summary>
public static class ElevationStatus
{
    /// <summary>True when this process is elevated.</summary>
    public static bool IsElevated() => Environment.IsPrivilegedProcess;
}
