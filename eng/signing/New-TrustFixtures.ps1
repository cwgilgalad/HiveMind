#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the signed files that the PeerVerifier tests run against (HIVEMIND_TRUST_FIXTURES).

.DESCRIPTION
    For CI and other throwaway machines only: it needs an elevated session, and it creates or reuses
    two dev code-signing certificates in the LocalMachine stores, trusting both, with
    New-DevCertificate.ps1:
    - A: the default subject, CN=HiveMind Dev Signing (the same certificate the dev signing uses)
    - B: CN=Other Publisher

    It publishes the TrustProbe project framework-dependent for win-x64 four times, once per
    assembly name (TrustProbe, Late, Unsigned, OtherPublisher), each into its own folder in the temp
    folder, and lays out -OutputDirectory like this. "Install Dir U" stands for the folder name
    "Install Dir " plus U+00DC (U with diaeresis), so the paths have a space and a non-ASCII letter.
    - Install Dir U\TrustProbe.exe, TrustProbe.dll: signed with A
    - Install Dir U\HiveMind.cat: lists those two files; built with New-ReleaseCatalog.ps1, then
      signed with A
    Added after the catalog is signed, so the catalog doesn't list them:
    - Install Dir U\Late.exe: signed with A
    - Install Dir U\Unsigned.exe: never signed
    - Install Dir U\OtherPublisher.exe: signed with B
    - Outside\TrustProbe.exe: a byte-identical copy of the signed probe
    - Install Dir U\Linked: a directory junction to Outside
    - Tampered\TrustProbe.exe: the same copy, next to Tampered\HiveMind.cat, a copy of the catalog
      with the byte 64 bytes before the end flipped

    It checks that Late.exe differs from every file in the catalog, and then checks the layout with
    signtool verify: TrustProbe.exe passes /pa, and /pa /c against the catalog; Late.exe passes /pa
    but fails /pa /c; Unsigned.exe fails /pa; OtherPublisher.exe passes /pa; and the tampered catalog
    fails /pa. It throws on the first surprise.

    -OutputDirectory must be missing or empty. The script writes only the root folder's full path to
    the pipeline, for HIVEMIND_TRUST_FIXTURES. It runs on Windows PowerShell 5.1 and PowerShell 7.
    The script itself is ASCII-only.

.PARAMETER OutputDirectory
    Where to build the fixtures. It must be missing or empty.

.PARAMETER ProbeProject
    The TrustProbe project: its folder or its .csproj file.

.EXAMPLE
    $root = & eng\signing\New-TrustFixtures.ps1 -OutputDirectory $env:RUNNER_TEMP\trust -ProbeProject tests\Fixtures\TrustProbe
#>
[CmdletBinding()]
[OutputType([string])]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory,

    [Parameter(Mandatory)]
    [string] $ProbeProject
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

# Runs a native program, shows its output and throws unless it exits with 0.
function Invoke-CheckedTool {
    param(
        [Parameter(Mandatory)] [string] $FilePath,
        [Parameter(Mandatory)] [string[]] $ArgumentList,
        [Parameter(Mandatory)] [string] $Description
    )
    $run = Invoke-NativeTool -FilePath $FilePath -ArgumentList $ArgumentList
    $run.Output | ForEach-Object { Write-Host "    $_" }
    if ($run.ExitCode -ne 0) {
        throw "$Description failed with exit code $($run.ExitCode)."
    }
}

function Get-DevThumbprint {
    param([string] $Subject)
    $script = Join-Path $PSScriptRoot 'New-DevCertificate.ps1'
    if ($Subject) {
        $output = @(& $script -Scope LocalMachine -Subject $Subject)
    }
    else {
        $output = @(& $script -Scope LocalMachine)
    }
    if ($output.Count -ne 1 -or $output[0] -isnot [string] -or $output[0] -notmatch '^[0-9A-Fa-f]{40}$') {
        throw "New-DevCertificate.ps1 should write one thumbprint to the pipeline; it wrote $($output.Count) object(s): $output"
    }
    $output[0]
}

function Get-Sha256 {
    param([Parameter(Mandatory)] [string] $Path)
    $sha256 = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($Path)
        try {
            [System.BitConverter]::ToString($sha256.ComputeHash($stream)).Replace('-', '')
        }
        finally {
            $stream.Dispose()
        }
    }
    finally {
        $sha256.Dispose()
    }
}

