#Requires -Version 7.0
<#
.SYNOPSIS
    Stops a release while any OWNER-TODO marker is left in the repository (rulings R44 and R74).

.DESCRIPTION
    An OWNER-TODO marker is an HTML comment that opens with OWNER-TODO: the comment opener, optional
    white space, then the word. It marks text only the owner can supply, such as a contact address.
    The bare word isn't matched, because the threat model and the decision log name the rule in
    prose. This script spells the marker as a regular expression, so its own text never matches.

    In a git work tree the script reads only the tracked files under -Root (git ls-files), so build
    output and ignored files don't count. Outside one, such as a test folder, it reads every file
    under -Root.

    When it finds a marker, it writes one line per marker to stderr, as <path>:<line>: <text>, after
    a line saying the release is refused, and exits with 1. Otherwise it writes how many files it
    read and exits with 0. The release workflow's build job runs it first, in dry runs too, and CI's
    "Check the OWNER-TODO guard" step tests both outcomes.

.PARAMETER Root
    The folder to check, such as the repository root.

.EXAMPLE
    pwsh -File eng/release/Assert-NoOwnerTodo.ps1 -Root .
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)]
    [string] $Root
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Marker = [regex]::new('<!--\s*OWNER-TODO', [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
$RootPath = (Resolve-Path -LiteralPath $Root).ProviderPath.TrimEnd('\', '/')

$ErrorActionPreference = 'Continue'
$inside = "$(& git -C $RootPath rev-parse --is-inside-work-tree 2>$null)".Trim()
$ErrorActionPreference = 'Stop'

if ($inside -eq 'true') {
    # git writes paths in UTF-8; read them that way, so no file name is mangled and skipped.
    $PreviousEncoding = [Console]::OutputEncoding
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
    try {
        $listing = @(& git -C $RootPath ls-files -z)
        $exitCode = $LASTEXITCODE
    }
    finally {
        [Console]::OutputEncoding = $PreviousEncoding
    }
    if ($exitCode -ne 0) { throw "git ls-files failed in $RootPath with exit code $exitCode." }
    $Files = @(($listing -join "`n").Split([char] 0, [System.StringSplitOptions]::RemoveEmptyEntries) |
        ForEach-Object { Join-Path $RootPath $_ })
    $Missing = @($Files | Where-Object { -not (Test-Path -LiteralPath $_) })
    if ($Missing.Count -gt 0) { throw "Tracked file(s) missing from the work tree, so they can't be checked: $($Missing -join ', ')" }
    $Files = @($Files | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
    $Kind = 'tracked file(s)'
}
else {
    $Files = @(Get-ChildItem -LiteralPath $RootPath -Recurse -File -Force | ForEach-Object FullName)
    $Kind = 'file(s)'
}

$Found = [System.Collections.Generic.List[string]]::new()
foreach ($File in $Files) {
    $Number = 0
    foreach ($Line in [System.IO.File]::ReadLines($File)) {
        $Number++
        if ($Marker.IsMatch($Line)) {
            $Relative = [System.IO.Path]::GetRelativePath($RootPath, $File).Replace('\', '/')
            $Found.Add("${Relative}:${Number}: $($Line.Trim())")
        }
    }
}

if ($Found.Count -gt 0) {
    [Console]::Error.WriteLine("Found $($Found.Count) OWNER-TODO marker(s); refusing to release until the owner resolves them (R44):")
    foreach ($Entry in $Found) { [Console]::Error.WriteLine("  $Entry") }
    exit 1
}

Write-Host "No OWNER-TODO marker in $($Files.Count) $Kind under $RootPath."
exit 0
