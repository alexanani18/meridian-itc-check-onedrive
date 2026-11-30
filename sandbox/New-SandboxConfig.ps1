#Requires -Version 7.0
<#
.SYNOPSIS
    Generates the Windows Sandbox configurations (.wsb) for building and validating the installer, and optionally starts one.

.DESCRIPTION
    Writes, under artifacts/sandbox (not in Git, paths are machine-specific):
      config/build.wsb     networking ON (downloads pinned, hash-verified tools); repository mapped READ-ONLY;
                           results to build-output/, download cache in cache/.
      config/validate.wsb  networking OFF, no .NET; maps build-output/ READ-ONLY and only the sandbox/ scripts READ-ONLY;
                           report to validation-results/.
    Nothing is installed on the host; the host's security settings are not changed.

.PARAMETER Launch
    None (default) only writes the files; Build or Validate also opens that sandbox.

.EXAMPLE
    pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Build
    pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Validate
#>
[CmdletBinding()]
param(
    [ValidateSet('None', 'Build', 'Validate')]
    [string]$Launch = 'None'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repo = Split-Path -Parent $PSScriptRoot
$root = Join-Path $repo 'artifacts\sandbox'
$paths = @{
    Config  = Join-Path $root 'config'
    Output  = Join-Path $root 'build-output'
    Results = Join-Path $root 'validation-results'
    Cache   = Join-Path $root 'cache'
}
foreach ($dir in $paths.Values) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }

function Esc([string]$value) { [System.Security.SecurityElement]::Escape($value) }

function MappedFolder([string]$hostFolder, [string]$sandboxFolder, [bool]$readOnly) {
    @"
    <MappedFolder>
      <HostFolder>$(Esc $hostFolder)</HostFolder>
      <SandboxFolder>$(Esc $sandboxFolder)</SandboxFolder>
      <ReadOnly>$($readOnly.ToString().ToLowerInvariant())</ReadOnly>
    </MappedFolder>
"@
}

# A visible console window, so progress and prompts can be followed inside the sandbox.
function LogonCommand([string]$title, [string]$script) {
    $cmd = "cmd.exe /c start `"$title`" powershell.exe -NoExit -NoProfile -ExecutionPolicy Bypass -File $script"
    "  <LogonCommand>`n    <Command>$(Esc $cmd)</Command>`n  </LogonCommand>"
}

$build = @"
<Configuration>
  <Networking>Enable</Networking>
  <MemoryInMB>8192</MemoryInMB>
  <vGPU>Disable</vGPU>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <MappedFolders>
$(MappedFolder $repo 'C:\src' $true)
$(MappedFolder $paths.Output 'C:\out' $false)
$(MappedFolder $paths.Cache 'C:\cache' $false)
  </MappedFolders>
$(LogonCommand 'Meridian - build' 'C:\src\sandbox\sandbox-build.ps1')
</Configuration>
"@

$validate = @"
<Configuration>
  <Networking>Disable</Networking>
  <MemoryInMB>4096</MemoryInMB>
  <vGPU>Disable</vGPU>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
$(MappedFolder $paths.Output 'C:\installer' $true)
$(MappedFolder (Join-Path $repo 'sandbox') 'C:\scripts' $true)
$(MappedFolder $paths.Results 'C:\results' $false)
  </MappedFolders>
$(LogonCommand 'Meridian - validare installer' 'C:\scripts\sandbox-validate.ps1')
</Configuration>
"@

$buildWsb = Join-Path $paths.Config 'build.wsb'
$validateWsb = Join-Path $paths.Config 'validate.wsb'
Set-Content -LiteralPath $buildWsb -Value $build -Encoding utf8
Set-Content -LiteralPath $validateWsb -Value $validate -Encoding utf8
foreach ($file in $buildWsb, $validateWsb) { [xml](Get-Content -LiteralPath $file -Raw) | Out-Null }   # well-formed check
Write-Host "Written: $buildWsb"
Write-Host "Written: $validateWsb"

if ($Launch -eq 'None') { return }

$sandboxExe = Join-Path $env:SystemRoot 'System32\WindowsSandbox.exe'
if (-not (Test-Path $sandboxExe)) {
    throw 'Windows Sandbox is not available yet (WindowsSandbox.exe missing). Restart Windows after enabling the feature.'
}
if (Get-Process -Name 'WindowsSandbox*' -ErrorAction SilentlyContinue) {
    throw 'A Windows Sandbox is already running; close it first (only one can run at a time).'
}

if ($Launch -eq 'Validate') {
    $resultFile = Join-Path $paths.Output 'build-result.json'
    if (-not (Test-Path $resultFile)) { throw 'No build output yet. Run with -Launch Build first.' }
    $buildResult = Get-Content -LiteralPath $resultFile -Raw | ConvertFrom-Json
    if ($buildResult.exitCode -ne 0) { throw "The last sandbox build failed at step '$($buildResult.step)': $($buildResult.error)" }

    $setup = Join-Path $paths.Output 'MeridianOneDriveMonitor_Setup.exe'
    $expected = ((Get-Content -LiteralPath "$setup.sha256" -Raw).Trim() -split '\s+')[0]
    $actual = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
    if ($expected -ine $actual) { throw "Installer checksum mismatch: expected $expected, got $actual." }
    Write-Host "Installer checksum OK: $($actual.ToLowerInvariant())"
}

Start-Process -FilePath ($Launch -eq 'Build' ? $buildWsb : $validateWsb)
Write-Host "Windows Sandbox started ($Launch). Follow the console window inside the sandbox."
