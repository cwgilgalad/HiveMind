#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the licence gate (spec section 8.3): package licences and the third-party notices, the
    forbidden-binary and build-only scans of each publish folder, and CycloneDX SBOMs.

.DESCRIPTION
    1. check-packages reads the restore closure of the five shipped projects (src\HiveMind.App,
       HiveMind.Broker, HiveMind.Core, HiveMind.Interop and HiveMind.ViewModels: each
       obj\project.assets.json), checks every package's licence against eng\licenses\allowed.json
       and the reviewed overrides in eng\licenses\overrides.json, and writes
       <OutputDirectory>\THIRD-PARTY-NOTICES.md.
       benchmarks\, tests\ and tools\ are dev-only and never ship, so they aren't checked (R66).
    2. check-artifacts scans each publish folder. It fails on a file named in
       eng\licenses\forbidden-binaries.txt, and on a file with the same bytes as any file in a
       package whose override licence is LicenseRef-Microsoft-Windows-SDK: those packages are
       build time only and must leave nothing in a publish folder (R41). It prints the folder's
       native binaries.
    3. The CycloneDX tool pinned in .config\dotnet-tools.json writes a JSON SBOM for HiveMind.App
       and HiveMind.Broker into <OutputDirectory>\sbom. It reads the restored assets files: it runs
       no restore and looks up no licences on GitHub.

    The solution must be restored, and the publish folders published, first. Every check runs, and
    the script then exits with a non-zero code if any of them failed.

.PARAMETER PublishDirectory
    One or more publish folders to scan, such as artifacts\publish\win-x64. Under pwsh -File, which
    passes every argument as a string, give several as one comma-separated argument.

.PARAMETER OutputDirectory
    Where THIRD-PARTY-NOTICES.md and the sbom folder go. Defaults to artifacts.

.PARAMETER Configuration
    The configuration to build the gate tool in: Release (the default) or Debug.

.PARAMETER Version
    The version the SBOMs record. Defaults to the app project's MSBuild Version property.

.EXAMPLE
    ./eng/Invoke-LicenseGate.ps1 -PublishDirectory artifacts/publish/win-x64, artifacts/publish/win-arm64

.EXAMPLE
    pwsh -File eng\Invoke-LicenseGate.ps1 -PublishDirectory artifacts\publish\win-x64,artifacts\publish\win-arm64
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)]
    [string[]] $PublishDirectory,

    [string] $OutputDirectory = 'artifacts',

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',

    [string] $Version
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = Split-Path -Parent $PSScriptRoot
$Output = [System.IO.Path]::GetFullPath($OutputDirectory, (Get-Location).Path)
$PublishDirectory = @($PublishDirectory | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$Licenses = Join-Path $RepoRoot 'eng\licenses'
$Allowed = Join-Path $Licenses 'allowed.json'
$Overrides = Join-Path $Licenses 'overrides.json'
$Forbidden = Join-Path $Licenses 'forbidden-binaries.txt'
$Gate = Join-Path $RepoRoot 'tools\HiveMind.LicenseGate\HiveMind.LicenseGate.csproj'
$GateRun = @('run', '--project', $Gate, '-c', $Configuration, '--no-build', '--')
$ShippedProjects = @('HiveMind.App', 'HiveMind.Broker', 'HiveMind.Core', 'HiveMind.Interop', 'HiveMind.ViewModels')
$SbomProjects = @('HiveMind.App', 'HiveMind.Broker')
$BuildOnlyLicense = 'LicenseRef-Microsoft-Windows-SDK'
$Failures = [System.Collections.Generic.List[string]]::new()

New-Item -ItemType Directory -Force -Path $Output | Out-Null

Write-Host "Building the licence gate ($Configuration)"
& dotnet build $Gate -c $Configuration --no-restore --nologo
if ($LASTEXITCODE -ne 0) { throw "Building the licence gate failed with exit code $LASTEXITCODE." }

# 1. Package licences and the notices. A stale notices file from an earlier run never survives.
$Notices = Join-Path $Output 'THIRD-PARTY-NOTICES.md'
Remove-Item -LiteralPath $Notices -Force -ErrorAction SilentlyContinue
$Assets = foreach ($Project in $ShippedProjects) {
    $Path = Join-Path $RepoRoot "src\$Project\obj\project.assets.json"
    if (-not (Test-Path -LiteralPath $Path)) { throw "$Path is missing; restore the solution first." }
    $Path
}
& dotnet @GateRun check-packages --assets @Assets --allowed $Allowed --overrides $Overrides --notices $Notices
if ($LASTEXITCODE -ne 0) { $Failures.Add("check-packages (exit code $LASTEXITCODE)") }

# 2. Each publish folder: forbidden binaries, build-only package files, and the native list.
foreach ($Directory in $PublishDirectory) {
    $Folder = [System.IO.Path]::GetFullPath($Directory, (Get-Location).Path)
    & dotnet @GateRun check-artifacts --dir $Folder --forbidden $Forbidden --overrides $Overrides --build-only-license $BuildOnlyLicense
    if ($LASTEXITCODE -ne 0) { $Failures.Add("check-artifacts $Directory (exit code $LASTEXITCODE)") }
}

# 3. The SBOMs, from the assets files the restore already wrote.
if (-not $Version) {
    $AppProject = Join-Path $RepoRoot 'src\HiveMind.App\HiveMind.App.csproj'
    $Version = "$(& dotnet msbuild $AppProject -getProperty:Version -p:Configuration=$Configuration)".Trim()
    if ($LASTEXITCODE -ne 0 -or -not $Version) { throw "Reading the app's version failed with exit code $LASTEXITCODE." }
}

& dotnet tool restore
if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed with exit code $LASTEXITCODE." }

$Sbom = Join-Path $Output 'sbom'
New-Item -ItemType Directory -Force -Path $Sbom | Out-Null
foreach ($Project in $SbomProjects) {
    $FileName = "$Project.cdx.json"
    $BomPath = Join-Path $Sbom $FileName
    Remove-Item -LiteralPath $BomPath -Force -ErrorAction SilentlyContinue
    $ProjectPath = Join-Path $RepoRoot "src\$Project\$Project.csproj"
    & dotnet tool run dotnet-CycloneDX -- $ProjectPath --output $Sbom --filename $FileName --output-format Json `
        --disable-package-restore --include-project-references --set-name $Project --set-version $Version
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $BomPath)) {
        $Failures.Add("CycloneDX $Project (exit code $LASTEXITCODE)")
        continue
    }

    $Bom = Get-Content -LiteralPath $BomPath -Raw | ConvertFrom-Json
    if ($Bom.bomFormat -ne 'CycloneDX' -or @($Bom.components).Count -eq 0) {
        $Failures.Add("CycloneDX $Project wrote no components")
        continue
    }

    Write-Host "${FileName}: CycloneDX $($Bom.specVersion), $(@($Bom.components).Count) components, $((Get-Item -LiteralPath $BomPath).Length) bytes"
}

if ($Failures.Count -gt 0) {
    throw "The licence gate failed: $($Failures -join '; ')."
}

Write-Host "The licence gate passed: $Notices, and SBOMs in $Sbom."
