#Requires -Version 5.1
<#
.SYNOPSIS
    Defender gate scenario 01: starts HiveMind.exe, waits for its main window and closes it.

.DESCRIPTION
    Starts HiveMind.exe from -PublishDirectory, with that folder as its working directory, the way
    a person starts it. Polls for its main window for up to 30 s, asks the window to close
    (CloseMainWindow), and waits up to 10 s for the process to exit. The script then exits with the
    process's exit code.

    It never leaves the process running. It kills the process and exits with 1 when no window
    appears within 30 s, or when the process is still running 10 s after the close request. A
    process that exits before showing a window ends the scenario with its exit code, or with 1 when
    that code is 0.

    Invoke-DefenderGate.ps1 runs this on the release VMs only. It runs on Windows PowerShell 5.1 and
    PowerShell 7.

.PARAMETER PublishDirectory
    The folder holding HiveMind.exe.
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)]
    [string] $PublishDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$app = Join-Path $PublishDirectory 'HiveMind.exe'
if (-not (Test-Path -LiteralPath $app -PathType Leaf)) { throw "$app doesn't exist." }

$start = New-Object -TypeName System.Diagnostics.ProcessStartInfo -ArgumentList $app
$start.WorkingDirectory = $PublishDirectory
$start.UseShellExecute = $false
$process = [System.Diagnostics.Process]::Start($start)
try {
    $deadline = [datetime]::UtcNow.AddSeconds(30)
    $process.Refresh()
    while (-not $process.HasExited -and $process.MainWindowHandle -eq [IntPtr]::Zero -and [datetime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $process.Refresh()
    }

    if ($process.HasExited) {
        Write-Host "HiveMind.exe exited with $($process.ExitCode) before it showed a window."
        if ($process.ExitCode -eq 0) { exit 1 }
        exit $process.ExitCode
    }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
        Write-Host 'HiveMind.exe showed no main window within 30 s, so it was stopped.'
        exit 1
    }

    Write-Host 'HiveMind.exe showed its main window. Closing it.'
    [void] $process.CloseMainWindow()
    if (-not $process.WaitForExit(10000)) {
        Write-Host 'HiveMind.exe was still running 10 s after its window was asked to close, so it was stopped.'
        exit 1
    }
    Write-Host "HiveMind.exe exited with $($process.ExitCode)."
    exit $process.ExitCode
}
finally {
    if (-not $process.HasExited) {
        $process.Kill()
        [void] $process.WaitForExit(10000)
    }
    $process.Dispose()
}
