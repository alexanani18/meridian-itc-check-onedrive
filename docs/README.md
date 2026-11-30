# Meridian OneDrive Monitor – documentație

**Versiune: 1.0.0**

| Document | Pentru cine |
| --- | --- |
| [STADIU-PROIECT.md](STADIU-PROIECT.md) | dezvoltare / IT – ce este gata, ce este NOT TESTED, pașii următori |
| [GHID-INSTALARE.md](GHID-INSTALARE.md) | utilizatori – installerul, prima pornire și pornirea automată |
| [GHID-UTILIZARE.md](GHID-UTILIZARE.md) | utilizatori – ce înseamnă culorile, istoric, setări, diagnostic |
| [GHID-ACTUALIZARE.md](GHID-ACTUALIZARE.md) | utilizatori / IT – actualizare cu installerul sau manuală |
| [GHID-DEZINSTALARE.md](GHID-DEZINSTALARE.md) | utilizatori / IT – eliminarea aplicației |
| [PROBLEME-FRECVENTE.md](PROBLEME-FRECVENTE.md) | utilizatori – ce fac dacă… |
| [DECIZII-DISTRIBUIRE.md](DECIZII-DISTRIBUIRE.md) | IT / dezvoltare – profil de publicare, installer, măsurători, semnare, Task Scheduler |
| [VALIDARE-INAINTE-DE-DISTRIBUIRE.md](VALIDARE-INAINTE-DE-DISTRIBUIRE.md) | IT – verificările obligatorii pe un calculator cu OneDrive real |
| [TESTARE-SANDBOX.md](TESTARE-SANDBOX.md) | dezvoltare / IT – build, teste și validarea installerului în Windows Sandbox |

Aplicația monitorizează **local** dacă Microsoft OneDrive este instalat, pornit și are un cont configurat. Nu confirmă că sincronizarea
funcționează, nu citește parole, tokenuri, e-mailuri sau fișiere OneDrive și nu trimite date nicăieri.

Versiunea este definită într-un singur loc: proprietatea `Version` din `src/OneDriveMonitor/OneDriveMonitor.csproj`.

## Generarea installerului (dezvoltare)

Cerințe: .NET 10 SDK și Inno Setup 6 (`winget install Microsoft.DotNet.SDK.10`, `winget install JRSoftware.InnoSetup`), PowerShell 7.

```
pwsh -File ./scripts/build-installer.ps1
```

Pe un calculator cu Smart App Control activ, testele și installerul nesemnat sunt blocate: folosește Windows Sandbox,
vezi [TESTARE-SANDBOX.md](TESTARE-SANDBOX.md).

Scriptul verifică uneltele, compilează în Release, rulează toate testele, publică executabilul self-contained (profilul `win-x64-selfcontained`),
verifică executabilul publicat, compilează installerul și generează suma SHA-256. Installerul nu este generat dacă un pas eșuează (exit code 1).

Rezultate (neincluse în Git): `artifacts/publish/MeridianOneDriveMonitor.exe`, `artifacts/installer/MeridianOneDriveMonitor_Setup.exe`,
`artifacts/installer/MeridianOneDriveMonitor_Setup.exe.sha256`. Clienților li se distribuie **doar installerul**; suma de control se poate trimite separat.

Surse installer: `installer/MeridianOneDriveMonitor.iss`, `installer/TERMS-AND-CONDITIONS.txt` (textul termenilor; se poate modifica fără
schimbarea codului aplicației), `installer/languages/Romanian.isl`, `installer/assets/` (imagini generate de `make-wizard-images.ps1`).
