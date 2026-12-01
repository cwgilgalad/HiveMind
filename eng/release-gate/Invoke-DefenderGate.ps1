#Requires -Version 5.1
<#
.SYNOPSIS
    The Defender release gate (spec 8.2): runs the release scenarios against a publish folder and
    fails on any Microsoft Defender detection.

.DESCRIPTION
    The gate records its start time and Defender's product and signature versions
    (Get-MpComputerStatus), then runs every *.ps1 script in -ScenarioDirectory in name order, each
    with -PublishDirectory. A scenario reports its result as its exit code ("exit <code>"). The gate
    resets $LASTEXITCODE before each one, and a scenario that throws counts as exit code 1; the
    remaining scenarios still run.

    After the last scenario it collects every Defender detection since the start:
    - Get-MpThreatDetection entries whose InitialDetectionTime is at or after the start, named
      through Get-MpThreat;
    - events 1116 (malware detected) and 1117 (action taken) from the
      Microsoft-Windows-Windows Defender/Operational log since the start. No event is the normal
      case. Any other error reading the log stops the gate.
    The window opens at the start of the second the gate started in, so a time Defender rounds down
    still counts. One detection usually appears more than once: from Get-MpThreatDetection and from
    each event.

    The gate writes a JSON report, as UTF-8:

        { start, end, defender: { productVersion, signatureVersion },
          scenarios: [ { name, exitCode } ], detections: [ { time, threat, resources } ], pass }

    Times are UTC, in ISO 8601. scenarios, detections and resources are always JSON arrays. The
    gate exits with 1 when any scenario exits with a non-zero code or there's any detection, and with
    0 otherwise. It stops with an error, before running anything, when the publish folder or the
    scenario folder doesn't exist or holds no scenario, or when Defender can't be queried.

    Test mode: with -DetectionsJsonPath the gate runs no scenario and asks Defender nothing. It reads
    the detections from that file, a JSON array of { time, threat, resources } objects, and writes
    defender: null. CI runs test mode on every build with the files in test-data.

    The gate runs on the release VMs (docs/release/release-process.md, "Defender release gate"). It
    runs on Windows PowerShell 5.1 and PowerShell 7.

.PARAMETER PublishDirectory
    The folder holding HiveMind.exe and HiveMind.Broker.exe. It must exist, in test mode too.

.PARAMETER ScenarioDirectory
    The folder of scenario scripts. The default is the scenarios folder next to this script.

.PARAMETER DetectionsJsonPath
    Test mode: a JSON file of detections to use instead of running the scenarios and asking Defender.

.PARAMETER ReportPath
    Where to write the report. The default is defender-gate-report.json in the current directory.
    The gate prints the report's full path.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File eng\release-gate\Invoke-DefenderGate.ps1 -PublishDirectory C:\ReleaseGate\win-x64

.EXAMPLE
    pwsh -File eng/release-gate/Invoke-DefenderGate.ps1 -PublishDirectory artifacts/publish/win-x64 -DetectionsJsonPath eng/release-gate/test-data/one-detection.json
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)]
    [string] $PublishDirectory,

    [string] $ScenarioDirectory = '',

    [string] $DetectionsJsonPath = '',

    [string] $ReportPath = 'defender-gate-report.json'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$DefenderLog = 'Microsoft-Windows-Windows Defender/Operational'
$DetectionEventIds = 1116, 1117

function Format-UtcTime([object] $Value) {
    # PowerShell 7's ConvertFrom-Json turns an ISO 8601 string into a DateTime; Windows PowerShell 5.1
    # leaves it a string.
    if ($Value -is [datetime]) {
        return $Value.ToUniversalTime().ToString('o', [System.Globalization.CultureInfo]::InvariantCulture)
    }
    return [string] $Value
}

function New-Detection([object] $Time, [string] $Threat, [object[]] $Resources) {
    return [ordered]@{
        time      = Format-UtcTime $Time
        threat    = $Threat
        resources = [string[]] @($Resources | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { ([string] $_).Trim() })
    }
}

function Read-TestDetections([string] $Path) {
    # Windows PowerShell 5.1 writes a parsed JSON array as one object, and PowerShell 7 writes its
    # items; passing each through ForEach-Object gives the items in both.
    $items = @(ConvertFrom-Json -InputObject ([System.IO.File]::ReadAllText($Path)) | ForEach-Object { $_ })
    $index = 0
    foreach ($item in $items) {
        $index++
        foreach ($property in 'time', 'threat', 'resources') {
            if ($null -eq $item -or @($item.PSObject.Properties.Name) -notcontains $property) {
                throw "Detection $index in $Path has no '$property'."
            }
        }
        New-Detection -Time $item.time -Threat $item.threat -Resources @($item.resources)
    }
}

function Get-DefenderVersions {
    $status = Get-MpComputerStatus
    return [ordered]@{
        productVersion   = [string] $status.AMProductVersion
        signatureVersion = [string] $status.AntivirusSignatureVersion
    }
}

function Get-ThreatDetections([datetime] $Since) {
    $sinceUtc = $Since.ToUniversalTime()
    $found = @(Get-MpThreatDetection | Where-Object { $_.InitialDetectionTime.ToUniversalTime() -ge $sinceUtc })
    if ($found.Count -eq 0) { return }

    # A failed name lookup must not hide a detection, so it falls back to the threat ID.
    $names = @{}
    try {
        foreach ($threat in @(Get-MpThreat)) { $names[[string] $threat.ThreatID] = [string] $threat.ThreatName }
    }
    catch {
        Write-Warning "Get-MpThreat failed, so threats are named by ID: $($_.Exception.Message)"
    }
    foreach ($detection in $found) {
        $id = [string] $detection.ThreatID
        $threat = if ($names.ContainsKey($id)) { $names[$id] } else { "ThreatID $id" }
        New-Detection -Time $detection.InitialDetectionTime -Threat $threat -Resources @($detection.Resources)
    }
}

