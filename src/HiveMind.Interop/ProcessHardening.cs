using Windows.Win32;
using Windows.Win32.System.LibraryLoader;

namespace HiveMind.Interop;

/// <summary>
/// Process-wide hardening that every HiveMind executable applies first thing at startup (spec
/// section 8.2).
/// </summary>
public static class ProcessHardening
{
    /// <summary>
    /// Limits DLL search to System32 and the application folder, so a DLL planted in the current
    /// directory or on <c>PATH</c> is never loaded by name. The app folder stays in, because the app
    /// loads its own signed DLLs from there (decision R39). Calling it again is harmless.
    /// </summary>
    /// <returns><see langword="true"/> when Windows accepted the setting.</returns>
    public static bool Apply() =>
        PInvoke.SetDefaultDllDirectories(
            LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_SYSTEM32 | LOAD_LIBRARY_FLAGS.LOAD_LIBRARY_SEARCH_APPLICATION_DIR);
}
