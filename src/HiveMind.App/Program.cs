using HiveMind.Interop;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;

namespace HiveMind.App;

/// <summary>
/// The entry point of the shell. It replaces the XAML-generated Main (DISABLE_XAML_GENERATED_MAIN)
/// so the DLL search hardening runs before anything else.
/// </summary>
internal static class Program
{
    private const int HardeningFailedExitCode = 3;

    [STAThread]
    private static int Main()
    {
        if (!ProcessHardening.Apply())
        {
            return HardeningFailedExitCode;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        LoadResourceComponent();
        Application.Start(static callbackParams =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    /// <summary>
    /// Loads the Windows App SDK's resource component (Microsoft.Windows.ApplicationModel.Resources.dll)
    /// before XAML starts, so XAML can still activate it once the DLL search is hardened.
    /// </summary>
    /// <remarks>
    /// From Windows 11 24H1 on (the Windows App SDK's name for build 26100, which ships as Windows 11 24H2 and
    /// Windows Server 2025), the Windows App SDK leaves the activation of its WinRT classes to Windows,
    /// and Windows loads a component by the bare file name in the app manifest, with
    /// LOAD_WITH_ALTERED_SEARCH_PATH. After ProcessHardening.Apply() that load fails
    /// (ERROR_INVALID_PARAMETER) as soon as the component needs a system DLL that isn't loaded yet, because
    /// no altered search path can be built from a bare name. XAML activates the resource manager that way
    /// while it starts; the component needs bcp47mrm.dll, so the activation fails, XAML can't read its
    /// compiled markup, and the shell fails fast (0xC000027B). Reading one of the component's statics here
    /// goes through C#/WinRT, which loads the component by its full path in the app folder, with its
    /// dependencies, when the Windows activation fails. XAML's own activation then finds it loaded.
    /// C#/WinRT rescues Microsoft.UI.Xaml.dll the same way inside Application.Start. On earlier Windows
    /// versions the Windows App SDK activates the class itself, from the full paths that the DLL redirection
    /// in the project file writes, and this read only loads the component a moment early.
    /// </remarks>
    private static void LoadResourceComponent() => _ = KnownResourceQualifierName.Language;
}
