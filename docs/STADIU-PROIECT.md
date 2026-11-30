# Stadiul proiectului – installer 1.0.0 (2026-11-30)

## Realizat

- **Installer per utilizator** (Inno Setup 6.7.3, `installer/MeridianOneDriveMonitor.iss`): română, termeni obligatorii (`TERMS-AND-CONDITIONS.txt`),
  instalare silențioasă refuzată, folder implicit `%LOCALAPPDATA%\Programs\Meridian-ITC\OneDriveMonitor`, scurtătură Start Menu, Desktop opțional,
  pornire cu Windows opțională (nebifată), înregistrare în Installed Apps, AppId permanent, refuz downgrade, dezinstalare care păstrează datele.
- **Comenzi pentru installer în aplicație**: `--enable-startup`, `--shutdown`, `--uninstall --silent` (același mecanism Task Scheduler, fără al doilea).
- **Build automat**: `pwsh -File ./scripts/build-installer.ps1` (eșuează dacă nu rulează niciun test).
- **Infrastructură Windows Sandbox**: build cu unelte verificate prin hash și validare ghidată a instalării, vezi [TESTARE-SANDBOX.md](TESTARE-SANDBOX.md).
- **Decizie**: aplicația și installerul rămân **nesemnate** (în afara MVP); limitările SmartScreen / Smart App Control sunt documentate în
  [DECIZII-DISTRIBUIRE.md](DECIZII-DISTRIBUIRE.md).

## Stadiul verificărilor

| Verificare | Status |
| --- | --- |
| Build Release (aplicație + teste) | PASS |
| Teste existente înainte de modificări (492 trecute, 4 sărite) | PASS |
| Teste după modificări, inclusiv `InstallerCommandTests` | NOT TESTED – DLL-ul de teste este blocat de Smart App Control pe calculatorul de dezvoltare |
| Publicare self-contained single-file | PASS |
| Compilare installer (0 avertismente) | PASS |
| `--shutdown` pe executabilul publicat, cu o instanță veche pornită | PASS |
| Scripturile Sandbox: parsare PowerShell 7 și 5.1, funcții ajutătoare | PASS |
| Build și teste în Windows Sandbox | NOT TESTED – Sandbox disponibil după repornire |
| Installer: termeni, silent, instalare, System Tray, scurtături, pornire automată, reinstalare, actualizare, downgrade, dezinstalare | NOT TESTED |
| Instalare fără .NET Runtime | NOT TESTED |
| Checksum SHA-256 al installerului final | NOT TESTED – installerul final nu a fost generat (testele nu au putut rula) |
| Verificările de pe un calculator real ([VALIDARE-INAINTE-DE-DISTRIBUIRE.md](VALIDARE-INAINTE-DE-DISTRIBUIRE.md)) | NOT TESTED |

## Pașii rămași (după repornirea calculatorului)

1. Verifică faptul că Windows Sandbox pornește (meniul Start → Windows Sandbox). Nu dezactiva Smart App Control.
2. Build și teste: `pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Build`. Așteaptă „SANDBOX BUILD OK”, apoi închide Sandbox-ul.
   Verifică `artifacts\sandbox\build-output\build-result.json` (`exitCode: 0`, starea Smart App Control din Sandbox) și `test-results\`.
   Dacă Smart App Control blochează și în Sandbox, oprește-te și reevaluează (nu se ocolește protecția).
3. Validare: `pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Validate` și urmează consola. Raport:
   `artifacts\sandbox\validation-results\validation-results.md`.
4. Corectează eventualele FAIL, apoi repetă pașii 2–3.
5. Pe un calculator real cu OneDrive configurat și fără Smart App Control activ: punctele din VALIDARE-INAINTE-DE-DISTRIBUIRE.md
   (inclusiv pornirea la un logon real, care nu se poate testa în Sandbox).
6. Distribuie clienților doar `MeridianOneDriveMonitor_Setup.exe` din `artifacts\sandbox\build-output\` (nu installerul TEST-ONLY),
   cu suma SHA-256 trimisă separat.
