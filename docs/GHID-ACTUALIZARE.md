# Ghid de actualizare – de la 1.0.0 la o versiune ulterioară

Nu există actualizare automată.

## Aplicație instalată cu installerul

Pornește installerul noii versiuni (`MeridianOneDriveMonitor_Setup.exe`) și urmează asistentul. Installerul:
- detectează instalarea existentă și folosește același folder (fără instalări duplicate);
- închide controlat aplicația înainte de a înlocui executabilul (fără confirmare și fără repornire programată);
- păstrează configurația, istoricul, jurnalele și pornirea automată existentă (sarcina indică același executabil, actualizat);
- refuză instalarea unei versiuni mai vechi decât cea instalată. Reinstalarea aceleiași versiuni este permisă (reparare).

Opțiunea „Pornește aplicația odată cu Windows” din installer este nebifată de fiecare dată: dacă nu o bifezi, configurația existentă rămâne
neschimbată. Bifată, activează (sau repară) pornirea automată pentru executabilul instalat.

## Aplicație folosită fără installer (executabil simplu)

Procedura de mai jos este pentru executabilul simplu. Procedura păstrează configurația, istoricul și jurnalele (se află în
`%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\` și nu sunt atinse), nu suprascrie un executabil în execuție, nu creează a doua sarcină
Task Scheduler (are același nume și se reutilizează) și nu duce la a doua instanță.

1. Deschide **Setări**, debifează **Activează monitorizarea OneDrive** și apasă **Salvează**.
   Astfel supravegherea automată este oprită și aplicația **nu** va fi repornită de Task Scheduler în timp ce o actualizezi.
2. Din System Tray alege **Închide aplicația** și confirmă. Mesajul trebuie să spună că aplicația nu va fi repornită automat.
3. Deschide folderul `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\App` (lipește calea în bara de adrese din File Explorer).
4. Copiază noul `MeridianOneDriveMonitor.exe` peste cel vechi. Dacă Windows spune că fișierul este în uz, aplicația nu este complet închisă:
   verifică System Tray și Managerul de activități (nu termina procesul decât dacă IT îți cere).
5. Pornește noul executabil din acel folder.
6. Deschide **Setări**, bifează **Activează monitorizarea OneDrive**, **Salvează**. Supravegherea se reactivează automat.
7. Deschide **Diagnostic aplicație** și verifică: *Versiune* nouă, *Pornire cu Windows: Activată*, *Supraveghere automată: Activă*.

Înregistrarea notificărilor aparține căii executabilului; deoarece calea din locația stabilă nu se schimbă, nu rămân înregistrări orfane.
Dacă ai pornit în trecut aplicația din alt folder, înregistrările vechi (ale unor fișiere care nu mai există) sunt curățate la pornire –
doar cele ale acestei aplicații.

Dacă ceva nu merge: [PROBLEME-FRECVENTE.md](PROBLEME-FRECVENTE.md), secțiunea „Pornirea automată necesită reparare”.

## Trecerea de la o versiune anterioară cu alt nume

Dacă pe calculator există o versiune anterioară a aplicației (publicată sub alt nume), închide-o înainte din System Tray, după ce ai dezactivat
pornirea automată din Setări. La prima pornire, Meridian OneDrive Monitor preia configurația, istoricul și starea notificărilor din locația veche
(copiază, nu șterge) și nu pornește un al doilea monitor cât timp versiunea anterioară rulează. Detalii tehnice pentru IT sunt în documentația
dezvoltatorilor și nu fac parte din pachetul de distribuire.