param(
    [Parameter(Mandatory = $true)]
    [string]$PublisherName,
    [Parameter(Mandatory = $true)]
    [string]$Password,
    [ValidateRange(1, 100)]
    [int]$ValidYears = 40,
    [string]$OutputPath,
    [string]$CerOutputPath
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$certificateDirectory = Join-Path $repoRoot "certs"

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $certificateDirectory "PowerPlanSwitcher-code-signing.pfx"
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputPath)) {
    $OutputPath = Join-Path $repoRoot $OutputPath
}

if ([string]::IsNullOrWhiteSpace($CerOutputPath)) {
    $CerOutputPath = Join-Path $certificateDirectory "PowerPlanSwitcher-code-signing.cer"
}
elseif (-not [System.IO.Path]::IsPathRooted($CerOutputPath)) {
    $CerOutputPath = Join-Path $repoRoot $CerOutputPath
}

$null = New-Item -ItemType Directory -Path (Split-Path -Parent $OutputPath) -Force
$null = New-Item -ItemType Directory -Path (Split-Path -Parent $CerOutputPath) -Force

$notAfter = (Get-Date).AddYears($ValidYears)
$friendlyName = "$PublisherName PowerPlanSwitcher Code Signing"
$subject = "CN=$PublisherName"

$certificate = New-SelfSignedCertificate `
    -Subject $subject `
    -FriendlyName $friendlyName `
    -Type CodeSigningCert `
    -CertStoreLocation "Cert:\CurrentUser\My" `
    -KeyAlgorithm RSA `
    -KeyLength 2048 `
    -HashAlgorithm SHA256 `
    -KeyExportPolicy Exportable `
    -NotAfter $notAfter

$securePassword = ConvertTo-SecureString -String $Password -AsPlainText -Force

Export-PfxCertificate `
    -Cert $certificate `
    -FilePath $OutputPath `
    -Password $securePassword `
    -Force | Out-Null

Export-Certificate `
    -Cert $certificate `
    -FilePath $CerOutputPath `
    -Force | Out-Null

Write-Host "Created certificate:"
Write-Host "PFX: $OutputPath"
Write-Host "CER: $CerOutputPath"
Write-Host "Thumbprint: $($certificate.Thumbprint)"
Write-Host "Subject: $($certificate.Subject)"
Write-Host "Valid until: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
