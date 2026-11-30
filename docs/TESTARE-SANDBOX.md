# Testarea installerului în Windows Sandbox

Pentru dezvoltare și IT. Build-ul, testele și validarea installerului rulează în **Windows Sandbox**, un mediu izolat și curat la fiecare pornire.
Pe calculatorul gazdă nu se instalează nimic, iar setările de securitate (inclusiv Smart App Control) nu se modifică.

De ce: pe un calculator cu Smart App Control activ, Windows blochează fișierele nesemnate (DLL-ul de teste, installerul), deci testele
și instalarea nu pot rula acolo.

## Cerințe (o singură dată)

- Windows 11 Pro/Enterprise/Education, virtualizare activă, funcția **Windows Sandbox** activată și **calculatorul repornit** după activare.
- PowerShell 7 pe gazdă (pentru `New-SandboxConfig.ps1`).
- Internet pentru Sandbox-ul de build (descarcă uneltele și pachetele NuGet).

## Pasul 1 – build și teste în Sandbox

```
pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Build
```

În Sandbox se deschide automat o consolă care:
1. descarcă PowerShell 7.7.0, .NET SDK 10.0.404 și Inno Setup 6.7.3 și **verifică fiecare fișier față de hash-ul fixat** în
   `sandbox/tools.psd1` (fișierele care nu se potrivesc sunt șterse, iar build-ul se oprește);
2. copiază repository-ul (montat **doar pentru citire**) într-un folder de lucru din Sandbox;
3. rulează `scripts/build-installer.ps1`: restore, build Release, toate testele, publicare, verificarea executabilului, installer, SHA-256;
4. compilează și un installer **TEST-ONLY 1.0.1** (același executabil 1.0.0, versiune de installer mai mare), folosit doar pentru testarea
   actualizării și a refuzului de downgrade. **Nu se distribuie niciodată.**

Rezultate pe gazdă, în `artifacts\sandbox\build-output\`:

| Fișier | Conținut |
| --- | --- |
| `MeridianOneDriveMonitor_Setup.exe` | installerul de distribuit |
| `MeridianOneDriveMonitor_Setup.exe.sha256` | suma de control (format `sha256sum`) |
| `build-result.json` | `exitCode`, pasul eșuat, versiunile uneltelor, starea Smart App Control din Sandbox, hash, dimensiune |
| `build-log.txt` | jurnalul complet al consolei |
| `test-results\*.trx` | rezultatele testelor (inclusiv când build-ul eșuează) |
| `test-only\` | installerul TEST-ONLY 1.0.1 |

Descărcările rămân în `artifacts\sandbox\cache\` (și sunt reverificate la fiecare folosire). Închide Sandbox-ul când consola afișează rezultatul.

## Pasul 2 – validarea instalării (fără .NET, fără rețea)

```
pwsh -File .\sandbox\New-SandboxConfig.ps1 -Launch Validate
```

Scriptul de pe gazdă pornește Sandbox-ul doar dacă ultimul build a reușit și suma SHA-256 se potrivește. Sandbox-ul de validare **nu are
rețea și nu are .NET** (se verifică la început). Instalarea este interactivă prin design: pagina de termeni nu poate fi sărită. Consola îți spune
ce să faci la fiecare pas și pune întrebări scurte (`d` / `n` / `s`) doar pentru ce trebuie văzut cu ochii.

| Etapă | Verificări automate | Ce faci tu |
| --- | --- | --- |
| 0. Mediu | installer + SHA-256, fără .NET, folder OneDrive simulat | – |
| 1. Silent | `/VERYSILENT` și `/SILENT` sunt refuzate, nimic instalat | – |
| 2. Instalare | refuzul unui folder OneDrive, exit code, folder, Installed Apps (versiune, publisher), scurtături, proces, sarcina Task Scheduler, `config.json` | parcurgi asistentul; confirmi termenii, pașii, bulina din System Tray, fereastra principală |
| 3. Scurtătură | aplicația pornește din scurtătura de pe Desktop | închizi aplicația din System Tray, o pornești din scurtătură |
| 4. Închidere controlată | `--shutdown`, istoricul notează închiderea; se marchează configurația | – |
| 5. Reinstalare | o singură intrare, un singur executabil, configurație și pornire automată păstrate | parcurgi asistentul |
| 6. Actualizare 1.0.1 | versiune, același folder, configurație și istoric păstrate, aplicația închisă controlat | parcurgi asistentul (TEST-ONLY) |
| 7. Downgrade | 1.0.0 peste 1.0.1 este refuzat, versiunea rămâne 1.0.1 | confirmi mesajul |
| 8. Dezinstalare | folder, scurtături, sarcină, Installed Apps eliminate; aplicația oprită; date păstrate; folderul OneDrive simulat neatins | confirmi dispariția din Aplicații instalate |

Rezultate pe gazdă, în `artifacts\sandbox\validation-results\`: `validation-results.md` (tabel PASS / FAIL / WARN / NOT TESTED),
`validation-results.json`, `validation-log.txt` și jurnalele Inno Setup (`setup-*.log`, `uninstall.log`).

Ce **nu** se poate verifica în Sandbox (rămâne NOT TESTED și se face pe un calculator real, vezi VALIDARE-INAINTE-DE-DISTRIBUIRE.md):
pornirea la un logon real, comportamentul cu un cont OneDrive real și Smart App Control/SmartScreen pe calculatoarele clienților.

## Securitate

- Repository-ul este montat doar pentru citire în Sandbox-ul de build; în cel de validare sunt montate doar rezultatele build-ului și scripturile
  din `sandbox/`, tot doar pentru citire. Singurele foldere în care Sandbox-ul poate scrie sunt cele de rezultate și cache-ul de descărcări.
- Uneltele se descarcă doar de la Microsoft și din release-urile GitHub oficiale, cu hash fixat; schimbarea unei versiuni necesită
  schimbarea hash-ului din metadatele oficiale ale producătorului.
- `-ExecutionPolicy Bypass` se aplică doar procesului din Sandbox, nu gazdei.
- Fișierele `.wsb` se generează în `artifacts\sandbox\config\` (nu sunt în Git: conțin căile calculatorului).
