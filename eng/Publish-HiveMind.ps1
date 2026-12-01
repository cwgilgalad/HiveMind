#Requires -Version 7.0
<#
.SYNOPSIS
    Publishes the HiveMind shell (HiveMind.exe) and the elevated broker (HiveMind.Broker.exe),
    self-contained, into one folder.

.DESCRIPTION
    Runs "dotnet publish" for src\HiveMind.Broker and then src\HiveMind.App with the given runtime
    identifier and configuration. Both programs land in -OutputDirectory, next to each other. The
    app goes second, so its copies of the shared HiveMind assemblies replace the broker's. Both
    projects publish ReadyToRun, so the folder holds one precompiled copy of each.

    Each project is restored first, in locked mode, without a runtime identifier: its
    RuntimeIdentifiers property already covers win-x64 and win-arm64, and a restore given -r would
    pass the identifier on to the referenced libraries, whose lock files have no runtime section.
    Locked mode fails, rather than rewriting packages.lock.json, when a lock file is out of date.
    The publish itself then runs with --no-restore.

    The script exits with a non-zero code when either publish fails.

.PARAMETER RuntimeIdentifier
    win-x64 or win-arm64.

.PARAMETER OutputDirectory
    The folder to publish into. It is created if it doesn't exist.

.PARAMETER Configuration
    Release (the default) or Debug.

.EXAMPLE
    pwsh -File eng\Publish-HiveMind.ps1 -RuntimeIdentifier win-x64 -OutputDirectory artifacts\publish\win-x64
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string] $RuntimeIdentifier,

    [Parameter(Mandatory)]
    [string] $OutputDirectory,

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Output = [System.IO.Path]::GetFullPath($OutputDirectory, (Get-Location).Path)

$Projects = @(
    'src\HiveMind.Broker\HiveMind.Broker.csproj'
    'src\HiveMind.App\HiveMind.App.csproj'
)

foreach ($Project in $Projects) {
    $ProjectPath = Join-Path $RepoRoot $Project
    Write-Host "Restoring $Project"
    & dotnet restore $ProjectPath --locked-mode
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet restore failed for $Project with exit code $LASTEXITCODE."
    }

    Write-Host "Publishing $Project ($RuntimeIdentifier, $Configuration) to $Output"
    & dotnet publish $ProjectPath `
        --no-restore `
        --configuration $Configuration `
        --runtime $RuntimeIdentifier `
        --self-contained `
        --output $Output
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for $Project with exit code $LASTEXITCODE."
    }
}

Write-Host "Published HiveMind ($RuntimeIdentifier) to $Output"
