# Runs INSIDE the validation Windows Sandbox (Windows PowerShell 5.1, no network, no .NET SDK/runtime).
# Drives the installer scenarios: automatic checks where possible, short prompts where a human must look or click
# (the terms page cannot be skipped, so every install is interactive by design).
# Mapped folders (see sandbox/New-SandboxConfig.ps1): C:\installer = build output (read-only), C:\results = report.
param(
    [string]$InstallerDir = 'C:\installer',
    [string]$ResultsDir = 'C:\results'
)

$ErrorActionPreference = 'Stop'

$appName = 'Meridian OneDrive Monitor'
$exeName = 'MeridianOneDriveMonitor.exe'
$appIdKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{98649B7A-43D2-4BBE-9B13-1867E77B1109}_is1'
$taskName = 'Meridian.OneDriveMonitor'
$installDir = Join-Path $env:LOCALAPPDATA 'Programs\Meridian-ITC\OneDriveMonitor'
$installedExe = Join-Path $installDir $exeName
$dataDir = Join-Path $env:LOCALAPPDATA 'Meridian-ITC\OneDriveMonitor'
$configFile = Join-Path $dataDir 'config.json'
$historyFile = Join-Path $dataDir 'history.jsonl'
$startMenuLnk = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\$appName.lnk"
$desktopLnk = Join-Path ([Environment]::GetFolderPath('Desktop')) "$appName.lnk"
$setup = Join-Path $InstallerDir 'MeridianOneDriveMonitor_Setup.exe'
$setupTest = Join-Path $InstallerDir 'test-only\MeridianOneDriveMonitor_Setup_TEST-ONLY-1.0.1.exe'
$sentinelDir = Join-Path $env:USERPROFILE 'OneDrive\Meridian-sentinel'

New-Item -ItemType Directory -Force -Path $ResultsDir | Out-Null
Get-ChildItem -LiteralPath $ResultsDir -Force | Remove-Item -Recurse -Force
Start-Transcript -Path (Join-Path $ResultsDir 'validation-log.txt') | Out-Null
$results = New-Object System.Collections.Generic.List[object]

# ---------- helpers ----------
function Add-Result([string]$id, [string]$name, [string]$status, [string]$detail = '') {
    $results.Add([pscustomobject]@{ Id = $id; Check = $name; Status = $status; Detail = $detail })
    $color = @{ PASS = 'Green'; FAIL = 'Red'; WARN = 'Yellow'; 'NOT TESTED' = 'DarkGray' }[$status]
    Write-Host ("  [{0,-10}] {1} {2} {3}" -f $status, $id, $name, $(if ($detail) { "- $detail" })) -ForegroundColor $color
}

function Test-Check([string]$id, [string]$name, [scriptblock]$test) {
    try {
        $outcome = & $test
        if ($outcome -is [string]) { Add-Result $id $name 'FAIL' $outcome }      # a string explains the failure
        elseif ($outcome) { Add-Result $id $name 'PASS' }
        else { Add-Result $id $name 'FAIL' }
    }
    catch { Add-Result $id $name 'FAIL' $_.Exception.Message }
}

function Ask([string]$id, [string]$question) {
    while ($true) {
        $answer = (Read-Host "  $id $question [d = da / n = nu / s = nu am verificat]").Trim().ToLowerInvariant()
        switch ($answer) {
            'd' { Add-Result $id $question 'PASS'; return }
            'n' { $why = Read-Host '  Ce ai observat?'; Add-Result $id $question 'FAIL' $why; return }
            's' { Add-Result $id $question 'NOT TESTED'; return }
        }
    }
}

function Write-Phase([string]$title, [string[]]$instructions = @()) {
    Write-Host "`n=== $title ===" -ForegroundColor Cyan
    foreach ($line in $instructions) { Write-Host "  - $line" }
}

# Waits only for the setup process itself (Start-Process -Wait would also wait for the app it launches).
function Invoke-Setup([string]$path, [string[]]$arguments, [string]$logName) {
    $all = @($arguments) + "/LOG=`"$(Join-Path $ResultsDir $logName)`""
    $p = Start-Process -FilePath $path -ArgumentList $all -PassThru
    $null = $p.Handle   # keeps the handle so ExitCode is available after exit (Windows PowerShell quirk)
    $p.WaitForExit()
    return $p.ExitCode
}

function Get-AppProcess { @(Get-Process -Name 'MeridianOneDriveMonitor' -ErrorAction SilentlyContinue) }

function Wait-Until([scriptblock]$condition, [int]$seconds) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 500 }
    return [bool](& $condition)
}

function Get-TaskCommand {
    # cmd handles the stderr redirect: in Windows PowerShell 5.1 native stderr is a terminating error under 'Stop'.
    $xml = cmd.exe /c "schtasks.exe /Query /TN $taskName /XML 2>nul"
    if ($LASTEXITCODE -ne 0) { return $null }
    $doc = [xml]($xml -join "`n")
    return [pscustomobject]@{ Command = $doc.Task.Actions.Exec.Command; Arguments = $doc.Task.Actions.Exec.Arguments }
}

