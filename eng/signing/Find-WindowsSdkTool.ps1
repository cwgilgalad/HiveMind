#Requires -Version 5.1
<#
.SYNOPSIS
    Finds the newest x64 copy of a Windows SDK tool: signtool.exe or makecat.exe.

.DESCRIPTION
    Looks in each version folder under ${env:ProgramFiles(x86)}\Windows Kits\10\bin, such as
    10.0.26100.0, and returns the full path of the tool in the newest folder whose x64 subfolder
    actually has it. Older SDK folders can lack signtool.exe, so every folder is checked. Folder
    names are compared as versions; names that aren't versions (x64, arm64, ...) are skipped.

    The script writes only the path to the pipeline. It throws, naming the folder it searched, when
    no version folder has the tool. It runs on Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER Name
    The tool to find: signtool.exe or makecat.exe.

.EXAMPLE
    $signtool = & eng\signing\Find-WindowsSdkTool.ps1 -Name signtool.exe
#>
[CmdletBinding()]
[OutputType([string])]
param(
    [Parameter(Mandatory)]
    [ValidateSet('signtool.exe', 'makecat.exe')]
    [string] $Name
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$programFilesX86 = ${env:ProgramFiles(x86)}
if (-not $programFilesX86) {
    throw "$Name can't be found: the ProgramFiles(x86) environment variable isn't set."
}
$kitsBin = Join-Path $programFilesX86 'Windows Kits\10\bin'

$newest = $null
if (Test-Path -LiteralPath $kitsBin -PathType Container) {
    $candidates = foreach ($folder in Get-ChildItem -LiteralPath $kitsBin -Directory) {
        $version = $null
        if ([version]::TryParse($folder.Name, [ref] $version)) {
            $tool = Join-Path $folder.FullName "x64\$Name"
            if (Test-Path -LiteralPath $tool -PathType Leaf) {
                [pscustomobject]@{ Version = $version; Path = $tool }
            }
        }
    }
    $newest = $candidates | Sort-Object -Property Version -Descending | Select-Object -First 1
}

if (-not $newest) {
    throw "$Name was not found in any version folder under $kitsBin (looked for <version>\x64\$Name). Install the Windows SDK."
}

Write-Verbose "Using $Name from Windows SDK $($newest.Version)."
$newest.Path
