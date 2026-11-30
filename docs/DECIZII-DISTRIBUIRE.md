# Decizii de distribuire – Meridian OneDrive Monitor 1.0.0

## Profil de publicare

`src/OneDriveMonitor/Properties/PublishProfiles/win-x64-selfcontained.pubxml`

```
dotnet publish src/OneDriveMonitor -p:PublishProfile=win-x64-selfcontained -o <director>
```

Rezultat: **un singur fișier** `MeridianOneDriveMonitor.exe` (Windows 10/11 x64, .NET 10 LTS inclus, fără `.pdb`, fără fișiere auxiliare).
Fără trimming, fără Native AOT, fără ReadyToRun, fără compresie. Metadate: versiune 1.0.0 (fișier 1.0.0.0), produs „Meridian OneDrive Monitor”,
companie „Meridian-ITC”, iconiță originală `Assets/app.ico` (generată de `tools/make-icon.ps1`; design neutru, fără elemente Microsoft/OneDrive,
nu este un logo oficial Meridian-ITC).

## Single-file necomprimat vs. comprimat (măsurat)

Mașina de dezvoltare: Windows 11, SDK 10.0.402. Pornire = de la lansarea procesului până la scrierea „System Tray inițializat” în jurnal;
valorile din repaus sunt după 5 s, CPU mediat pe 30 s. „Rece” = folderul de extragere al bibliotecilor native șters înainte.

| Variantă | Dimensiune | Pornire rece | Pornire caldă | RAM (working set / privat) | Fire / handle-uri | CPU repaus |
| --- | --- | --- | --- | --- | --- | --- |
| **A – necomprimat (aleasă)** | **126,7 MB** | 832 ms | 553 ms | 87,6 / 17,5 MB | 27 / 600 | ~0,07 % |
| B – comprimat (`EnableCompressionInSingleFile`) | 53,1 MB | 3276 ms | 2442 ms | 187,4 / 68,3 MB | 26 / 602 | ~0,07 % |

Dimensiune „înainte”: MVP 4 a raportat ~133 MB cu același tip de publicare (nemăsurat din nou; valoarea actuală cu același profil este 126,7 MB).

**Decizie: varianta A.** Comprimarea reduce dimensiunea cu 58 %, dar:
- pornirea este de ~4× mai lentă și consumă cu ~50 MB mai mult RAM privat (decomprimare în memorie);
- sarcina Task Scheduler lansează procesul la fiecare 5 minute (a doua instanță iese imediat – vezi mai jos), deci costul de pornire se repetă;
- dimensiunea nu contează pentru un fișier distribuit o singură dată către câteva calculatoare.
Ambele variante au fost lansate și măsurate. Pe varianta aleasă s-au verificat real pornirea, System Tray, ferestrele și Diagnosticul; Toast real și lansarea din Task Scheduler a executabilului publicat NU au fost executate (vezi VALIDARE-INAINTE-DE-DISTRIBUIRE.md).

Nu s-au activat trimming sau Native AOT: WinForms, bibliotecile Toast (COM/WinRT) și reflecția folosită pentru ele nu sunt garantate sub trimming.

## Supravegherea prin Task Scheduler la 5 minute – impact măsurat

Când monitorul rulează deja (pornit manual sau de sarcină), declanșatorul periodic lansează o a doua instanță care eșuează la mutex și iese.
Măsurat (5 lansări cu `--scheduled`): ~80–270 ms timp real și ~60–190 ms CPU per lansare, fără jurnal (lansările programate nu scriu în jurnal).
Aceasta înseamnă ≈ 0,03 % dintr-un nucleu în medie.

**Decizie: se păstrează mecanismul actual.** O „optimizare” ar necesita un lansator separat, o condiție pe proces în Task Scheduler (nu există) sau un
watchdog permanent (interzis) și ar pune în pericol recuperarea după crash, care este scopul declanșatorului.

## Installer (Inno Setup, per utilizator)

`installer/MeridianOneDriveMonitor.iss`, generat cu `scripts/build-installer.ps1`.

- **Per utilizator, fără administrator** (`PrivilegesRequired=lowest`): aplicația rulează doar pentru utilizatorul curent (sarcină Task Scheduler
  proprie, date în `%LOCALAPPDATA%`), deci o instalare per-mașină nu aduce nimic. Folder implicit `%LOCALAPPDATA%\Programs\Meridian-ITC\OneDriveMonitor`;
  sunt refuzate ca destinație folderul datelor aplicației (executabilul rămâne separat de configurație și jurnale), folderele OneDrive
  (fișiere sincronizate, posibil doar online) și locațiile de rețea (pornirea automată le refuză oricum).
- **AppId permanent** `{98649B7A-43D2-4BBE-9B13-1867E77B1109}` (și în `Startup/InstalledLocation.cs`): reinstalarea/actualizarea folosesc aceeași
  intrare și același folder; downgrade-ul este refuzat.
- **Un singur mecanism de pornire automată**: installerul nu creează chei Run sau sarcini proprii, ci apelează aplicația:
  `--enable-startup` (sarcina proprie, pentru executabilul instalat), `--shutdown` (închidere controlată prin eveniment numit per utilizator,
  fără confirmare și fără repornire programată), `--uninstall --silent` (curățarea existentă `--uninstall`, fără ferestre).
  Executabilul instalat este considerat locație permanentă: Setările nu mai propun copierea în locația stabilă (copia nu ar fi actualizată de installer).
- **Termeni obligatorii**: pagina de licență standard; instalarea silențioasă este refuzată (ar sări peste acceptare).
- **Traducerea română** a Inno Setup este cea neoficială din repo-ul Inno Setup (tag `is-6_7_3`), convertită la UTF-8 cu ș/ț corecte și completată
  cu mesajele noi din 6.7 (`installer/languages/Romanian.isl`).
- Restart Manager (`CloseApplications=yes`) rămâne doar ca rezervă pentru fișiere blocate.

## Semnarea executabilului

**Decizie finală (MVP): aplicația și installerul rămân nesemnate digital.** Semnarea nu face parte din MVP și nu va fi implementată.
Nu se folosesc certificate de test, self-signed sau fictive și nu se pretinde că fișierele sunt de încredere.

Limitări acceptate și documentate pentru utilizatori (GHID-INSTALARE.md, PROBLEME-FRECVENTE.md):
- **SmartScreen** poate afișa „Windows a protejat computerul” la prima pornire a installerului; utilizatorul poate continua doar dacă fișierul
  provine de la Meridian-ITC și suma SHA-256 se potrivește.
- **Smart App Control** (Windows 11, când este activ) blochează fișierele nesemnate **fără opțiune de continuare**: pe astfel de calculatoare
  installerul și aplicația nu pot rula. Nu se dezactivează și nu se ocolește protecția; utilizatorul contactează Meridian-ITC.
- Același efect apare pe calculatorul de dezvoltare (DLL-ul de teste și installerul sunt blocate): build-ul, testele și validarea se fac în
  Windows Sandbox (TESTARE-SANDBOX.md).

Dacă decizia se schimbă ulterior: certificat de code signing (OV/EV) al Meridian-ITC, `signtool sign /fd SHA256 /tr <timestamp> /td SHA256` pentru
executabil (înainte de împachetare) și pentru installer (`SignTool` în Inno Setup).

## Date și configurare

Datele locale (`%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\`) nu fac parte din distribuție. Executabilul nu conține secrete sau căi ale calculatorului de dezvoltare
(verificat automat în teste).
