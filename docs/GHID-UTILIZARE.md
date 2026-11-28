# Ghid de utilizare – Meridian OneDrive Monitor 1.0.0

## Culorile din System Tray

| Culoare | Înseamnă |
| --- | --- |
| **Verde** | Procesul OneDrive a fost verificat (Microsoft, semnat, al utilizatorului curent) și există un cont configurat. Mesaj: *„OneDrive rulează – sincronizare neverificată.”* **Nu garantează** că sincronizarea sau autentificarea funcționează. |
| **Roșu** | Problemă confirmată: OneDrive nu este instalat, nu a pornit după două încercări, necesită configurare sau fișierul OneDrive nu a trecut verificările de securitate. |
| **Galben** | Verificare în curs sau stare necunoscută (de exemplu, Windows nu a permis citirea unor informații). Nu se trimit notificări pentru starea necunoscută. |
| **Gri** | Monitorizarea este dezactivată. Nu se verifică și nu se pornește OneDrive. |

## Fereastra principală (dublu-clic pe bulină)

- **Verifică acum** – o verificare imediată (nu ocolește limitele de repornire OneDrive).
- **Istoric** – evenimentele ultimelor 30 de zile (OneDrive oprit, pornire automată, probleme, conexiune). Poate fi exportat CSV.
- **Setări** – activare monitorizare, interval (5/10/15/30 minute), notificări, reamintiri la 30 de minute, pornire cu Windows.
- **Diagnostic aplicație** (legătura de sub butoane sau din meniul System Tray) – vezi mai jos.

## Verificarea și pornirea automată OneDrive

La fiecare interval aplicația verifică dacă OneDrive rulează. Dacă este instalat dar oprit, încearcă pornirea (maximum 2 încercări, a doua după
30 de secunde). Dacă ambele eșuează, pornirea automată se suspendă 15 minute, iar numărul de cicluri este limitat la 3 pe oră.
Dacă OneDrive pornește cu succes, nu apare nicio notificare (doar o intrare în Istoric).

## Notificări

O notificare Windows apare o singură dată pentru o problemă nouă și, dacă problema persistă, o reamintire la 30 de minute (poate fi oprită în Setări).
Nu apar notificări pentru stare necunoscută sau pentru o repornire reușită. Dacă Windows blochează notificările (Setări Windows → Sistem →
Notificări), aplicația continuă să monitorizeze, iar **Diagnostic** arată „Blocate de Windows”.

## Diagnostic aplicație

Arată: versiunea, dacă monitorizarea este activă, starea OneDrive și a configurației, **Sincronizare: Neverificată** (întotdeauna),
ultima verificare, pornirea cu Windows, supravegherea automată, notificările, locația aplicației și a jurnalelor.

- **Verifică acum** – verificare manuală prin același motor.
- **Deschide jurnalele** – deschide folderul `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\Logs`.
- **Copiază diagnosticul** – pune în clipboard un rezumat text pentru suport. Nu conține parole, tokenuri, e-mailuri sau date de cont,
  iar numele de utilizator din căi este înlocuit (`%USERPROFILE%`).

## Închiderea aplicației

Meniul System Tray → **Închide aplicația** cere confirmare și spune exact ce urmează:
- cu pornire automată **și** monitorizare activă: aplicația se repornește singură după ~5 minute;
- altfel: rămâne închisă până o pornești tu sau până la următoarea autentificare (dacă pornirea cu Windows este activă).

Butonul **X** al ferestrei doar o ascunde; aplicația rămâne în System Tray. La deconectarea sau oprirea Windows nu apare nicio confirmare.

## Dezactivarea monitorizării

Setări → debifează **Activează monitorizarea OneDrive** → Salvează. Bulina devine gri, nu se mai verifică sau pornește OneDrive, iar
repornirea automată după închidere se oprește. Aplicația nu reactivează monitorizarea singură.
