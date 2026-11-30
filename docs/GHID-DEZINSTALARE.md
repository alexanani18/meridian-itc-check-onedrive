# Ghid de dezinstalare – Meridian OneDrive Monitor 1.0.0

## Aplicație instalată cu installerul

**Setări Windows → Aplicații → Aplicații instalate → Meridian OneDrive Monitor → Dezinstalare.**

Dezinstalarea: închide controlat aplicația (dacă rulează), elimină sarcina proprie de pornire automată, înregistrările proprii de notificări,
copia din locația stabilă (dacă a fost creată din Setări), executabilul, scurtăturile și intrarea din Aplicații instalate.
Configurația, istoricul și jurnalele se păstrează (vezi „Ce se păstrează” mai jos). Fișierele și folderele OneDrive nu sunt atinse.

Dacă dezinstalarea anunță că aplicația nu a putut fi închisă: System Tray → **Închide aplicația**, apoi repetă dezinstalarea.

## Aplicație folosită fără installer (executabil simplu)

Un executabil aflat în execuție nu se șterge singur. Procedura are doi pași siguri.

## Pasul 1 – oprește aplicația și pornirea automată

1. **Setări** → debifează **Pornește Meridian OneDrive Monitor odată cu Windows** → **Salvează**.
   Aceasta elimină sarcina proprie din Task Scheduler (nu atinge alte sarcini).
2. System Tray → **Închide aplicația** → confirmă. Fără sarcină, aplicația nu mai este repornită.

## Pasul 2 – curăță resursele proprii

1. Copiază `MeridianOneDriveMonitor.exe` într-un folder **diferit** de locația stabilă (de exemplu Desktop). Dacă ai încă fișierul original primit
   de la IT, folosește-l.
2. Pornește-l cu argumentul `--uninstall`: click dreapta pe fișier → Creare scurtătură → Proprietăți → la „Țintă” adaugă ` --uninstall` după
   calea fișierului → pornește scurtătura.
3. Confirmă. Se elimină: sarcina Task Scheduler proprie (dacă a mai rămas), înregistrările proprii de notificări (Toast) și copia din locația stabilă.
4. Șterge manual fișierul pornit (nu se poate șterge singur) și scurtătura.

Dacă aplicația încă rulează, `--uninstall` nu face nimic și te îndrumă să o închizi. Dacă îl pornești din chiar locația stabilă, nu șterge nimic și
îți cere să-l pornești dintr-un alt folder.

## Ce se păstrează

Configurația, istoricul și jurnalele rămân în `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\` (`config.json`, `history.jsonl`,
`notification-state.json`, `Logs\`). Fișierele OneDrive nu sunt atinse niciodată.

## Ștergerea opțională a datelor locale

Doar după dezinstalare, dacă nu mai ai nevoie de ele: șterge folderul `%LOCALAPPDATA%\Meridian-ITC` din File Explorer.

## Dacă `--uninstall` nu este posibil (manual)

- Sarcina: Task Scheduler → Task Scheduler Library → **Meridian.OneDriveMonitor** (descrierea conține `ManagedBy=Meridian.OneDriveMonitor`) → Delete.
  Nu șterge alte sarcini.
- Executabilul: șterge folderul `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\App` după ce aplicația este închisă.
