# Validare obligatorie înainte de distribuire – 1.0.0

Distribuirea către calculatoarele organizației utilizatoare este condiționată de validarea pe **un calculator cu Microsoft OneDrive instalat și configurat**.
Aceste verificări **nu au fost executate** (NOT TESTED). Bifează fiecare punct, notează data,
calculatorul și rezultatul.

Scenariile installerului (termeni, silent, reinstalare, actualizare, downgrade, dezinstalare) se verifică întâi în Windows Sandbox,
vezi [TESTARE-SANDBOX.md](TESTARE-SANDBOX.md). Verificările de mai jos rămân obligatorii pe un calculator real.

Pregătire: copiază `MeridianOneDriveMonitor.exe` 1.0.0, folosește un cont de test sau un utilizator care acceptă o scurtă întrerupere a OneDrive.

| # | Verificare | Rezultat așteptat | Executat / Data / Semnat |
| --- | --- | --- | --- |
| 1 | Pornește aplicația cu OneDrive pornit și configurat; apasă **Verifică acum** | Bulină verde; „OneDrive rulează – sincronizare neverificată.”; Diagnostic: OneDrive Activ, Configurare Detectată | |
| 2 | Jurnal: identificarea procesului | Fără avertismente despre semnătură/proces; procesul OneDrive acceptat | |
| 3 | Dacă OneDrive este instalat în alt loc decât cele standard | Detectat sau raportat explicit (nu „funcționează” fals) | |
| 4 | Închide OneDrive din meniul său (**nu** din aplicație), așteaptă un interval sau **Verifică acum** | Se încearcă pornirea; proces confirmat; Istoric: „Pornire automată reușită”; **fără** notificare | |
| 5 | Pornire automată – simulează eșec (ex. redenumește temporar `OneDrive.exe` într-un mediu de test) | Două încercări, apoi notificare „necesită atenție”, cooldown 15 min, max. 3 cicluri/oră; redenumește înapoi | |
| 6 | Notificările Toast: butoanele „Încearcă din nou”, „Deschide aplicația”, „Deschide OneDrive”, „Deschide pagina Microsoft” (unde apar) | Fiecare acțiune funcționează, inclusiv după ce bannerul a trecut în Centrul de notificări | |
| 7 | Anti-spam: aceeași problemă persistentă | O notificare + reamintire după 30 min; nimic după repornirea monitorului | |
| 8 | Setări → pornire cu Windows → copiere în locația stabilă | Diagnostic: Pornire cu Windows Activată, Supraveghere Activă; o singură sarcină `Meridian.OneDriveMonitor` | |
| 9 | Deconectare și reconectare în Windows | Aplicația pornește în System Tray, fără fereastră, fără solicitare de administrator, o singură instanță | |
| 10 | Închide aplicația din System Tray (cu supraveghere activă) | Mesajul anunță repornire în ~5 min; aplicația repornește singură | |
| 11 | Termină procesul din Managerul de activități (simulează un crash) | Repornit de sarcină în ≤ 5 min; configurația și istoricul intacte | |
| 12 | Monitorizare dezactivată + pornire cu Windows activă; reconectare | Aplicația pornește gri; nu verifică, nu pornește OneDrive, nu notifică; nu se reactivează singură | |
| 13 | Logoff / shutdown cu aplicația pornită | Fără confirmare, fără blocarea închiderii; la următorul logon pornește (dacă pornirea este activă) | |
| 14 | Diagnostic → **Copiază diagnosticul** | Fără e-mail, parole, tokenuri; căi anonimizate | |
| 15 | Avertismentele pentru fișiere nesemnate | Decizie MVP: nesemnat. SmartScreen afișează avertismentul documentat; pe un calculator cu Smart App Control activ blocarea este cea documentată (vezi DECIZII-DISTRIBUIRE.md) | |
| 16 | Pe un calculator cu o versiune anterioară instalată (cu pornire automată activă): pornește noul executabil din locația stabilă | Configurația, istoricul și starea notificărilor sunt preluate; sarcina anterioară este înlocuită de `Meridian.OneDriveMonitor` (o singură sarcină); fără al doilea monitor | |
| 17 | Pornește noul executabil cât timp versiunea anterioară rulează | Se închide cu mesaj; versiunea anterioară nu este oprită | |
| 18 | Prima notificare reală după migrare | Titlu „Meridian – …”, numele aplicației în Centrul de notificări este „Meridian OneDrive Monitor”; butoanele funcționează | |

Fără toate punctele 1–18 bifate versiunea 1.0.0 nu trebuie considerată pregătită pentru producție.
