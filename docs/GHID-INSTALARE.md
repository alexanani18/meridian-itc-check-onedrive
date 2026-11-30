# Ghid de instalare – Meridian OneDrive Monitor 1.0.0

Cerințe: Windows 10 (versiunea 2004 sau mai nouă) sau Windows 11, pe 64 de biți. Nu trebuie instalat .NET separat și nu sunt necesare
drepturi de administrator.

## Varianta recomandată – installerul

Primești de la Meridian-ITC fișierul **MeridianOneDriveMonitor_Setup.exe** (și, separat, suma de control SHA-256).

1. *(Opțional)* Verifică integritatea fișierului în PowerShell: `Get-FileHash .\MeridianOneDriveMonitor_Setup.exe -Algorithm SHA256`.
   Valoarea trebuie să fie identică cu cea primită.
2. Pornește installerul cu dublu-clic. Pașii asistentului:
   1. **Bun venit**.
   2. **Termeni de utilizare și limitarea răspunderii** – trebuie să alegi „Accept…”; fără acceptare instalarea nu continuă.
   3. **Locația de instalare** – implicit `%LOCALAPPDATA%\Programs\Meridian-ITC\OneDriveMonitor` (doar pentru utilizatorul curent).
      Nu sunt acceptate folderele OneDrive, locațiile de rețea și folderul cu datele aplicației.
   4. **Opțiuni**: scurtătură pe Desktop (opțional) și **Pornește aplicația odată cu Windows** (nebifată implicit).
   5. **Rezumat** → **Instalează**.
   6. **Final** – poți porni aplicația imediat.
3. Aplicația apare ca o bulină colorată lângă ceas (System Tray). Dublu-clic pe bulină deschide fereastra principală.

Ce face installerul:
- copiază `MeridianOneDriveMonitor.exe` în folderul ales, creează scurtătura din meniul Start (și, opțional, pe Desktop);
- înregistrează aplicația în **Setări Windows → Aplicații instalate** (de acolo se face dezinstalarea);
- dacă ai bifat pornirea cu Windows, o activează prin mecanismul aplicației (sarcina proprie `Meridian.OneDriveMonitor` din Task Scheduler),
  pentru executabilul instalat. Poți schimba oricând opțiunea din aplicație: **Setări**.

Configurația, istoricul și jurnalele rămân separat, în `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\`. Installerul nu atinge fișierele OneDrive.

Instalarea silențioasă (`/SILENT`, `/VERYSILENT`) nu este permisă: termenii trebuie acceptați în asistent.

### Avertismente Windows (installer și aplicație nesemnate)

Versiunea 1.0.0 **nu este semnată digital**. Este normal să apară:
- *„Windows a protejat computerul”* (SmartScreen) – **Mai multe informații → Executați oricum**, doar dacă fișierul provine de la Meridian-ITC
  și suma SHA-256 se potrivește;
- pe calculatoarele cu **Smart App Control** activ, Windows poate bloca installerul sau aplicația nesemnată fără opțiune de continuare.
  În acest caz contactează Meridian-ITC; nu dezactiva protecțiile Windows.

## Varianta fără installer – executabilul simplu

Dacă primești doar fișierul **MeridianOneDriveMonitor.exe**:

1. Pornește-l cu dublu-clic. Aplicația apare ca o bulină colorată lângă ceas (System Tray) și **nu deschide nicio fereastră**.
   Dacă nu o vezi, apasă săgeata „^” din dreapta barei de activități.
2. Dublu-clic pe bulină → se deschide fereastra principală. Apasă **Setări**.
3. Bifează **„Pornește Meridian OneDrive Monitor odată cu Windows”**.
4. Aplicația întreabă unde să țină executabilul:
   - **Copiază în locația stabilă (recomandat)** – copia este verificată și se pune în
     `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\App\`. Fișierul original rămâne neatins și poate fi șters ulterior.
   - **Folosește locația curentă** – merge doar dacă fișierul rămâne permanent într-un folder local (nu Descărcări, nu Temp, nu rețea, nu USB).
5. Apasă **Salvează**. Aplicația creează singură sarcina din Task Scheduler (numai pentru utilizatorul curent, fără administrator).
6. Verifică în aceeași fereastră: **Pornire automată: Activată** și **Supraveghere automată: Activă**.
7. Gata. Aplicația pornește la fiecare autentificare în Windows și, dacă este închisă accidental, este repornită în aproximativ 5 minute.

> Copia nouă din locația stabilă va fi folosită la **următoarea** pornire. Aplicația pornită de tine acum continuă să ruleze;
> nu se pornește o a doua instanță.

### Dacă Windows blochează ceva

- *„Windows a protejat computerul”* (SmartScreen): versiunea 1.0.0 **nu este semnată digital**. Pornește fișierul doar dacă l-ai primit de la IT.
- *„Windows nu a permis crearea sarcinii”*: o politică de securitate din firmă interzice sarcinile programate. Contactează IT; aplicația
  poate fi pornită manual, dar nu va porni singură.

## Cum verifici că funcționează

- Pe System Tray: bulina este vizibilă. Culorile sunt explicate în [GHID-UTILIZARE.md](GHID-UTILIZARE.md).
- Meniul din System Tray → **Diagnostic aplicație** arată versiunea, starea monitorizării, a pornirii cu Windows, a supravegherii și a notificărilor.
