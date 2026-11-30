# Runs INSIDE the build Windows Sandbox (Windows PowerShell 5.1, the only shell available there at first).
# Installs the pinned tools (hash-verified), builds and tests in a private copy of the repository, then exports the results.
# Mapped folders (see sandbox/New-SandboxConfig.ps1): C:\src = repository (read-only), C:\out = results, C:\cache = download cache.
# Nothing here runs on the host.
param(
    [string]$Source = 'C:\src',
    [string]$Out = 'C:\out',
    [string]$Cache = 'C:\cache'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # Invoke-WebRequest is very slow with the progress bar in 5.1
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$work = 'C:\work'
$tools = 'C:\tools'
$started = Get-Date
$result = [ordered]@{ startedAt = $started.ToString('o'); exitCode = 1; step = 'init'; error = $null }

# The results folder is a mapped host folder: only its own content is cleared.
New-Item -ItemType Directory -Force -Path $Out, $Cache, $tools | Out-Null
Get-ChildItem -LiteralPath $Out -Force | Remove-Item -Recurse -Force
Start-Transcript -Path (Join-Path $Out 'build-log.txt') | Out-Null

function Save-Result {
    $result.finishedAt = (Get-Date).ToString('o')
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Out 'build-result.json') -Encoding UTF8
}

function Get-VerifiedFile($tool) {
    $name = Split-Path -Leaf ([Uri]$tool.Url).AbsolutePath
    $path = Join-Path $Cache $name
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm $tool.Algorithm).Hash -ne $tool.Hash) {
            Write-Host "Cached $name does not match the pinned hash; downloading again."
            Remove-Item -LiteralPath $path -Force
        }
    }
    if (-not (Test-Path -LiteralPath $path)) {
        Write-Host "Downloading $($tool.Url)"
        Invoke-WebRequest -Uri $tool.Url -OutFile $path -UseBasicParsing
    }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm $tool.Algorithm).Hash
    if ($actual -ne $tool.Hash) {
        Remove-Item -LiteralPath $path -Force
        throw "Hash mismatch for $name ($($tool.Algorithm)): expected $($tool.Hash), got $actual. File discarded."
    }
    Write-Host "Verified $name ($($tool.Algorithm))."
    return $path
}

try {
    $pins = Import-PowerShellDataFile -LiteralPath (Join-Path $Source 'sandbox\tools.psd1')
    $result.tools = @{ PowerShell = $pins.PowerShell.Version; DotnetSdk = $pins.DotnetSdk.Version; InnoSetup = $pins.InnoSetup.Version }
    try { $result.smartAppControl = [string](Get-MpComputerStatus).SmartAppControlState } catch { $result.smartAppControl = 'unknown' }

    $result.step = 'tools'
    $pwshZip = Get-VerifiedFile $pins.PowerShell
    Expand-Archive -LiteralPath $pwshZip -DestinationPath "$tools\pwsh" -Force
    $sdkZip = Get-VerifiedFile $pins.DotnetSdk
    Expand-Archive -LiteralPath $sdkZip -DestinationPath "$tools\dotnet" -Force
    $innoExe = Get-VerifiedFile $pins.InnoSetup
    $inno = Start-Process -FilePath $innoExe -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER' -PassThru -Wait
    if ($inno.ExitCode -ne 0) { throw "Inno Setup installation failed (exit code $($inno.ExitCode))." }

    $env:PATH = "$tools\dotnet;$tools\pwsh;$env:PATH"
    $env:DOTNET_ROOT = "$tools\dotnet"
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'

    # Private, writable copy of the repository (the mapped source stays read-only).
    $result.step = 'copy'
    robocopy $Source $work /MIR /XD bin obj .vs .git artifacts /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Copying the repository failed (robocopy exit code $LASTEXITCODE)." }

    $result.step = 'build-installer'
    # Native tools may write to stderr; in Windows PowerShell 5.1 that is a terminating error under 'Stop'. Exit codes decide.
    $ErrorActionPreference = 'Continue'
    & "$tools\pwsh\pwsh.exe" -NoProfile -File "$work\scripts\build-installer.ps1"
    $buildExit = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    $result.buildInstallerExitCode = $buildExit

    # Test results are exported even when the build fails.
    if (Test-Path "$work\artifacts\test-results") { Copy-Item "$work\artifacts\test-results" (Join-Path $Out 'test-results') -Recurse }
    if ($buildExit -ne 0) { throw "build-installer.ps1 failed (exit code $buildExit). The installer was not exported." }

    $result.step = 'export'
    Copy-Item "$work\artifacts\installer\MeridianOneDriveMonitor_Setup.exe", "$work\artifacts\installer\MeridianOneDriveMonitor_Setup.exe.sha256" $Out
    $result.installerSha256 = (Get-FileHash (Join-Path $Out 'MeridianOneDriveMonitor_Setup.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
    $result.installerBytes = (Get-Item (Join-Path $Out 'MeridianOneDriveMonitor_Setup.exe')).Length

    # TEST ONLY: same executable packaged as a higher version, to validate upgrade and downgrade refusal. Never distribute it.
    $result.step = 'test-only-installer'
    $testDir = Join-Path $Out 'test-only'
    New-Item -ItemType Directory -Force -Path $testDir | Out-Null
    $iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
    $ErrorActionPreference = 'Continue'
    & $iscc '/DAppVersion=1.0.1' "/O$testDir" '/FMeridianOneDriveMonitor_Setup_TEST-ONLY-1.0.1' /Q "$work\installer\MeridianOneDriveMonitor.iss"
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE -ne 0) { throw "Test-only installer compile failed (exit code $LASTEXITCODE)." }
    Set-Content -LiteralPath (Join-Path $testDir 'README.txt') -Encoding UTF8 -Value 'TEST ONLY - do not distribute. Same application executable (1.0.0) packaged as installer version 1.0.1 to test upgrade and downgrade refusal.'

    $result.exitCode = 0
    $result.step = 'done'
}
catch {
    $result.error = $_.Exception.Message
    Write-Host "`nSANDBOX BUILD FAILED at step '$($result.step)': $($result.error)" -ForegroundColor Red
}
finally {
    Save-Result
    Stop-Transcript | Out-Null
}

if ($result.exitCode -eq 0) {
    Write-Host "`nSANDBOX BUILD OK. Results exported to the host folder artifacts\sandbox\build-output." -ForegroundColor Green
    Write-Host 'Close this sandbox, then on the host run: pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Validate'
}
else {
    Write-Host 'See build-log.txt and build-result.json in artifacts\sandbox\build-output on the host.' -ForegroundColor Yellow
}
exit $result.exitCode
