#Requires -Version 5.1
<#
.SYNOPSIS
    Defender gate scenario 02: runs HiveMind.Broker.exe --self-test elevated.

.DESCRIPTION
    Starts HiveMind.Broker.exe from -PublishDirectory with --self-test, through
    "Start-Process -Verb RunAs -Wait -PassThru", and exits with the broker's exit code: 0 when the
    self-test passes.

    The broker's manifest requires administrator rights, so Windows shows a UAC prompt unless the
    gate runs from an elevated session. The person running the gate answers it. Declining it makes
    Start-Process throw, which the gate counts as a failed scenario.

    Invoke-DefenderGate.ps1 runs this on the release VMs only. It runs on Windows PowerShell 5.1 and
    PowerShell 7.

.PARAMETER PublishDirectory
    The folder holding HiveMind.Broker.exe.
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)]
    [string] $PublishDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$broker = Join-Path $PublishDirectory 'HiveMind.Broker.exe'
if (-not (Test-Path -LiteralPath $broker -PathType Leaf)) { throw "$broker doesn't exist." }

Write-Host 'Starting HiveMind.Broker.exe --self-test elevated. Answer the UAC prompt if one appears.'
$process = Start-Process -FilePath $broker -ArgumentList '--self-test' -Verb RunAs -Wait -PassThru
if ($null -eq $process.ExitCode) { throw 'HiveMind.Broker.exe --self-test finished, but its exit code is unknown.' }
Write-Host "HiveMind.Broker.exe --self-test exited with $($process.ExitCode)."
exit $process.ExitCode
