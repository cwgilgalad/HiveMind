#Requires -Version 5.1
<#
.SYNOPSIS
    Builds a release catalog (.cat) that lists the SHA-256 hash of every file in a publish folder.

.DESCRIPTION
    Run it after the binaries are signed: signing changes a file, and a catalog built earlier would
    no longer match it.

    The script deletes any old catalog of that name in -Directory, so it's safe to run again. It then
    writes a catalog definition (CDF) with CatalogVersion=2 and HashAlgorithms=SHA256 to the temp
    folder, outside -Directory, listing every file under -Directory except the catalog. Each file is
    labelled with its path relative to -Directory, because the same file name can appear in more than
    one subfolder, and is keyed by its hash. makecat.exe, found with Find-WindowsSdkTool.ps1, then
    writes the catalog into -Directory, and the CDF is deleted.

    The catalog is unsigned; sign it with signtool afterwards. The script fails unless makecat exits
    with 0 and the catalog exists. It writes only the catalog's full path to the pipeline. It runs on
    Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER Directory
    The publish folder to catalog.

.PARAMETER CatalogName
    The catalog's file name. Defaults to HiveMind.cat.

.EXAMPLE
    $catalog = & eng\signing\New-ReleaseCatalog.ps1 -Directory artifacts\publish\win-x64
#>
[CmdletBinding()]
[OutputType([string])]
param(
    [Parameter(Mandatory)]
    [string] $Directory,

    [ValidatePattern('^[^\\/:*?"<>|]+\.cat$')]
    [string] $CatalogName = 'HiveMind.cat'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Runs a native program and returns its exit code and output lines. Error output is captured as
# text, so that Windows PowerShell 5.1 cannot turn it into a terminating error.
function Invoke-NativeTool {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList
    )
    $ErrorActionPreference = 'Continue'
    $lines = @(& $FilePath @ArgumentList 2>&1 | ForEach-Object { "$_" })
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = $lines }
}

if (-not (Test-Path -LiteralPath $Directory -PathType Container)) {
    throw "The folder $Directory doesn't exist."
}
$root = (Resolve-Path -LiteralPath $Directory).ProviderPath.TrimEnd('\')
$prefix = "$root\"
$catalogPath = Join-Path $root $CatalogName

if (Test-Path -LiteralPath $catalogPath) {
    Write-Host "Deleting the old $catalogPath."
    Remove-Item -LiteralPath $catalogPath -Force
}

$files = @(Get-ChildItem -LiteralPath $root -Recurse -File -Force |
        Where-Object { $_.FullName -ne $catalogPath } |
        Sort-Object -Property FullName)
if ($files.Count -eq 0) {
    throw "$root has no files to catalog."
}

$cdf = New-Object System.Text.StringBuilder
[void] $cdf.AppendLine('[CatalogHeader]')
[void] $cdf.AppendLine("Name=$CatalogName")
[void] $cdf.AppendLine("ResultDir=$root")
[void] $cdf.AppendLine('PublicVersion=0x00000001')
[void] $cdf.AppendLine('EncodingType=0x00010001')
[void] $cdf.AppendLine('CatalogVersion=2')
[void] $cdf.AppendLine('HashAlgorithms=SHA256')
[void] $cdf.AppendLine('')
[void] $cdf.AppendLine('[CatalogFiles]')
foreach ($file in $files) {
    if (-not $file.FullName.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "$($file.FullName) is not under $root."
    }
    $label = $file.FullName.Substring($prefix.Length)
    [void] $cdf.AppendLine("<HASH>$label=$($file.FullName)")
}

# makecat reads the CDF as UTF-8, whatever the system code page, and doesn't recognise the
# [CatalogHeader] section after a byte order mark (UTF-8 or UTF-16). So: UTF-8 without one.
$cdfPath = Join-Path ([System.IO.Path]::GetTempPath()) ("HiveMind-{0}.cdf" -f [guid]::NewGuid().ToString('N'))
$makecat = & (Join-Path $PSScriptRoot 'Find-WindowsSdkTool.ps1') -Name makecat.exe
try {
    [System.IO.File]::WriteAllText($cdfPath, $cdf.ToString(), (New-Object System.Text.UTF8Encoding -ArgumentList $false))
    Write-Host "Cataloging $($files.Count) file(s) under $root."
    $run = Invoke-NativeTool -FilePath $makecat -ArgumentList '-v', '-r', $cdfPath
}
finally {
    Remove-Item -LiteralPath $cdfPath -Force -ErrorAction SilentlyContinue
}

$run.Output | ForEach-Object { Write-Verbose $_ }
if ($run.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $catalogPath -PathType Leaf)) {
    $run.Output | ForEach-Object { Write-Host $_ }
    if (Test-Path -LiteralPath $catalogPath) {
        Remove-Item -LiteralPath $catalogPath -Force
    }
    throw "makecat failed (exit code $($run.ExitCode)); no catalog was created at $catalogPath."
}

Write-Host "Created $catalogPath listing $($files.Count) file(s)."
$catalogPath
