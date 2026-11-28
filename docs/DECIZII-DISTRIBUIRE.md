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

## Semnarea executabilului

**Executabil nesemnat – semnarea rămâne de realizat înainte de distribuirea oficială.**
Pe mașina de dezvoltare nu există certificat de semnare a codului (`Cert:\CurrentUser\My -CodeSigningCert` este gol, `signtool` indisponibil).
Nu s-au folosit certificate de test sau fictive. Fără semnătură, Windows SmartScreen poate afișa un avertisment la prima pornire; aplicația nu încearcă
să îl ocolească. Recomandare: certificat de code signing (OV/EV) al Meridian-ITC, apoi `signtool sign /fd SHA256 /tr <timestamp> /td SHA256 /a MeridianOneDriveMonitor.exe`
și republicarea doar a fișierului semnat.

## Date și configurare

Datele locale (`%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\`) nu fac parte din distribuție. Executabilul nu conține secrete sau căi ale calculatorului de dezvoltare
(verificat automat în teste).
