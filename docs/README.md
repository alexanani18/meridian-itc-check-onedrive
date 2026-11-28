# Meridian OneDrive Monitor – documentație

**Versiune: 1.0.0**

| Document | Pentru cine |
| --- | --- |
| [GHID-INSTALARE.md](GHID-INSTALARE.md) | utilizatori – prima pornire și pornirea automată |
| [GHID-UTILIZARE.md](GHID-UTILIZARE.md) | utilizatori – ce înseamnă culorile, istoric, setări, diagnostic |
| [GHID-ACTUALIZARE.md](GHID-ACTUALIZARE.md) | administrator IT – actualizare manuală sigură |
| [GHID-DEZINSTALARE.md](GHID-DEZINSTALARE.md) | utilizatori / IT – eliminarea aplicației |
| [PROBLEME-FRECVENTE.md](PROBLEME-FRECVENTE.md) | utilizatori – ce fac dacă… |
| [DECIZII-DISTRIBUIRE.md](DECIZII-DISTRIBUIRE.md) | IT / dezvoltare – profil de publicare, măsurători, semnare, Task Scheduler |
| [VALIDARE-INAINTE-DE-DISTRIBUIRE.md](VALIDARE-INAINTE-DE-DISTRIBUIRE.md) | IT – verificările obligatorii pe un calculator cu OneDrive real |

Aplicația monitorizează **local** dacă Microsoft OneDrive este instalat, pornit și are un cont configurat. Nu confirmă că sincronizarea
funcționează, nu citește parole, tokenuri, e-mailuri sau fișiere OneDrive și nu trimite date nicăieri.

Versiunea este definită într-un singur loc: proprietatea `Version` din `src/OneDriveMonitor/OneDriveMonitor.csproj`.
