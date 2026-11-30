#Requires -Version 7.0
<#
.SYNOPSIS
    Builds, tests and publishes Meridian OneDrive Monitor, then compiles the per-user installer.

.DESCRIPTION
    Steps: check .NET SDK and Inno Setup, restore, Release build, all unit tests, self-contained single-file publish
    (profile win-x64-selfcontained), published executable checks, Inno Setup compile, SHA-256 checksum, summary.
    The installer is generated only when every previous step succeeds. Exit code 0 on success, 1 on any failure.

.EXAMPLE
    pwsh -File ./scripts/build-installer.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src/OneDriveMonitor/OneDriveMonitor.csproj'
$solution = Join-Path $repo 'MeridianOneDriveMonitor.sln'
$issFile = Join-Path $repo 'installer/MeridianOneDriveMonitor.iss'
$publishDir = Join-Path $repo 'artifacts/publish'
$installerDir = Join-Path $repo 'artifacts/installer'
$exeName = 'MeridianOneDriveMonitor.exe'
$setupName = 'MeridianOneDriveMonitor_Setup.exe'

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Write-Step([string]$text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

function Invoke-Native([string]$description, [scriptblock]$command) {
    & $command
    if ($LASTEXITCODE -ne 0) { throw "$description failed (exit code $LASTEXITCODE)." }
}

function Find-Dotnet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $default = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (Test-Path $default) { return $default }
    throw '.NET SDK not found. Install it with: winget install Microsoft.DotNet.SDK.10'
}

function Find-Iscc {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    # Inno Setup 6 registers its install folder in the standard uninstall key (per-user or per-machine install).
    $keys = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
            'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
            'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1'
    foreach ($key in $keys) {
        $location = (Get-ItemProperty -Path $key -Name InstallLocation -ErrorAction SilentlyContinue)?.InstallLocation
        if ($location -and (Test-Path (Join-Path $location 'ISCC.exe'))) { return Join-Path $location 'ISCC.exe' }
    }

    foreach ($dir in "$env:LOCALAPPDATA\Programs\Inno Setup 6", "${env:ProgramFiles(x86)}\Inno Setup 6", "$env:ProgramFiles\Inno Setup 6") {
        if (Test-Path (Join-Path $dir 'ISCC.exe')) { return Join-Path $dir 'ISCC.exe' }
    }
    throw 'Inno Setup 6 (ISCC.exe) not found. Install it with: winget install JRSoftware.InnoSetup'
}

# "dotnet test" exits with 0 when no test could be loaded or matched, so the TRX counters are checked as well.
function Invoke-Tests([string]$name, [int]$minimumExecuted, [string[]]$extraArgs) {
    $resultsDir = Join-Path $repo 'artifacts/test-results'
    $trxName = "$name.trx"
    $trxPath = Join-Path $resultsDir $trxName
    Remove-Item -LiteralPath $trxPath -ErrorAction SilentlyContinue

    & $dotnet test $solution -c Release --no-build --logger "trx;LogFileName=$trxName" --results-directory $resultsDir @extraArgs
    $exitCode = $LASTEXITCODE
    if (-not (Test-Path -LiteralPath $trxPath)) { throw "Tests '$name': no result file was produced (exit code $exitCode)." }

    [xml]$trx = Get-Content -LiteralPath $trxPath -Raw
    $c = $trx.TestRun.ResultSummary.Counters
    $executed = [int]$c.executed; $passed = [int]$c.passed; $failed = [int]$c.failed + [int]$c.error + [int]$c.timeout + [int]$c.aborted
    Write-Host "Tests '$name': total=$($c.total) executed=$executed passed=$passed failed=$failed"
    if ($exitCode -ne 0 -or $failed -gt 0) { throw "Tests '$name' failed (exit code $exitCode, $failed failed)." }
    if ($executed -lt $minimumExecuted) {
        throw "Tests '$name': only $executed executed, expected at least $minimumExecuted (test assembly blocked or not discovered?)."
    }
}

function Reset-Directory([string]$path) {
    # Only the build output folders under artifacts/ are cleaned.
    if (Test-Path $path) { Get-ChildItem -LiteralPath $path -Force | Remove-Item -Recurse -Force }
    else { New-Item -ItemType Directory -Path $path | Out-Null }
}

