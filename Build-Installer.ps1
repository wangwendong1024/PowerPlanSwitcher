param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$PublisherName,
    [switch]$SignOutput,
    [string]$SigningCertificatePath,
    [string]$SigningCertificatePassword,
    [string]$SigningCertificateThumbprint,
    [string]$SigningCertificateSubjectName,
    [string]$TimestampUrl
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$defaultSigningCertificatePath = Join-Path $repoRoot "certs\PowerPlanSwitcher-code-signing.pfx"

function Get-ConfiguredValue {
    param(
        [string]$Value,
        [string]$EnvironmentVariableName,
        [string]$DefaultValue = ""
    )

    if (-not [string]::IsNullOrWhiteSpace($Value)) {
        return $Value
    }

    $environmentValue = [System.Environment]::GetEnvironmentVariable($EnvironmentVariableName)
    if (-not [string]::IsNullOrWhiteSpace($environmentValue)) {
        return $environmentValue
    }

    return $DefaultValue
}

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

function Invoke-SignedFile {
    param(
        [string]$SignToolPath,
        [string]$FilePath,
        [string]$CertificatePath,
        [string]$CertificatePassword,
        [string]$CertificateThumbprint,
        [string]$CertificateSubjectName,
        [string]$TimestampServer
    )

    if (-not (Test-Path $FilePath)) {
        throw "Signing target not found: $FilePath"
    }

    $signArguments = @(
        "sign",
        "/fd", "SHA256",
        "/td", "SHA256"
    )

    if (-not [string]::IsNullOrWhiteSpace($TimestampServer)) {
        $signArguments += @("/tr", $TimestampServer)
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

    Write-Host "Signing: $FilePath"
    & $SignToolPath @signArguments $FilePath

    if ($LASTEXITCODE -ne 0) {
        throw "signtool failed for $FilePath"
    }
}

$publisherName = Get-ConfiguredValue -Value $PublisherName -EnvironmentVariableName "PSS_APP_PUBLISHER" -DefaultValue "Sebastian Becker"
$timestampUrl = Get-ConfiguredValue -Value $TimestampUrl -EnvironmentVariableName "PSS_TIMESTAMP_URL" -DefaultValue "http://timestamp.digicert.com"
$signingCertificatePath = Get-ConfiguredValue -Value $SigningCertificatePath -EnvironmentVariableName "PSS_SIGN_CERT_PATH"
$signingCertificatePassword = Get-ConfiguredValue -Value $SigningCertificatePassword -EnvironmentVariableName "PSS_SIGN_CERT_PASSWORD"
$signingCertificateThumbprint = Get-ConfiguredValue -Value $SigningCertificateThumbprint -EnvironmentVariableName "PSS_SIGN_CERT_THUMBPRINT"
$signingCertificateSubjectName = Get-ConfiguredValue -Value $SigningCertificateSubjectName -EnvironmentVariableName "PSS_SIGN_CERT_SUBJECT"
$signToolPath = $null

if ([string]::IsNullOrWhiteSpace($signingCertificatePath) -and (Test-Path $defaultSigningCertificatePath)) {
    $signingCertificatePath = $defaultSigningCertificatePath
}

$signingCertificatePath = Resolve-ProjectPath -Path $signingCertificatePath

if ($SignOutput -and
    [string]::IsNullOrWhiteSpace($signingCertificatePath) -and
    [string]::IsNullOrWhiteSpace($signingCertificateThumbprint) -and
    [string]::IsNullOrWhiteSpace($signingCertificateSubjectName)) {
    throw "Signing is enabled but no certificate selector was provided. Create $defaultSigningCertificatePath or use -SigningCertificatePath, -SigningCertificateThumbprint or -SigningCertificateSubjectName."
}

if (-not [string]::IsNullOrWhiteSpace($signingCertificatePath) -and -not (Test-Path $signingCertificatePath)) {
    throw "Signing certificate file not found: $signingCertificatePath"
}

if ($SignOutput) {
    $signToolPath = Find-SignTool
}

$solutionPath = Join-Path $repoRoot "PowerPlanSwitcher.sln"
$appProjectPath = Join-Path $repoRoot "PowerPlanSwitcher\PowerPlanSwitcher.csproj"
$serviceProjectPath = Join-Path $repoRoot "PowerPlanSwitcher.WatchdogService\PowerPlanSwitcher.WatchdogService.csproj"
$setupProjectPath = Join-Path $repoRoot "Setup\Setup.wixproj"
$artifactRoot = Join-Path $repoRoot "artifacts"
$installerRoot = Join-Path $artifactRoot "installer"
$publishDir = Join-Path $artifactRoot "publish"

if (Test-Path $artifactRoot) {
    Remove-Item -Path $artifactRoot -Recurse -Force
}

New-Item -ItemType Directory -Path $installerRoot -Force | Out-Null
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Write-Host "Step 1/4: restore NuGet packages..."
dotnet restore $solutionPath --source "https://api.nuget.org/v3/index.json"
dotnet restore $appProjectPath --runtime win-x64 --source "https://api.nuget.org/v3/index.json"
dotnet restore $serviceProjectPath --runtime win-x64 --source "https://api.nuget.org/v3/index.json"
dotnet restore $setupProjectPath --source "https://api.nuget.org/v3/index.json"

Write-Host "Step 2/4: publish self-contained app and watchdog service..."
dotnet publish $appProjectPath `
    -c $Configuration `
    -r win-x64 `
    --framework net6.0-windows7.0 `
    --self-contained true `
    /p:PublishSingleFile=true `
    /p:PublishReadyToRun=false `
    /p:AppPublisherName="$publisherName" `
    /p:AppProductName="PowerPlanSwitcher" `
    --output $publishDir `
    --no-restore

dotnet publish $serviceProjectPath `
    -c $Configuration `
    -r win-x64 `
    --framework net6.0-windows7.0 `
    --self-contained true `
    /p:PublishSingleFile=true `
    /p:PublishReadyToRun=false `
    /p:AppPublisherName="$publisherName" `
    /p:AppProductName="PowerPlanSwitcher" `
    --output $publishDir `
    --no-restore

$publishedExecutablePath = Join-Path $publishDir "PowerPlanSwitcher.exe"
$publishedServiceExecutablePath = Join-Path $publishDir "PowerPlanSwitcher.WatchdogService.exe"
$publishedSqliteNativePath = Join-Path $publishDir "e_sqlite3.dll"
if (-not (Test-Path $publishedSqliteNativePath)) {
    throw "SQLite native runtime was not published: $publishedSqliteNativePath"
}

if ($SignOutput) {
    Invoke-SignedFile `
        -SignToolPath $signToolPath `
        -FilePath $publishedExecutablePath `
        -CertificatePath $signingCertificatePath `
        -CertificatePassword $signingCertificatePassword `
        -CertificateThumbprint $signingCertificateThumbprint `
        -CertificateSubjectName $signingCertificateSubjectName `
        -TimestampServer $timestampUrl

    Invoke-SignedFile `
        -SignToolPath $signToolPath `
        -FilePath $publishedServiceExecutablePath `
        -CertificatePath $signingCertificatePath `
        -CertificatePassword $signingCertificatePassword `
        -CertificateThumbprint $signingCertificateThumbprint `
        -CertificateSubjectName $signingCertificateSubjectName `
        -TimestampServer $timestampUrl
}

Write-Host "Step 3/4: build MSI package..."
dotnet build $setupProjectPath `
    -c $Configuration `
    /p:PublishedAppDir="$publishDir" `
    /p:SkipAppPublish=true `
    /p:AppPublisherName="$publisherName" `
    /p:AppProductName="PowerPlanSwitcher"

$msiFile = Get-ChildItem -Path (Join-Path $repoRoot "Setup\bin") -Filter "*.msi" -Recurse |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

if ($null -eq $msiFile) {
    throw "MSI file not found. Check WiX build output."
}

if ($SignOutput) {
    Invoke-SignedFile `
        -SignToolPath $signToolPath `
        -FilePath $msiFile.FullName `
        -CertificatePath $signingCertificatePath `
        -CertificatePassword $signingCertificatePassword `
        -CertificateThumbprint $signingCertificateThumbprint `
        -CertificateSubjectName $signingCertificateSubjectName `
        -TimestampServer $timestampUrl
}