function Get-ShortcutTarget([string]$path) { (New-Object -ComObject WScript.Shell).CreateShortcut($path).TargetPath }

function Get-UninstallEntries {
    $roots = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall',
             'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
    @(foreach ($root in $roots) {
        Get-ChildItem $root -ErrorAction SilentlyContinue | Get-ItemProperty -ErrorAction SilentlyContinue |
            Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like "$appName*" }
    })
}

function Get-Config { Get-Content -LiteralPath $configFile -Raw -Encoding UTF8 | ConvertFrom-Json }

function Get-SentinelState {
    (Get-ChildItem -LiteralPath $sentinelDir -Recurse -File | Sort-Object FullName |
        ForEach-Object { "$($_.FullName)|$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)" }) -join ';'
}

# History lines are JSON with escaped non-ASCII text: decode before matching.
function Test-RecentInstallerStop([int]$lines) {
    $recent = Get-Content -LiteralPath $historyFile -Encoding UTF8 | Select-Object -Last $lines
    return [bool]($recent | Where-Object { ($_ | ConvertFrom-Json | Out-String) -match 'installer' })
}

function Get-HistoryLineCount { if (Test-Path $historyFile) { @(Get-Content -LiteralPath $historyFile -Encoding UTF8).Count } else { 0 } }

try {
    # ---------- 0. environment ----------
    Write-Phase '0. Mediu de test'
    Test-Check 'E1' 'Installerul și suma SHA-256 sunt prezente' { (Test-Path $setup) -and (Test-Path "$setup.sha256") }
    Test-Check 'E2' 'Suma SHA-256 a installerului corespunde' {
        $expected = ((Get-Content -LiteralPath "$setup.sha256" -Raw).Trim() -split '\s+')[0]
        $actual = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
        if ($expected -ieq $actual) { $true } else { "așteptat $expected, calculat $actual" }
    }
    Test-Check 'E3' 'Nu există .NET (runtime sau SDK) în Sandbox' {
        $found = @('dotnet\shared\Microsoft.NETCore.App', 'dotnet\shared\Microsoft.WindowsDesktop.App') |
            Where-Object { Test-Path (Join-Path $env:ProgramFiles $_) }
        if ($found -or (Get-Command dotnet -ErrorAction SilentlyContinue)) { "găsit: $($found -join ', ')" } else { $true }
    }
    try { $sac = [string](Get-MpComputerStatus).SmartAppControlState } catch { $sac = 'necunoscut' }
    Add-Result 'E4' "Smart App Control în Sandbox: $sac" 'PASS' 'informativ'
    $hasTestInstaller = Test-Path $setupTest
    if (-not $hasTestInstaller) { Add-Result 'E5' 'Installerul TEST-ONLY 1.0.1 este prezent' 'WARN' 'actualizarea și downgrade-ul vor fi NOT TESTED' }

    # Simulated OneDrive folder: must stay byte-identical through every scenario.
    New-Item -ItemType Directory -Force -Path "$sentinelDir\sub" | Out-Null
    Set-Content -LiteralPath "$sentinelDir\document.txt" -Value 'Fisier OneDrive de test - nu trebuie modificat.' -Encoding UTF8
    Set-Content -LiteralPath "$sentinelDir\sub\date.csv" -Value 'a,b,c' -Encoding UTF8
    $sentinelBefore = Get-SentinelState

    # ---------- 1. silent install refused ----------
    Write-Phase '1. Instalarea silențioasă trebuie refuzată (automat)'
    foreach ($mode in '/VERYSILENT', '/SILENT') {
        $code = Invoke-Setup $setup @($mode, '/SUPPRESSMSGBOXES', '/NORESTART') "setup-silent-$($mode.Trim('/')).log"
        Test-Check "S$mode" "Setup $mode /SUPPRESSMSGBOXES este refuzat" {
            if ($code -eq 0) { 'exit code 0' }
            elseif (Test-Path $appIdKey) { 'aplicația a fost înregistrată' }
            elseif (Test-Path $installedExe) { 'executabilul a fost copiat' }
            else { $true }
        }
    }

    # ---------- 2. first install ----------
    Write-Phase '2. Prima instalare (interactiv)' @(
        'Pe pagina de termeni: verifică diacriticele; butonul Următorul trebuie să fie dezactivat până alegi „Accept”.',
        'Alege întâi „Nu accept” și verifică că nu poți continua; apoi „Accept”.',
        "La locație: scrie întâi $sentinelDir și apasă Următorul - trebuie refuzat (folder OneDrive). Apoi revino la locația implicită.",
        'Bifează AMBELE opțiuni: scurtătură pe Desktop și pornire odată cu Windows.',
        'La final lasă bifat „Pornește Meridian OneDrive Monitor” și apasă Finalizare.')
    Read-Host '  Apasă Enter pentru a porni installerul'
    # Sandbox has no OneDrive: point the variable at the simulated folder so the installer's OneDrive check applies.
    $env:OneDrive = Split-Path -Parent $sentinelDir
    $code = Invoke-Setup $setup @() 'setup-1-install.log'
    Test-Check 'I1' 'Setup s-a încheiat cu succes (exit code 0)' { if ($code -eq 0) { $true } else { "exit code $code" } }
    Ask 'M1' 'Termenii au fost afișați complet, cu diacritice corecte (ă, â, î, ș, ț)?'
    Ask 'M2' 'Următorul a fost dezactivat până la „Accept”, iar cu „Nu accept” nu s-a putut continua?'
    Ask 'M7' 'Folderul din OneDrive a fost refuzat cu un mesaj clar?'
    Ask 'M3' 'Asistentul a avut pașii: bun venit, termeni, locație, opțiuni, rezumat, instalare, final (în română, cu iconița și imaginea Meridian)?'
    Test-Check 'I2' 'Executabilul este în folderul implicit' { Test-Path $installedExe }
    Test-Check 'I3' 'Intrare în Installed Apps: versiune 1.0.0, publisher Meridian-ITC, locația corectă' {
        $k = Get-ItemProperty $appIdKey
        if ($k.DisplayVersion -ne '1.0.0') { "DisplayVersion=$($k.DisplayVersion)" }
        elseif ($k.Publisher -ne 'Meridian-ITC') { "Publisher=$($k.Publisher)" }
        elseif ($k.InstallLocation.TrimEnd('\') -ne $installDir) { "InstallLocation=$($k.InstallLocation)" }
        else { $true }
    }
    Test-Check 'I4' 'Scurtătura din Start Menu indică executabilul instalat' { (Get-ShortcutTarget $startMenuLnk) -eq $installedExe }
    Test-Check 'I5' 'Scurtătura de pe Desktop indică executabilul instalat' { (Get-ShortcutTarget $desktopLnk) -eq $installedExe }
    Test-Check 'I6' 'Aplicația rulează din folderul instalat' {
        if (Wait-Until { (Get-AppProcess | Where-Object { $_.Path -eq $installedExe }).Count -eq 1 } 30) { $true } else { 'procesul nu a fost găsit' }
    }
    Test-Check 'I7' "Sarcina $taskName există și pornește executabilul instalat" {
        $t = Get-TaskCommand
        if (-not $t) { 'sarcina lipsește' } elseif ($t.Command -ne $installedExe) { "Command=$($t.Command)" } else { $true }
    }
    Test-Check 'I8' 'config.json: StartWithWindows = true' { (Get-Config).StartWithWindows -eq $true }
    Test-Check 'I9' 'Executabilul este separat de datele aplicației' { -not $installedExe.StartsWith($dataDir, [StringComparison]::OrdinalIgnoreCase) }
    Write-Host '  Uită-te la System Tray (săgeata ^ de lângă ceas dacă bulina nu se vede).'
    Ask 'M4' 'Bulina aplicației este vizibilă în System Tray?'
    Ask 'M5' 'Dublu-clic pe bulină deschide fereastra principală?'
    Ask 'M6' 'În fereastra principală → Setări: pornirea automată apare Activată?'

    # ---------- 3. shortcut works ----------
    Write-Phase '3. Scurtătura pornește aplicația' @(
        'Închide aplicația din System Tray (Închide aplicația → confirmă).',
        'Apoi pornește aplicația din scurtătura de pe Desktop.')
    Read-Host '  Apasă Enter după ce ai pornit-o din scurtătură'
    Test-Check 'I10' 'Aplicația rulează după pornirea din scurtătură' {
        if (Wait-Until { (Get-AppProcess | Where-Object { $_.Path -eq $installedExe }).Count -eq 1 } 30) { $true } else { 'procesul nu a fost găsit' }
    }

    # ---------- 4. controlled shutdown + markers for config preservation ----------
    Write-Phase '4. Închidere controlată și marcarea configurației (automat)'
    $p = Start-Process -FilePath $installedExe -ArgumentList '--shutdown' -PassThru -Wait
    Test-Check 'C1' '--shutdown închide aplicația controlat (exit code 0)' {
        if ($p.ExitCode -ne 0) { "exit code $($p.ExitCode)" } elseif ((Get-AppProcess).Count -ne 0) { 'procesul încă rulează' } else { $true }
    }
    Test-Check 'C2' 'Istoricul înregistrează închiderea cerută de installer' {
        Test-RecentInstallerStop 3
    }
    $config = Get-Config
    $config.CheckIntervalMinutes = 17
    $config.RemindersEnabled = $false
    [IO.File]::WriteAllText($configFile, ($config | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
    $historyBefore = Get-HistoryLineCount
    Write-Host "  Marcaj: CheckIntervalMinutes=17, RemindersEnabled=false; istoric: $historyBefore linii."

    # ---------- 5. reinstall same version ----------
    Write-Phase '5. Reinstalarea aceleiași versiuni (interactiv)' @(
        'Acceptă termenii. Pagina de locație NU trebuie să apară (se folosește instalarea existentă).',
        'Lasă opțiunile NEBIFATE. La final lasă bifat „Pornește …”.')
    Read-Host '  Apasă Enter pentru a porni installerul'
    $code = Invoke-Setup $setup @() 'setup-2-reinstall.log'
    Test-Check 'R1' 'Reinstalarea s-a încheiat cu succes' { if ($code -eq 0) { $true } else { "exit code $code" } }
    Ask 'R2' 'Pagina de alegere a locației a fost omisă?'
    Test-Check 'R3' 'O singură intrare în Installed Apps' { $n = @(Get-UninstallEntries).Count; if ($n -eq 1) { $true } else { "$n intrări" } }
    Test-Check 'R4' 'Un singur executabil instalat, în același folder' {
        $n = @(Get-ChildItem -LiteralPath $installDir -Filter $exeName).Count; if ($n -eq 1) { $true } else { "$n executabile" }
    }
    Test-Check 'R5' 'Configurația a fost păstrată (marcajul există)' { $c = Get-Config; $c.CheckIntervalMinutes -eq 17 -and $c.RemindersEnabled -eq $false }
    Test-Check 'R6' 'Pornirea automată existentă a rămas neschimbată' { (Get-TaskCommand).Command -eq $installedExe }
    Test-Check 'R7' 'Aplicația rulează din nou' { Wait-Until { (Get-AppProcess).Count -eq 1 } 30 }

    # ---------- 6. upgrade ----------
    if ($hasTestInstaller) {
        Write-Phase '6. Actualizare la versiunea 1.0.1 (installer TEST-ONLY, interactiv)' @(
            'Aplicația rulează acum: installerul trebuie să o închidă singur, fără mesaj de eroare.',
            'Acceptă termenii, lasă opțiunile nebifate. La final lasă bifat „Pornește …”.')
        Read-Host '  Apasă Enter pentru a porni installerul'
        $code = Invoke-Setup $setupTest @() 'setup-3-upgrade.log'
        Test-Check 'U1' 'Actualizarea s-a încheiat cu succes' { if ($code -eq 0) { $true } else { "exit code $code" } }
        Test-Check 'U2' 'Installed Apps arată versiunea 1.0.1' { (Get-ItemProperty $appIdKey).DisplayVersion -eq '1.0.1' }
        Test-Check 'U3' 'Același folder, o singură intrare' {
            $n = @(Get-UninstallEntries).Count
            if (-not (Test-Path $installedExe)) { 'executabilul lipsește din folderul instalat' } elseif ($n -ne 1) { "$n intrări" } else { $true }
        }
        Test-Check 'U4' 'Configurația a fost păstrată' { $c = Get-Config; $c.CheckIntervalMinutes -eq 17 -and $c.RemindersEnabled -eq $false }
        Test-Check 'U5' 'Istoricul a fost păstrat (nu are mai puține linii)' { (Get-HistoryLineCount) -ge $historyBefore }
        Test-Check 'U6' 'Aplicația pornită a fost închisă controlat de installer' {
            Test-RecentInstallerStop 6
        }
        Test-Check 'U7' 'Pornirea automată indică în continuare executabilul instalat' { (Get-TaskCommand).Command -eq $installedExe }

        # ---------- 7. downgrade ----------
        Write-Phase '7. Downgrade la 1.0.0 trebuie refuzat (interactiv)' @('Ar trebui să apară un mesaj că există o versiune mai nouă. Apasă OK.')
        Read-Host '  Apasă Enter pentru a porni installerul 1.0.0'
        $code = Invoke-Setup $setup @() 'setup-4-downgrade.log'
        Ask 'D1' 'A apărut mesajul că versiunea instalată (1.0.1) este mai nouă?'
        Test-Check 'D2' 'Setup 1.0.0 nu s-a încheiat cu succes' { if ($code -ne 0) { $true } else { 'exit code 0' } }
        Test-Check 'D3' 'Versiunea instalată a rămas 1.0.1' { (Get-ItemProperty $appIdKey).DisplayVersion -eq '1.0.1' }
    }
    else {
        foreach ($id in 'U1', 'D1') { Add-Result $id 'Actualizare / downgrade' 'NOT TESTED' 'lipsește installerul TEST-ONLY' }
    }

    # ---------- 8. uninstall ----------
    Write-Phase '8. Dezinstalare (automat, cu aplicația pornită)'
    if ((Get-AppProcess).Count -eq 0) { Start-Process -FilePath $installedExe; $null = Wait-Until { (Get-AppProcess).Count -eq 1 } 30 }
    $uninstaller = ((Get-ItemProperty $appIdKey).UninstallString).Trim('"')
    # The uninstaller copies itself to a temporary folder and exits at once: completion is detected by polling.
    $null = Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$(Join-Path $ResultsDir 'uninstall.log')`"" -PassThru
    $done = Wait-Until { -not (Test-Path $appIdKey) -and -not (Test-Path $installedExe) } 180
    Test-Check 'X1' 'Dezinstalarea s-a încheiat (intrarea și executabilul au dispărut)' { $done }
    # The uninstaller removes the folder only after deleting its own files (it retries after a short delay).
    Test-Check 'X2' 'Folderul de instalare a fost eliminat' {
        if (Wait-Until { -not (Test-Path $installDir) } 60) { $true } else { "folderul există după 60 s: $installDir" }
    }
    Test-Check 'X3' 'Scurtăturile au fost eliminate' { -not (Test-Path $startMenuLnk) -and -not (Test-Path $desktopLnk) }
    Test-Check 'X4' "Sarcina $taskName a fost eliminată" { -not (Get-TaskCommand) }
    Test-Check 'X5' 'Aplicația nu mai rulează' { (Get-AppProcess).Count -eq 0 }
    Test-Check 'X6' 'Nicio intrare rămasă în Installed Apps' { $n = @(Get-UninstallEntries).Count; if ($n -eq 0) { $true } else { "$n intrări" } }
    Test-Check 'X7' 'Datele aplicației au fost păstrate (config, istoric, jurnale)' {
        (Test-Path $configFile) -and (Test-Path $historyFile) -and (Test-Path (Join-Path $dataDir 'Logs')) -and (Get-Config).CheckIntervalMinutes -eq 17
    }
    Test-Check 'X8' 'Folderul OneDrive simulat este neatins' { if ((Get-SentinelState) -eq $sentinelBefore) { $true } else { 'conținut modificat' } }
    Ask 'X9' 'Aplicația a dispărut din Setări → Aplicații → Aplicații instalate?'

    Add-Result 'N1' 'Pornirea automată după un logon real' 'NOT TESTED' 'Sandbox nu permite deconectare/reconectare; se verifică pe un PC real (VALIDARE-INAINTE-DE-DISTRIBUIRE.md #9)'
}
catch {
    Add-Result 'ERR' 'Eroare neașteptată în scriptul de validare' 'FAIL' $_.Exception.Message
}
finally {
    $results | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath (Join-Path $ResultsDir 'validation-results.json') -Encoding UTF8
    $md = @('# Validare installer în Windows Sandbox', '', "Data: $(Get-Date -Format 'yyyy-MM-dd HH:mm')", '',
            '| Id | Verificare | Status | Detalii |', '| --- | --- | --- | --- |')
    $md += $results | ForEach-Object { "| $($_.Id) | $($_.Check) | $($_.Status) | $($_.Detail -replace '\|', '/') |" }
    $md | Set-Content -LiteralPath (Join-Path $ResultsDir 'validation-results.md') -Encoding UTF8
    Stop-Transcript | Out-Null
}

$summary = $results | Group-Object Status | ForEach-Object { "$($_.Name)=$($_.Count)" }
Write-Host "`nRezultat: $($summary -join ', '). Raport: artifacts\sandbox\validation-results\validation-results.md (pe host)." -ForegroundColor Cyan
if ($results.Status -contains 'FAIL') { exit 1 } else { exit 0 }
