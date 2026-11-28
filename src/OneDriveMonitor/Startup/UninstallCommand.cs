namespace Meridian.OneDriveMonitor.Startup;

public enum UninstallOutcome
{
    /// <summary>Utilizatorul a refuzat; nu s-a modificat nimic.</summary>
    Cancelled,
    /// <summary>Executabilul curent este chiar copia din locatia stabila: nu se sterge un executabil aflat in executie.</summary>
    RunningFromStableLocation,
    Done,
}

/// <summary>
/// Curatarea la dezinstalare, rulata explicit cu argumentul „--uninstall” dintr-un executabil aflat in ALT folder decat
/// locatia stabila, cand monitorul nu ruleaza. Foloseste <see cref="OwnedResourcesCleaner"/> (sarcina proprie, inregistrarile
/// Toast proprii si copia din locatia stabila). Configuratia, istoricul si jurnalele raman. Nu atinge fisiere OneDrive,
/// sarcini straine sau inregistrarile altor aplicatii, si nu isi sterge niciodata propriul executabil.
/// </summary>
public sealed class UninstallCommand
{
    public const string Argument = "--uninstall";

    private readonly OwnedResourcesCleaner _cleaner;
    private readonly StableLocation _stable;
    private readonly string _currentExecutable;
    private readonly Func<string, bool> _confirm;

    public UninstallCommand(OwnedResourcesCleaner cleaner, StableLocation stable, string currentExecutable,
        Func<string, bool> confirm)
    {
        _cleaner = cleaner;
        _stable = stable;
        _currentExecutable = currentExecutable;
        _confirm = confirm;
    }

    public CleanupSummary? Summary { get; private set; }

    /// <summary>Mesajul final pentru utilizator (si pentru jurnal).</summary>
    public string Message { get; private set; } = "";

    public UninstallOutcome Run()
    {
        if (_stable.IsStable(_currentExecutable))
        {
            Message = "Această copie rulează chiar din locația stabilă și nu poate fi ștearsă cât timp este în uz. " +
                      "Copiază MeridianOneDriveMonitor.exe într-un alt folder (de exemplu Desktop) și pornește din acel loc " +
                      "cu argumentul --uninstall.";
            return UninstallOutcome.RunningFromStableLocation;
        }

        var question = "Se vor elimina: sarcina de pornire automată a Meridian OneDrive Monitor, înregistrările proprii de " +
                       "notificări și copia aplicației din locația stabilă.\n\n" +
                       "Configurația, istoricul și jurnalele se păstrează. Fișierele OneDrive nu sunt atinse.\n\nContinui?";
        if (!_confirm(question))
        {
            Message = "Dezinstalarea a fost anulată. Nu s-a modificat nimic.";
            return UninstallOutcome.Cancelled;
        }

        Summary = _cleaner.Run(_currentExecutable, removeStableCopy: true);
        Message = "Curățare încheiată.\n" +
                  $"• Sarcina de pornire automată: {(Summary.TaskRemoved ? "eliminată sau inexistentă" : "NU a putut fi eliminată – " + Summary.Problem)}\n" +
                  $"• Înregistrări de notificări eliminate: {Summary.ToastRegistrationsRemoved}\n" +
                  $"• Copia din locația stabilă: {(Summary.StableCopyRemoved ? "eliminată" : "nu a fost eliminată (inexistentă sau în uz)")}\n\n" +
                  "Configurația, istoricul și jurnalele au fost păstrate. Poți șterge acest executabil manual.";
        return UninstallOutcome.Done;
    }
}