function Invoke-Sign {
    param(
        [Parameter(Mandatory)] [string] $Thumbprint,
        [Parameter(Mandatory)] [string[]] $Files
    )
    Invoke-CheckedTool -FilePath $signtool -ArgumentList (@('sign', '/fd', 'SHA256', '/sha1', $Thumbprint, '/sm') + $Files) -Description "signtool sign of $($Files -join ', ')"
}

# One signtool verify that must pass ($Expected = 'pass') or fail ('fail').
function Assert-Verify {
    param(
        [Parameter(Mandatory)] [string[]] $Options,
        [Parameter(Mandatory)] [string] $File,
        [Parameter(Mandatory)] [ValidateSet('pass', 'fail')] [string] $Expected
    )
    $run = Invoke-NativeTool -FilePath $signtool -ArgumentList (@('verify') + $Options + $File)
    $actual = if ($run.ExitCode -eq 0) { 'pass' } else { 'fail' }
    $label = "signtool verify $($Options -join ' ') $($File.Substring($root.Length + 1))"
    if ($actual -ne $Expected) {
        $run.Output | ForEach-Object { Write-Host "    $_" }
        throw "$label should $Expected, but it did $actual (exit code $($run.ExitCode))."
    }
    Write-Host "  OK: $label -> $actual (exit code $($run.ExitCode)), as expected."
}

$root = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory).TrimEnd('\')
$probe = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ProbeProject)
if (-not (Test-Path -LiteralPath $probe)) {
    throw "The probe project $probe doesn't exist."
}
if (Test-Path -LiteralPath $root) {
    if (@(Get-ChildItem -LiteralPath $root -Force).Count -ne 0) {
        throw "$root is not empty. Pass a missing or empty folder."
    }
}
else {
    [void] (New-Item -ItemType Directory -Path $root)
}

$installName = 'Install Dir ' + [char] 0x00DC
$install = Join-Path $root $installName
$outside = Join-Path $root 'Outside'
$tampered = Join-Path $root 'Tampered'
$linked = Join-Path $install 'Linked'
foreach ($folder in $install, $outside, $tampered) {
    [void] (New-Item -ItemType Directory -Path $folder)
}

$thumbprintA = Get-DevThumbprint
$thumbprintB = Get-DevThumbprint -Subject 'CN=Other Publisher'
if ($thumbprintA -eq $thumbprintB) {
    throw 'Certificates A and B should differ.'
}
Write-Host "Certificate A (CN=HiveMind Dev Signing): $thumbprintA"
Write-Host "Certificate B (CN=Other Publisher): $thumbprintB"

$signtool = & (Join-Path $PSScriptRoot 'Find-WindowsSdkTool.ps1') -Name signtool.exe
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('HiveMind-TrustProbe-{0}' -f [guid]::NewGuid().ToString('N'))
try {
    Write-Host "Restoring $probe."
    Invoke-CheckedTool -FilePath 'dotnet' -ArgumentList 'restore', $probe, '--locked-mode' -Description 'dotnet restore'
    $published = @{}
    # Each name gets its own obj and bin folders in the stage, so an incremental build can't hand
    # one name another name's apphost. The paths end in "/" because MSBuild needs a trailing
    # separator there, and a trailing "\" before a closing quote is mangled by Windows PowerShell.
    foreach ($name in 'TrustProbe', 'Late', 'Unsigned', 'OtherPublisher') {
        $out = Join-Path $stage "publish\$name"
        Write-Host "Publishing the probe as $name.exe."
        Invoke-CheckedTool -FilePath 'dotnet' -Description "dotnet publish ($name)" -ArgumentList @(
            'publish', $probe, '--no-restore', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'false',
            '-o', $out, "-p:AssemblyName=$name",
            "-p:IntermediateOutputPath=$stage\obj\$name/", "-p:OutputPath=$stage\bin\$name/")
        $exe = Join-Path $out "$name.exe"
        if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
            throw "dotnet publish didn't produce $exe."
        }
        $published[$name] = $out
    }

    $stagedProbeExe = Join-Path $published['TrustProbe'] 'TrustProbe.exe'
    $stagedProbeDll = Join-Path $published['TrustProbe'] 'TrustProbe.dll'
    $stagedLate = Join-Path $published['Late'] 'Late.exe'
    $stagedUnsigned = Join-Path $published['Unsigned'] 'Unsigned.exe'
    $stagedOther = Join-Path $published['OtherPublisher'] 'OtherPublisher.exe'
    $lateHash = Get-Sha256 -Path $stagedLate
    foreach ($file in $stagedProbeExe, $stagedProbeDll) {
        if ((Get-Sha256 -Path $file) -eq $lateHash) {
            throw "The unsigned Late.exe has the same bytes as $file."
        }
    }

    # The catalogued files: the probe, signed with A, then the catalog, signed with A.
    Copy-Item -LiteralPath $stagedProbeExe, $stagedProbeDll -Destination $install
    $probeExe = Join-Path $install 'TrustProbe.exe'
    $probeDll = Join-Path $install 'TrustProbe.dll'
    Write-Host 'Signing TrustProbe.exe and TrustProbe.dll with A.'
    Invoke-Sign -Thumbprint $thumbprintA -Files $probeExe, $probeDll
    $catalogOutput = @(& (Join-Path $PSScriptRoot 'New-ReleaseCatalog.ps1') -Directory $install)
    $catalog = Join-Path $install 'HiveMind.cat'
    if ($catalogOutput.Count -ne 1 -or $catalogOutput[0] -ne $catalog) {
        throw "New-ReleaseCatalog.ps1 should write $catalog to the pipeline; it wrote: $catalogOutput"
    }
    Write-Host 'Signing HiveMind.cat with A.'
    Invoke-Sign -Thumbprint $thumbprintA -Files $catalog

    # Everything below comes after the catalog, so the catalog lists none of it.
    Write-Host 'Signing Late.exe with A and OtherPublisher.exe with B.'
    Invoke-Sign -Thumbprint $thumbprintA -Files $stagedLate
    Invoke-Sign -Thumbprint $thumbprintB -Files $stagedOther
    Copy-Item -LiteralPath $stagedLate, $stagedUnsigned, $stagedOther -Destination $install
}
finally {
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
}

