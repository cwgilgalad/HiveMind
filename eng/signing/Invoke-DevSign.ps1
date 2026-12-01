#Requires -Version 5.1
<#
.SYNOPSIS
    Signs HiveMind's own programs and libraries in a publish folder with the dev certificate.

.DESCRIPTION
    Finds every file under -Directory, in any subfolder, named HiveMind.exe, HiveMind.*.exe,
    HiveMind.dll or HiveMind.*.dll, and signs them all with
    "signtool sign /fd SHA256 /sha1 <thumbprint>". Third-party files are left alone. There's no
    timestamp server, because the dev certificate is for local testing only.

    The certificate must be in Cert:\CurrentUser\My or Cert:\LocalMachine\My, in that order, with its
    private key. signtool searches the current user's store unless it's given /sm, so /sm is passed
    when the certificate is in the machine store. signtool comes from Find-WindowsSdkTool.ps1.

    The script fails before signing anything when the certificate isn't found or no file matches,
    and it fails when signtool returns any exit code other than 0. It writes nothing to the
    pipeline. It runs on Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER Directory
    The publish folder to sign in.

.PARAMETER Thumbprint
    The SHA-1 thumbprint of the dev certificate, as New-DevCertificate.ps1 writes it.

.EXAMPLE
    & eng\signing\Invoke-DevSign.ps1 -Directory artifacts\publish\win-x64 -Thumbprint $thumbprint
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Directory,

    [Parameter(Mandatory)]
    [ValidatePattern('^[0-9A-Fa-f]{40}$')]
    [string] $Thumbprint
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Windows PowerShell started from PowerShell 7 inherits PowerShell 7's module folders, finds that
# edition's Microsoft.PowerShell.Security first, fails to load it and has no Cert: drive. Loading this
# edition's own copy by path provides the drive in both editions.
Import-Module -Name (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1')

$FirstPartyPatterns = 'HiveMind.exe', 'HiveMind.*.exe', 'HiveMind.dll', 'HiveMind.*.dll'

# Runs a native program, echoes its output and returns its exit code. Error output is captured as
# text, so that Windows PowerShell 5.1 cannot turn it into a terminating error.
function Invoke-NativeTool {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList
    )
    $ErrorActionPreference = 'Continue'
    & $FilePath @ArgumentList 2>&1 | ForEach-Object { Write-Host "$_" }
    return $LASTEXITCODE
}

if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
    throw "The folder $Directory doesn't exist. Nothing was signed."
}
$root = (Resolve-Path -LiteralPath $Directory).ProviderPath

$files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force |
        Where-Object {
            $name = $_.Name
            @($FirstPartyPatterns | Where-Object { $name -like $_ }).Count -gt 0
        } |
        Sort-Object -Property FullName |
        Select-Object -ExpandProperty FullName)
if ($files.Count -eq 0) {
    throw "No file under $root matches $($FirstPartyPatterns -join ', '). Nothing was signed."
}

$certificate = $null
$useMachineStore = $false
foreach ($location in 'CurrentUser', 'LocalMachine') {
    $path = "Cert:\$location\My\$Thumbprint"
    if (-not (Test-Path -LiteralPath $path)) {
        continue
    }
    $candidate = Get-Item -LiteralPath $path
    if ($candidate.HasPrivateKey) {
        $certificate = $candidate
        $useMachineStore = $location -eq 'LocalMachine'
        break
    }
    Write-Warning "$path has no private key, so it can't sign."
}
if (-not $certificate) {
    throw "No certificate with thumbprint $Thumbprint and its private key is in Cert:\CurrentUser\My or Cert:\LocalMachine\My. Run eng\signing\New-DevCertificate.ps1 first. Nothing was signed."
}

$signtool = & (Join-Path $PSScriptRoot 'Find-WindowsSdkTool.ps1') -Name signtool.exe
$arguments = @('sign', '/fd', 'SHA256', '/sha1', $Thumbprint)
if ($useMachineStore) {
    $arguments += '/sm'
}

Write-Host "Signing $($files.Count) file(s) under $root with $($certificate.Subject) ($Thumbprint):"
foreach ($file in $files) {
    Write-Host "  $($file.Substring($root.TrimEnd('\').Length + 1))"
}
$exitCode = Invoke-NativeTool -FilePath $signtool -ArgumentList ($arguments + $files)
if ($exitCode -ne 0) {
    throw "signtool sign failed with exit code $exitCode."
}