$msiTargetPath = Join-Path $installerRoot "PowerPlanSwitcher.msi"
Copy-Item -Path $msiFile.FullName -Destination $msiTargetPath -Force

Write-Host "Step 4/4: wrap MSI into one-click EXE..."
$sedPath = Join-Path $installerRoot "PowerPlanSwitcher.sed"
$exePath = Join-Path $installerRoot "PowerPlanSwitcher-Setup.exe"
$systemRoot = $env:SystemRoot
$ieExpressPath = Join-Path $systemRoot "System32\iexpress.exe"

if (-not (Test-Path $ieExpressPath)) {
    throw "iExpress not found. Use MSI directly: $msiTargetPath"
}

$sedTemplate = @'
[Version]
Class=IEXPRESS
SEDVersion=3
[Options]
PackagePurpose=InstallApp
ShowInstallProgramWindow=1
HideExtractAnimation=1
UseLongFileName=1
InsideCompressed=0
CAB_FixedSize=0
CAB_ResvCodeSigning=0
RebootMode=I
InstallPrompt=
DisplayLicense=
FinishMessage=PowerPlanSwitcher setup has completed.
TargetName={0}
FriendlyName=PowerPlanSwitcher Setup
AppLaunched=msiexec /i "PowerPlanSwitcher.msi"
PostInstallCmd=<None>
AdminQuietInstCmd=msiexec /i "PowerPlanSwitcher.msi" /qn
UserQuietInstCmd=msiexec /i "PowerPlanSwitcher.msi" /qn
SourceFiles=SourceFiles
[Strings]
FILE0=PowerPlanSwitcher.msi
[SourceFiles]
SourceFiles0={1}
[SourceFiles0]
%FILE0%=
'@

$sedContent = [string]::Format($sedTemplate, $exePath, $installerRoot)
Set-Content -Path $sedPath -Value $sedContent -Encoding Ascii

Push-Location $installerRoot
try {
    & $ieExpressPath /N $sedPath | Out-Null
}
finally {
    Pop-Location
}

if (-not (Test-Path $exePath)) {
    throw "EXE generation failed. Check iExpress output."
}

if ($SignOutput) {
    Invoke-SignedFile `
        -SignToolPath $signToolPath `
        -FilePath $exePath `
        -CertificatePath $signingCertificatePath `
        -CertificatePassword $signingCertificatePassword `
        -CertificateThumbprint $signingCertificateThumbprint `
        -CertificateSubjectName $signingCertificateSubjectName `
        -TimestampServer $timestampUrl
}

Write-Host ""
Write-Host "Done. Output folder: $installerRoot"
Write-Host "EXE: $exePath"
Write-Host "MSI: $msiTargetPath"
