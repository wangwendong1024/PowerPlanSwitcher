param(
    [Parameter(Mandatory = $true)]
    [string]$FilePath,
    [string]$CertificatePath,
    [string]$CertificatePassword,
    [string]$CertificateThumbprint,
    [string]$CertificateSubjectName,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$defaultCertificatePath = Join-Path $repoRoot "certs\PowerPlanSwitcher-code-signing.pfx"

function Resolve-ProjectPath {
    param(
        [string]$Path
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        return $Path
    }

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return $Path
    }

    return (Join-Path $repoRoot $Path)
}

function Find-SignTool {
    $command = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        return $command.Source
    }

    $searchRoots = @(
        (Join-Path ${env:ProgramFiles(x86)} "Windows Kits\10\bin"),
        (Join-Path $env:ProgramFiles "Windows Kits\10\bin")
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) }

    foreach ($root in $searchRoots) {
        $candidate = Get-ChildItem -Path $root -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending |
            Select-Object -First 1

        if ($null -ne $candidate) {
            return $candidate.FullName
        }
    }

    throw "signtool.exe not found. Install the Windows SDK or add signtool.exe to PATH."
}

if ([string]::IsNullOrWhiteSpace($CertificatePath) -and (Test-Path $defaultCertificatePath)) {
    $CertificatePath = $defaultCertificatePath
}

if ([string]::IsNullOrWhiteSpace($CertificatePath) -and
    [string]::IsNullOrWhiteSpace($CertificateThumbprint) -and
    [string]::IsNullOrWhiteSpace($CertificateSubjectName)) {
    throw "Provide -CertificatePath, -CertificateThumbprint or -CertificateSubjectName. Default repo certificate not found at $defaultCertificatePath."
}

$resolvedInputFilePath = Resolve-ProjectPath -Path $FilePath
if (-not (Test-Path $resolvedInputFilePath)) {
    throw "File not found: $resolvedInputFilePath"
}

$CertificatePath = Resolve-ProjectPath -Path $CertificatePath
if (-not [string]::IsNullOrWhiteSpace($CertificatePath) -and -not (Test-Path $CertificatePath)) {
    throw "Certificate file not found: $CertificatePath"
}

$signToolPath = Find-SignTool
$resolvedFilePath = (Resolve-Path $resolvedInputFilePath).Path
$signArguments = @(
    "sign",
    "/fd", "SHA256",
    "/td", "SHA256"
)

if (-not [string]::IsNullOrWhiteSpace($TimestampUrl)) {
    $signArguments += @("/tr", $TimestampUrl)
}

if (-not [string]::IsNullOrWhiteSpace($CertificatePath)) {
    $signArguments += @("/f", $CertificatePath)
    if (-not [string]::IsNullOrWhiteSpace($CertificatePassword)) {
        $signArguments += @("/p", $CertificatePassword)
    }
}

if (-not [string]::IsNullOrWhiteSpace($CertificateThumbprint)) {
    $signArguments += @("/sha1", $CertificateThumbprint)
}

if (-not [string]::IsNullOrWhiteSpace($CertificateSubjectName)) {
    $signArguments += @("/n", $CertificateSubjectName)
}

& $signToolPath @signArguments $resolvedFilePath

if ($LASTEXITCODE -ne 0) {
    throw "signtool failed for $resolvedFilePath"
}