$late = Join-Path $install 'Late.exe'
$unsigned = Join-Path $install 'Unsigned.exe'
$other = Join-Path $install 'OtherPublisher.exe'
$outsideProbe = Join-Path $outside 'TrustProbe.exe'
$tamperedProbe = Join-Path $tampered 'TrustProbe.exe'
$tamperedCatalog = Join-Path $tampered 'HiveMind.cat'

Copy-Item -LiteralPath $probeExe -Destination $outsideProbe
Copy-Item -LiteralPath $probeExe -Destination $tamperedProbe
$probeHash = Get-Sha256 -Path $probeExe
foreach ($copy in $outsideProbe, $tamperedProbe) {
    if ((Get-Sha256 -Path $copy) -ne $probeHash) {
        throw "$copy is not a byte-identical copy of $probeExe."
    }
}

[void] (New-Item -ItemType Junction -Path $linked -Value $outside)
$linkedItem = Get-Item -LiteralPath $linked -Force
if (-not ($linkedItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -or
    -not (Test-Path -LiteralPath (Join-Path $linked 'TrustProbe.exe') -PathType Leaf)) {
    throw "$linked is not a junction that reaches $outsideProbe."
}

$bytes = [System.IO.File]::ReadAllBytes($catalog)
$flipAt = $bytes.Length - 64
$bytes[$flipAt] = $bytes[$flipAt] -bxor 0xFF
[System.IO.File]::WriteAllBytes($tamperedCatalog, $bytes)
if ((Get-Sha256 -Path $tamperedCatalog) -eq (Get-Sha256 -Path $catalog)) {
    throw 'The tampered catalog is identical to the real one.'
}

# Late.exe must not match anything the catalog lists.
$signedLateHash = Get-Sha256 -Path $late
foreach ($file in $probeExe, $probeDll) {
    if ((Get-Sha256 -Path $file) -eq $signedLateHash) {
        throw "Late.exe has the same bytes as the catalogued $file."
    }
}

Write-Host 'Checking the fixtures with signtool:'
Assert-Verify -Options '/pa', '/sha1', $thumbprintA -File $probeExe -Expected pass
Assert-Verify -Options '/pa', '/sha1', $thumbprintA, '/c', $catalog -File $probeExe -Expected pass
Assert-Verify -Options '/pa', '/c', $catalog -File $probeDll -Expected pass
Assert-Verify -Options '/pa', '/sha1', $thumbprintA -File $catalog -Expected pass
Assert-Verify -Options '/pa', '/sha1', $thumbprintA -File $late -Expected pass
Assert-Verify -Options '/pa', '/c', $catalog -File $late -Expected fail
Assert-Verify -Options '/pa' -File $unsigned -Expected fail
Assert-Verify -Options '/pa', '/sha1', $thumbprintB -File $other -Expected pass
Assert-Verify -Options '/pa' -File $tamperedCatalog -Expected fail

Write-Host "Trust fixtures are ready in $root."
$root
