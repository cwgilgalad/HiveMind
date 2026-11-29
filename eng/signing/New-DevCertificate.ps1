#Requires -Version 5.1
<#
.SYNOPSIS
    Creates or reuses the self-signed HiveMind dev code-signing certificate, and trusts it.

.DESCRIPTION
    Looks in Cert:\<Scope>\My for a certificate that has exactly -Subject, is within its validity
    period, has its private key and carries the Code Signing usage (1.3.6.1.5.5.7.3.3). When there
    are several, it reuses the one that expires last. When there is none, it creates one with
    New-SelfSignedCertificate: RSA 3072, SHA-256, valid for one year, private key not exportable.

    It then makes sure the public certificate, never the private key, is in Cert:\<Scope>\Root and
    Cert:\<Scope>\TrustedPublisher. A store that already has it is left alone.
    - CurrentUser: Windows asks once to confirm trusting the root.
    - LocalMachine: needs an elevated session. Windows shows no prompt.

    The script writes only the certificate's thumbprint to the pipeline. It runs on Windows
    PowerShell 5.1 and PowerShell 7.

    While the certificate is in Root, this machine trusts anything signed with it. Use it on dev
    machines only. To remove it, delete the certificate from <Scope>\My, Root and TrustedPublisher.

.PARAMETER Subject
    The certificate subject. Defaults to "CN=HiveMind Dev Signing".

.PARAMETER Scope
    CurrentUser or LocalMachine: whose certificate stores to use.

.EXAMPLE
    $thumbprint = & eng\signing\New-DevCertificate.ps1 -Scope CurrentUser
#>
[CmdletBinding()]
[OutputType([string])]
param(
    [ValidateNotNullOrEmpty()]
    [string] $Subject = 'CN=HiveMind Dev Signing',

    [Parameter(Mandatory)]
    [ValidateSet('CurrentUser', 'LocalMachine')]
    [string] $Scope
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Windows PowerShell started from PowerShell 7 inherits PowerShell 7's module folders, finds that
# edition's Microsoft.PowerShell.Security first, fails to load it and has no Cert: drive. Loading this
# edition's own copy by path provides the drive in both editions.
Import-Module -Name (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1')

$CodeSigningUsage = '1.3.6.1.5.5.7.3.3'
$EnhancedKeyUsageExtension = '2.5.29.37'
$MyStore = "Cert:\$Scope\My"

function Test-CodeSigningUsage {
    param([Parameter(Mandatory)] [System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate)
    foreach ($extension in $Certificate.Extensions) {
        if ($extension.Oid.Value -eq $EnhancedKeyUsageExtension) {
            $usage = New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension -ArgumentList $extension, $extension.Critical
            foreach ($oid in $usage.EnhancedKeyUsages) {
                if ($oid.Value -eq $CodeSigningUsage) {
                    return $true
                }
            }
        }
    }
    return $false
}

function Find-ReusableCertificate {
    $now = Get-Date
    Get-ChildItem -LiteralPath $MyStore |
        Where-Object {
            $_.Subject -ceq $Subject -and
            $_.NotBefore -le $now -and
            $_.NotAfter -gt $now -and
            $_.HasPrivateKey -and
            (Test-CodeSigningUsage -Certificate $_)
        } |
        Sort-Object -Property NotAfter -Descending |
        Select-Object -First 1
}

function New-DevSigningCertificate {
    $parameters = @{
        Type              = 'CodeSigningCert'
        Subject           = $Subject
        KeyAlgorithm      = 'RSA'
        KeyLength         = 3072
        HashAlgorithm     = 'SHA256'
        NotAfter          = (Get-Date).AddYears(1)
        KeyExportPolicy   = 'NonExportable'
        CertStoreLocation = $MyStore
    }
    # Under PowerShell 7 the PKI module can load through the Windows PowerShell compatibility
    # session, which returns a deserialized copy. Only its thumbprint is used; the certificate itself
    # is read back from the store.
    $created = New-SelfSignedCertificate @parameters
    $createdThumbprint = [string] $created.Thumbprint
    $path = Join-Path $MyStore $createdThumbprint
    if (-not $createdThumbprint -or -not (Test-Path -LiteralPath $path)) {
        throw "New-SelfSignedCertificate reported thumbprint '$createdThumbprint', but $MyStore has no such certificate."
    }
    Get-Item -LiteralPath $path
}

function Add-PublicCertificate {
    param(
        [Parameter(Mandatory)] [System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate,
        [Parameter(Mandatory)] [string] $StoreName
    )
    if (Test-Path -LiteralPath "Cert:\$Scope\$StoreName\$($Certificate.Thumbprint)") {
        Write-Verbose "Cert:\$Scope\$StoreName already has the certificate."
        return
    }
    Write-Host "Adding the public certificate to Cert:\$Scope\$StoreName."
    $public = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList (, $Certificate.RawData)
    $location = [System.Security.Cryptography.X509Certificates.StoreLocation] $Scope
    $store = New-Object System.Security.Cryptography.X509Certificates.X509Store -ArgumentList $StoreName, $location
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Add($public)
    }
    catch {
        throw "Could not add the certificate to Cert:\$Scope\$StoreName. $($_.Exception.Message)"
    }
    finally {
        $store.Close()
    }
}

$certificate = Find-ReusableCertificate
if ($certificate) {
    Write-Host "Reusing $Subject ($($certificate.Thumbprint)) from $MyStore, valid until $($certificate.NotAfter.ToString('yyyy-MM-dd'))."
}
else {
    Write-Host "Creating $Subject in $MyStore."
    $certificate = New-DevSigningCertificate
}

foreach ($storeName in 'Root', 'TrustedPublisher') {
    Add-PublicCertificate -Certificate $certificate -StoreName $storeName
}

$thumbprint = [string] $certificate.Thumbprint
if ($thumbprint -notmatch '^[0-9A-Fa-f]{40}$') {
    throw "The certificate thumbprint '$thumbprint' is not 40 hexadecimal characters."
}
$thumbprint
