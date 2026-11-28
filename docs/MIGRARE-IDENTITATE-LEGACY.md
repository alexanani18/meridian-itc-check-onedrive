# Migrare de la identitatea anterioară (document tehnic pentru dezvoltatori)

> Acest document este singurul loc în care se păstrează numele identității anterioare. **Nu face parte din pachetul de distribuire**
> și nu trebuie copiat lângă executabil. Ghidurile pentru utilizatori folosesc exclusiv „Meridian OneDrive Monitor” / „Meridian-ITC”.

Aplicația se numea anterior **ROCKTRANS OneDrive Monitor** (V1.0.0, executabil `RocktransOneDriveMonitor.exe`). Din MVP 5.1 identitatea este
**Meridian OneDrive Monitor** de **Meridian-ITC**; versiunea rămâne 1.0.0, logica de monitorizare OneDrive nu s-a modificat.

## Tabel de corespondență

| Element | Identitate anterioară | Identitate nouă |
| --- | --- | --- |
| Executabil / AssemblyName | `RocktransOneDriveMonitor.exe` | `MeridianOneDriveMonitor.exe` |
| Namespace rădăcină | `Rocktrans.OneDriveMonitor` | `Meridian.OneDriveMonitor` |
| Soluție | `RocktransOneDriveMonitor.sln` | `MeridianOneDriveMonitor.sln` |
| Mutex instanță unică | `Local\ROCKTRANS.OneDriveMonitor.<SID>` | `Local\Meridian.OneDriveMonitor.<SID>` |
| Sarcină Task Scheduler | `ROCKTRANS.OneDriveMonitor` | `Meridian.OneDriveMonitor` |
| Marcaj de proprietate (descrierea sarcinii) | `ManagedBy=ROCKTRANS.OneDriveMonitor` | `ManagedBy=Meridian.OneDriveMonitor` |
| Date locale | `%LOCALAPPDATA%\ROCKTRANS\OneDriveMonitor\` | `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\` |
| Executabil stabil | `…\ROCKTRANS\OneDriveMonitor\App\` | `…\Meridian-ITC\OneDriveMonitor\App\` |
| Nume afișat Toast (HKCU `AppUserModelId`) | titlul/numele de assembly vechi | `Meridian OneDrive Monitor` |
| Grup Toast / User-Agent conectivitate | `ROCKTRANS` / `ROCKTRANS-OneDriveMonitor-Connectivity` | `Meridian` / `Meridian-OneDriveMonitor-Connectivity` |
| Variabile de test | `ROCKTRANS_INTEGRATION`, `ROCKTRANS_PUBLISHED_DIR` | `MERIDIAN_INTEGRATION`, `MERIDIAN_PUBLISHED_DIR` |

Identificatorii vechi folosiți de cod pentru detectare/migrare sunt grupați în `src/OneDriveMonitor/Migration/LegacyIdentity.cs` și în
`AppPaths.LegacyDataDirectory`. Aceste două fișiere sunt singurele din cod în care identitatea veche apare; un test automat o verifică.

## Ce se întâmplă la prima pornire a noii versiuni

Ordinea din `Program.cs`: instanța unică → detectarea instanței vechi → migrarea datelor → încărcarea configurației → migrarea sarcinii →
curățarea înregistrărilor Toast.

### 1. Instanța veche (protecție în ambele ordini de pornire)
Instanța Meridian detine **două mutex-uri**: pe cel nou și pe cel al versiunii anterioare (`Program.Decide`).

* **Versiunea veche rulează înainte:** mutex-ul ei există deja, deci Meridian se închide fără a porni un al doilea monitor (cu mesaj și pași clari dacă nu e lansată de Task Scheduler). Procesul vechi **nu este oprit**; mutex-ul nu e modificat.
* **Meridian rulează înainte:** deține și numele mutex-ului anterior. O lansare ulterioară a executabilului vechi (manuală sau din sarcina veche) vede „o instanță există deja” și iese singură. Binarul vechi nu e modificat și nu e nevoie de watchdog, serviciu sau oprirea unui proces.
* Dezinstalarea (`--uninstall`) nu este blocată de versiunea veche.
* Dacă Meridian se închide, numele anterior devine liber: versiunea veche poate porni din nou (de exemplu din sarcina veche, dacă aceasta nu a fost migrată).

### 2. Date (`LegacyDataMigrator`)
Elemente: `config.json`, `history.jsonl`, `notification-state.json`. Politica este deterministă:

* se importă **numai** un element care lipsește în locația nouă;
* dacă există deja fișierul nou, acesta rămâne neatins și **nu se combină** cu cel vechi (nu există fuzionare automată);
* configurația și starea anti-spam se validează (JSON valid, ≤ 1 MB); istoricul se importă linie cu linie – liniile ilizibile se omit și se numără;
* scrierea este atomică (fișier temporar `*.migrating-<id>` → mutare fără suprascriere); fișierele temporare rămase după o întrerupere sunt șterse la următoarea rulare;
* originalele nu se șterg și nu se modifică; jurnalele (`Logs\`) rămân în locația veche (nu se mută);
* rezultatul fiecărui element (`Migrated`, `MigratedSkippingInvalidLines`, `KeptExisting`, `SourceInvalid`, `Failed`, `NothingToMigrate`) se scrie în jurnal;
  o migrare incompletă nu este raportată ca reușită;
* idempotent: rulările următoare găsesc fișierele noi și nu fac nimic.

### 3. Sarcina Task Scheduler (`LegacyTaskMigrator`)
Sarcina `ROCKTRANS.OneDriveMonitor` este considerată a aplicației anterioare doar dacă descrierea conține marcajul de proprietate **și** acțiunea
lansează `RocktransOneDriveMonitor.exe`. Altfel nu este atinsă. Pași: citește starea → creează sarcina nouă (prin `StartupService`, cu verificare) →
abia apoi șterge sarcina veche. Reguli:

* se migrează numai o sarcină veche **activă și nemodificată**; una dezactivată sau modificată rămâne ca atare (preferința utilizatorului se respectă);
* se migrează numai dacă executabilul curent este deja în locația stabilă; **nu se copiază niciun executabil fără acordul utilizatorului** (altfel rezultatul este `DeferredNeedsStableLocation` și nimic nu se modifică);
* starea supravegherii periodice (5 minute) se păstrează;
* dacă sarcina nouă era deja activă, sarcina veche (duplicat) se elimină;
* dacă ștergerea sarcinii vechi eșuează, sarcina nouă creată de migrare este anulată, ca să nu rămână două sarcini active;
* nu se creează sarcini doar pentru că aplicația a fost pornită manual.

### 4. Înregistrările Toast
Biblioteca `Microsoft.Toolkit.Uwp.Notifications` derivă AppUserModelID-ul din calea executabilului și numele afișat din titlul assembly-ului;
nu oferă o metodă publică pentru un AUMID personalizat (de exemplu `MeridianITC.OneDriveMonitor`). Noul executabil își creează singur înregistrarea
(HKCU, fără administrator) la prima notificare. Înregistrările anterioare se elimină (`CleanLegacyOrphans`) numai dacă: numele afișat este al aplicației
anterioare, serverul COM este `RocktransOneDriveMonitor.exe`, fișierul **nu mai există** și înregistrarea nouă a executabilului curent este deja prezentă.
Orice altă înregistrare (inclusiv cu nume asemănător) rămâne neatinsă.

## Limitări cunoscute

* **Protecția se bazează pe mutex-ul anterior.** Nu acoperă: o copie modificată a executabilului vechi, o altă sesiune Windows (spațiul `Local` este per sesiune), sau situația în care Meridian nu rulează în acel moment (atunci versiunea veche pornește legitim și, la rândul ei, blochează Meridian până e închisă). Nu putem garanta absolut absența a doi monitori.
* Aplicația nu oprește forțat procesul vechi și nu are watchdog.
* Executabilul `RocktransOneDriveMonitor.exe` din locația stabilă veche nu se șterge automat.
* Jurnalele vechi rămân în `%LOCALAPPDATA%\ROCKTRANS\OneDriveMonitor\Logs`; cele noi încep în locația nouă.
* Dacă fișierele noi și cele vechi există simultan, cele vechi nu sunt importate (politica de mai sus); se pot copia manual.
* Înregistrările Toast anterioare ale căror executabile încă există nu sunt șterse.
## Sarcina anterioară: scenarii și blocarea dublei supravegheri

`LegacyTaskInspector` stabilește starea sarcinii vechi: `Absent`, `Foreign` (nume vechi, dar fără marcaj de proprietate **și** acțiune către executabilul vechi), `OwnedActive`, `OwnedDisabled`, `Unreadable`.

| Scenariu | Comportament |
| --- | --- |
| A. Fără sarcină veche | Pornirea automată Meridian se configurează normal. |
| B. Sarcină veche proprie, activă, nemodificată | Migrare: creare sarcină nouă → verificare → ștergere sarcină veche. Rămâne o singură sarcină activă. |
| C. Aplicația veche rulează | Meridian se închide înainte de orice acces la Task Scheduler; nu se creează și nu se modifică nimic. |
| D. Sarcină neverificabilă / străină | Nu se atinge și nu blochează. Sarcină proprie dar modificată și activă: nu se migrează, nu se atinge, iar activarea pornirii automate Meridian este **blocată** cu instrucțiuni (altfel ar fi două sarcini). |
| E. Sarcină veche dezactivată | Nu se reactivează, nu se șterge, nu blochează (nu poate lansa nimic). |
| F. Migrare eșuată | Dacă crearea eșuează, rămâne doar sarcina veche. Dacă ștergerea celei vechi eșuează, sarcina nouă creată de migrare este anulată (rollback doar asupra resurselor proprii). |

Cât timp o sarcină veche proprie este **activă**, `StartupService.Enable` refuză (mesaj: închide versiunea veche, dezactivează-i pornirea automată, încearcă din nou). Migrarea folosește `EnableForMigration`, deoarece ea rezolvă conflictul.

**Fereastra de concurență** (ambele sarcini există între creare și ștergere): este neutralizată de mutex-uri. Instanța care rulează migrarea deține ambele nume, deci orice lansare de către oricare sarcină iese imediat. Ordinea „creează → verifică → șterge” se păstrează tocmai pentru că permite rollback.

## Procedura de trecere pe un calculator cu versiunea veche

1. Identifică versiunea veche: iconița din System Tray și/sau procesul `RocktransOneDriveMonitor.exe` în Managerul de activități; sarcina `ROCKTRANS.OneDriveMonitor` în Task Scheduler (descrierea conține `ManagedBy=ROCKTRANS.OneDriveMonitor`).
2. În versiunea veche: Setări → debifează pornirea automată → Salvează. Apoi din System Tray: Închide aplicația. (Oprirea o face utilizatorul; Meridian nu oprește procese.)
3. Copiază `MeridianOneDriveMonitor.exe` în `%LOCALAPPDATA%\Meridian-ITC\OneDriveMonitor\App\` și pornește-l de acolo.
4. La prima pornire se migrează automat configurația, istoricul și starea notificărilor (copiere, originalele rămân).
5. Dacă sarcina veche mai există și este activă și nemodificată, se migrează automat; altfel activează pornirea din Setări Meridian (dacă mesajul de blocare apare, dezactivează sarcina veche din Task Scheduler).
6. Verifică: Diagnostic → o singură sarcină activă; în Task Scheduler `ROCKTRANS.OneDriveMonitor` nu mai este activă; un singur proces `MeridianOneDriveMonitor.exe`.
7. Nu șterge executabilul vechi, configurația sau jurnalele vechi automat; pot fi șterse manual după validare.

## Notificări Windows: identitate afișată și notificări istorice

* Biblioteca Toast derivă din executabil atât AppUserModelID-ul (hash al căii), cât și **numele afișat** (din `AssemblyTitle`/`FileDescription`). Build-urile vechi au putut apărea ca `RocktransOneDriveMonitor` (nume de fișier, versiuni de dezvoltare) sau `ROCKTRANS OneDrive Monitor`; Meridian apare ca `Meridian OneDrive Monitor`, iar titlurile încep cu `Meridian –`.
* O notificare cu numele vechi provine **doar de la un executabil vechi** (vezi jurnalul și `history.jsonl` din locația veche: liniile `NotificationShown`). Meridian nu poate modifica notificările deja trimise de acesta.
* **Notificări istorice:** Windows păstrează în Centrul de notificări notificările deja afișate, cu numele și titlul de la momentul afișării. Ele nu se actualizează după rebranding. Se elimină manual din Centrul de notificări (Șterge tot / per aplicație); aplicația nu șterge istoricul Windows și nu atinge înregistrările altor aplicații.
* O înregistrare Toast veche al cărei executabil a dispărut devine inactivă (clic pe notificarea veche nu mai poate activa nimic). Meridian o elimină (`CleanLegacyOrphans`) doar după ce propria înregistrare există.
