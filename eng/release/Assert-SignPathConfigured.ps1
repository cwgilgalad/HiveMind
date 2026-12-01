#Requires -Version 7.0
<#
.SYNOPSIS
    Stops a release whose SignPath settings are missing, so unsigned binaries are never published.

.DESCRIPTION
    The release workflow (.github/workflows/release.yml) runs this first on its real signing path,
    with the repository variable SIGNPATH_ORGANIZATION_ID. When the value is empty or only white
    space, the script writes exactly one line to stderr,

        SignPath is not configured; refusing to publish unsigned binaries.

    and exits with 1, which fails the job before anything is sent to SignPath. Otherwise it exits
    with 0 and writes nothing. It checks only that a value is present: SignPath itself rejects a
    wrong one. CI's "Check the SignPath guard" step tests both outcomes.

.PARAMETER OrganizationId
    The SignPath organization ID. An empty string means SignPath isn't configured.

.EXAMPLE
    pwsh -File eng/release/Assert-SignPathConfigured.ps1 -OrganizationId "$env:SIGNPATH_ORGANIZATION_ID"
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [AllowEmptyString()]
    [string] $OrganizationId = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($OrganizationId)) {
    [Console]::Error.WriteLine('SignPath is not configured; refusing to publish unsigned binaries.')
    exit 1
}

exit 0
