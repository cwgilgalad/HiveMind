using HiveMind.Interop;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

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
        Application.Start(static callbackParams =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }
}
