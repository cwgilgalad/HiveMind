using System.Diagnostics;
using System.Security.Principal;

namespace HiveMind.App.UITests;

public sealed class BrokerSmokeTests
{
    [Fact]
    public void Broker_SelfTest_ExitsZero()
    {
        var folder = PublishFolder.Path;
        Assert.SkipUnless(OperatingSystem.IsWindows() && folder is not null, $"Windows only, with {PublishFolder.Variable} set");

        // The broker's manifest requires administrator, so an unelevated test can't start it (and
        // must never raise a UAC prompt). GitHub's Windows runners are elevated.
        using var identity = WindowsIdentity.GetCurrent();
        Assert.SkipUnless(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator), "Needs an elevated process");

        var start = new ProcessStartInfo(Path.Combine(folder, "HiveMind.Broker.exe")) { WorkingDirectory = folder };
        start.ArgumentList.Add("--self-test");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("HiveMind.Broker.exe did not start.");
        try
        {
            Assert.True(process.WaitForExit(TimeSpan.FromSeconds(10)), "HiveMind.Broker.exe --self-test was still running after 10 s.");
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
