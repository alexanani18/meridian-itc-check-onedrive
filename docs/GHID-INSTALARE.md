# Ghid de instalare – Meridian OneDrive Monitor 1.0.0

Nu este nevoie de installer, de drepturi de administrator, de PowerShell sau de modificări manuale în Task Scheduler.
Cerințe: Windows 10 sau 11 pe 64 de biți. Nu trebuie instalat .NET separat.

## Pași

1. Primești fișierul **MeridianOneDriveMonitor.exe** (de la departamentul IT).
2. Pornește-l cu dublu-clic. Aplicația apare ca o bulină colorată lângă ceas (System Tray) și **nu deschide nicio fereastră**.
   Dacă nu o vezi, apasă săgeata „^” din dreapta barei de activități.
3. Dublu-clic pe bulină → se deschide fereastra principală. Apasă **Setări**.
4. Bifează **„Pornește Meridian OneDrive Monitor odată cu Windows”**.
5. Aplicația întreabă unde să țină executabilul:
   - **Copiază în locația stabilă (recomandat)** – copia este verificată și se pune în
     `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\App\`. Fișierul original rămâne neatins și poate fi șters ulterior.
   - **Folosește locația curentă** – merge doar dacă fișierul rămâne permanent într-un folder local (nu Descărcări, nu Temp, nu rețea, nu USB).
6. Apasă **Salvează**. Aplicația creează singură sarcina din Task Scheduler (numai pentru utilizatorul curent, fără administrator).
7. Verifică în aceeași fereastră: **Pornire automată: Activată** și **Supraveghere automată: Activă**.
8. Gata. Aplicația pornește la fiecare autentificare în Windows și, dacă este închisă accidental, este repornită în aproximativ 5 minute.

> Copia nouă din locația stabilă va fi folosită la **următoarea** pornire. Aplicația pornită de tine acum continuă să ruleze;
> nu se pornește o a doua instanță.

## Dacă Windows blochează ceva

- *„Windows a protejat computerul”* (SmartScreen): versiunea 1.0.0 **nu este semnată digital**. Pornește fișierul doar dacă l-ai primit de la IT.
- *„Windows nu a permis crearea sarcinii”*: o politică de securitate din firmă interzice sarcinile programate. Contactează IT; aplicația
  poate fi pornită manual, dar nu va porni singură.

## Cum verifici că funcționează

- Pe System Tray: bulina este vizibilă. Culorile sunt explicate în [GHID-UTILIZARE.md](GHID-UTILIZARE.md).
- Meniul din System Tray → **Diagnostic aplicație** arată versiunea, starea monitorizării, a pornirii cu Windows, a supravegherii și a notificărilor.
