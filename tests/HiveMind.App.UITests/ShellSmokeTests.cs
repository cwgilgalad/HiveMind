using System.Diagnostics;
using FlaUI.Core;
using FlaUI.UIA3;

namespace HiveMind.App.UITests;

public sealed class ShellSmokeTests
{
    [Fact]
    public void Shell_Launches_ShowsWindowTitledHiveMind_AndClosesCleanly()
    {
        var folder = PublishFolder.Path;
        Assert.SkipUnless(OperatingSystem.IsWindows() && folder is not null, $"Windows only, with {PublishFolder.Variable} set");

        var start = new ProcessStartInfo(Path.Combine(folder, "HiveMind.exe")) { WorkingDirectory = folder };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("HiveMind.exe did not start.");
        try
        {
            // By id: FlaUI disposes the Process object it is given, and this test still needs its own.
            using var app = AppSession.WhileRunning(process, () => Application.Attach(process.Id));
            using var automation = new UIA3Automation();

            var window = AppSession.WhileRunning(process, () => app.GetMainWindow(automation, TimeSpan.FromSeconds(30)));
            Assert.True(window is not null, "HiveMind.exe showed no main window within 30 s.");
            Assert.Equal("HiveMind", window.Title);

            window.Close();
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)), "HiveMind.exe was still running 10 s after its window closed.");
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
