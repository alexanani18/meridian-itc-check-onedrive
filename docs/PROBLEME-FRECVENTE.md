# Probleme frecvente – Meridian OneDrive Monitor 1.0.0

Pentru orice problemă: System Tray → **Diagnostic aplicație** → **Copiază diagnosticul** și trimite textul către IT.

**OneDrive nu este instalat** (bulină roșie, notificare „OneDrive nu este instalat”)
Aplicația nu l-a găsit în locațiile standard sau fișierul nu a trecut verificarea de securitate. Instalează OneDrive de pe pagina oficială Microsoft
(butonul din notificare deschide pagina). Aplicația nu instalează nimic.

**OneDrive nu pornește** (roșu, „OneDrive nu a pornit după două încercări”)
Pornirea automată este suspendată 15 minute. Deschide OneDrive manual din meniul Start, apoi apasă **Verifică acum**. Dacă se repetă, trimite diagnosticul la IT.

**OneDrive nu este configurat** (roșu, „necesită configurare”)
OneDrive rulează, dar nu are niciun cont. Deschide OneDrive și autentifică-te (butonul „Deschide OneDrive” din notificare).

**Starea este necunoscută** (galben)
Aplicația nu a putut stabili sigur dacă OneDrive rulează (de exemplu, Windows a refuzat citirea unor informații). Nu se pornește nimic și nu se trimit
notificări. Încearcă **Verifică acum**; dacă rămâne galben, verifică jurnalele și trimite diagnosticul.

**Bulină verde, dar fișierele nu se sincronizează**
Verde înseamnă doar „OneDrive rulează și are un cont configurat”. Aplicația **nu verifică sincronizarea**. Deschide pictograma OneDrive de lângă ceas.

**Monitorul nu pornește odată cu Windows**
Setări → verifică „Pornire automată”. Dacă scrie *Problemă* sau *Necesită reparare*, apasă **Repară pornirea automată**. Dacă scrie *Dezactivată*,
bifează opțiunea și Salvează. Dacă Windows refuză (politici de securitate), contactează IT.

**Notificările nu apar**
Diagnostic → *Notificări*: „Dezactivate” = opțiunea din Setări este oprită; „Blocate de Windows” = Setări Windows → Sistem → Notificări (sau Focus Assist /
politică de grup). Aplicația continuă să monitorizeze și să scrie în Istoric.

**Pornirea automată necesită reparare**
Cauze: executabilul a fost mutat sau șters, sarcina a fost dezactivată sau modificată în Task Scheduler. Setări → **Repară pornirea automată**
(refolosește doar sarcina proprie). Dacă există o sarcină străină cu același nume, aplicația nu o modifică – IT trebuie să o redenumească.

**Apare un avertisment SmartScreen**
Installerul și executabilul 1.0.0 nu sunt semnate digital (decizie pentru această versiune). Continuă (**Mai multe informații → Executați oricum**)
doar dacă fișierul provine de la Meridian-ITC și suma SHA-256 se potrivește.

**Windows blochează installerul sau aplicația fără opțiune de continuare**
Pe calculatorul este activ Smart App Control, care blochează fișierele nesemnate. Nu dezactiva protecția; contactează Meridian-ITC.