$started = Get-Date
try {
    Write-Step 'Checking .NET SDK'
    $dotnet = Find-Dotnet
    $sdks = & $dotnet --list-sdks
    if (-not ($sdks | Where-Object { $_ -match '^10\.' })) { throw ".NET 10 SDK not found. Installed SDKs:`n$($sdks -join "`n")" }
    $sdkVersion = (& $dotnet --version).Trim()
    Write-Host "dotnet: $dotnet (SDK $sdkVersion)"

    Write-Step 'Checking Inno Setup'
    $iscc = Find-Iscc
    Write-Host "ISCC: $iscc"

    [xml]$csproj = Get-Content -LiteralPath $project -Raw
    $version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid or missing <Version> in $project : '$version'." }
    Write-Host "Application version: $version"

    # A stale installer from an earlier run must never survive a failed build.
    Reset-Directory $installerDir

    Write-Step 'Restoring NuGet packages'
    Invoke-Native 'dotnet restore' { & $dotnet restore $solution }

    Write-Step 'Building (Release)'
    Invoke-Native 'dotnet build' { & $dotnet build $solution -c Release --no-restore }

    Write-Step 'Running tests'
    Invoke-Tests 'unit' 1 @()

    Write-Step 'Publishing (win-x64, self-contained, single file)'
    Reset-Directory $publishDir
    Invoke-Native 'dotnet publish' { & $dotnet publish $project -p:PublishProfile=win-x64-selfcontained -o $publishDir }

    Write-Step 'Verifying the published executable'
    $exePath = Join-Path $publishDir $exeName
    $files = @(Get-ChildItem -LiteralPath $publishDir -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne $exeName) {
        throw "Publish output must contain only $exeName. Found: $($files.Name -join ', ')"
    }
    $info = (Get-Item -LiteralPath $exePath).VersionInfo
    if ($info.ProductVersion -ne $version) { throw "Executable ProductVersion '$($info.ProductVersion)' differs from project version '$version'." }
    if ($info.CompanyName -ne 'Meridian-ITC') { throw "Unexpected CompanyName '$($info.CompanyName)'." }
    $exeSize = (Get-Item -LiteralPath $exePath).Length
    if ($exeSize -lt 50MB) { throw "Executable is too small ($exeSize bytes) for a self-contained build." }
    # Published-output tests (skipped in the normal run): only the distribution checks, no Task Scheduler changes.
    $env:MERIDIAN_INTEGRATION = '1'
    $env:MERIDIAN_PUBLISHED_DIR = $publishDir
    try {
        Invoke-Tests 'published-exe' 2 @('--filter', 'FullyQualifiedName~DistributionTests|FullyQualifiedName~DistributionIdentityTests')
    }
    finally {
        Remove-Item Env:MERIDIAN_INTEGRATION, Env:MERIDIAN_PUBLISHED_DIR -ErrorAction SilentlyContinue
    }
    Write-Host "OK: $exeName $($info.ProductVersion), $([math]::Round($exeSize / 1MB, 1)) MB"

    Write-Step 'Compiling the installer (Inno Setup)'
    Invoke-Native 'ISCC' { & $iscc "/DAppVersion=$version" /Q $issFile }
    $setupPath = Join-Path $installerDir $setupName
    if (-not (Test-Path -LiteralPath $setupPath)) { throw "Installer was not generated: $setupPath" }

    Write-Step 'Generating SHA-256 checksum'
    $hash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashPath = "$setupPath.sha256"
    # sha256sum-compatible format: "<hash> *<file name>"
    Set-Content -LiteralPath $hashPath -Value "$hash *$setupName" -Encoding ascii -NoNewline

    $setupSize = (Get-Item -LiteralPath $setupPath).Length
    Write-Host "`n================ Summary ================" -ForegroundColor Green
    Write-Host "Version:      $version"
    Write-Host "Executable:   $exePath ($([math]::Round($exeSize / 1MB, 1)) MB)"
    Write-Host "Installer:    $setupPath ($([math]::Round($setupSize / 1MB, 1)) MB)"
    Write-Host "SHA-256:      $hash"
    Write-Host "Checksum:     $hashPath"
    Write-Host "Duration:     $([math]::Round(((Get-Date) - $started).TotalSeconds)) s"
    Write-Host 'Signed:       no (Windows SmartScreen / Smart App Control may warn; see docs/GHID-INSTALARE.md)'
    exit 0
}
catch {
    Write-Host "`nBUILD FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host 'The installer was not generated (or is incomplete) and must not be distributed.' -ForegroundColor Red
    exit 1
}