function Get-DetectionEvents([datetime] $Since) {
    $filter = @{ LogName = $DefenderLog; Id = $DetectionEventIds; StartTime = $Since }
    try {
        $events = @(Get-WinEvent -FilterHashtable $filter -ErrorAction Stop)
    }
    catch {
        if ($_.FullyQualifiedErrorId -like 'NoMatchingEventsFound,*') { return }
        throw "Reading events $($DetectionEventIds -join ' and ') from the $DefenderLog log failed: $($_.Exception.Message)"
    }
    foreach ($record in $events) {
        $data = @{}
        foreach ($node in ([xml] $record.ToXml()).GetElementsByTagName('Data')) {
            $data[$node.GetAttribute('Name')] = $node.InnerText
        }
        $threat = if ($data.ContainsKey('Threat Name')) { $data['Threat Name'] } else { "Event $($record.Id)" }
        $path = if ($data.ContainsKey('Path')) { $data['Path'] } else { '' }
        New-Detection -Time $record.TimeCreated -Threat $threat -Resources @($path -split ';')
    }
}

if (-not (Test-Path -LiteralPath $PublishDirectory -PathType Container)) {
    throw "The publish folder $PublishDirectory doesn't exist. Nothing was run."
}
$publish = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath
$report = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ReportPath)
$testMode = -not [string]::IsNullOrEmpty($DetectionsJsonPath)

$start = [datetime]::Now
# The start of the second the gate started in, so a detection time rounded down to the second counts.
$windowStart = $start.AddTicks(-($start.Ticks % [timespan]::TicksPerSecond))
$scenarios = [System.Collections.Generic.List[object]]::new()
$detections = [System.Collections.Generic.List[object]]::new()

if ($testMode) {
    if (-not (Test-Path -LiteralPath $DetectionsJsonPath -PathType Leaf)) {
        throw "The detections file $DetectionsJsonPath doesn't exist."
    }
    Write-Host "Test mode: no scenario runs, and the detections come from $DetectionsJsonPath."
    $defender = $null
    foreach ($detection in @(Read-TestDetections -Path (Resolve-Path -LiteralPath $DetectionsJsonPath).ProviderPath)) {
        $detections.Add($detection)
    }
}
else {
    if ([string]::IsNullOrEmpty($ScenarioDirectory)) { $ScenarioDirectory = Join-Path $PSScriptRoot 'scenarios' }
    if (-not (Test-Path -LiteralPath $ScenarioDirectory -PathType Container)) {
        throw "The scenario folder $ScenarioDirectory doesn't exist. Nothing was run."
    }
    $scenarioFiles = @(Get-ChildItem -LiteralPath $ScenarioDirectory -Filter '*.ps1' -File | Sort-Object -Property Name)
    if ($scenarioFiles.Count -eq 0) { throw "The scenario folder $ScenarioDirectory holds no *.ps1 scenario. Nothing was run." }

    $defender = Get-DefenderVersions
    Write-Host "Defender $($defender.productVersion), signatures $($defender.signatureVersion)."

    foreach ($scenarioFile in $scenarioFiles) {
        Write-Host "Scenario $($scenarioFile.Name)"
        $global:LASTEXITCODE = 0
        try {
            & $scenarioFile.FullName -PublishDirectory $publish | Out-Host
            $exitCode = [int] $global:LASTEXITCODE
        }
        catch {
            Write-Host "  It threw: $($_.Exception.Message)"
            $exitCode = 1
        }
        Write-Host "  Exit code $exitCode"
        $scenarios.Add([ordered]@{ name = $scenarioFile.Name; exitCode = $exitCode })
    }

    foreach ($detection in @(Get-ThreatDetections -Since $windowStart) + @(Get-DetectionEvents -Since $windowStart)) {
        $detections.Add($detection)
    }
}

$failed = @($scenarios | Where-Object { $_.exitCode -ne 0 })
$pass = $failed.Count -eq 0 -and $detections.Count -eq 0
$result = [ordered]@{
    start      = Format-UtcTime $start
    end        = Format-UtcTime ([datetime]::Now)
    defender   = $defender
    scenarios  = [object[]] $scenarios.ToArray()
    detections = [object[]] $detections.ToArray()
    pass       = $pass
}
$json = ConvertTo-Json -InputObject $result -Depth 5
[System.IO.File]::WriteAllText($report, $json + [Environment]::NewLine, [System.Text.UTF8Encoding]::new($false))

foreach ($scenario in $failed) { Write-Host "Failed: scenario $($scenario.name) exited with $($scenario.exitCode)." }
foreach ($detection in $detections) { Write-Host "Detection: $($detection.threat) at $($detection.time), $($detection.resources -join ', ')" }
$verdict = if ($pass) { 'passed' } else { 'FAILED' }
Write-Host "The Defender gate $verdict with $($scenarios.Count) scenario(s), $($failed.Count) failed, and $($detections.Count) detection(s)."
Write-Host "Report: $report"
if ($pass) { exit 0 }
exit 1
