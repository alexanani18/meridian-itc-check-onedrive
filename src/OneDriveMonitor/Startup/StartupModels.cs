namespace Meridian.OneDriveMonitor.Startup;

/// <summary>Starea EFECTIVA a pornirii automate, citita din Task Scheduler (nu din config.json).</summary>
public enum StartupState
{
    /// <summary>Nu exista sarcina proprie.</summary>
    NotConfigured,
    /// <summary>Sarcina proprie exista, este activa si arata spre un executabil existent.</summary>
    Enabled,
    /// <summary>Sarcina proprie exista, dar este dezactivata, modificata sau arata spre un executabil care lipseste.</summary>
    NeedsRepair,
    /// <summary>Exista o sarcina cu acelasi nume, dar nu a fost creata de aplicatie. Nu este atinsa.</summary>
    Conflict,
    /// <summary>Task Scheduler nu a putut fi interogat (acces refuzat, serviciu oprit, politica).</summary>
    Unavailable,
}

/// <param name="SupervisionActive">Declansatorul periodic (repornirea dupa inchidere/crash) este activ.</param>
/// <param name="ExecutablePath">Executabilul configurat in sarcina (daca exista).</param>
/// <param name="Problem">Descriere accesibila pentru utilizator cand starea nu este Enabled/NotConfigured.</param>
public sealed record StartupStatus(
    StartupState State,
    bool SupervisionActive = false,
    string? ExecutablePath = null,
    string? Problem = null)
{
    public bool IsEnabled => State == StartupState.Enabled;
}

public sealed record StartupResult(bool Success, string? Error = null, string? Info = null)
{
    public static StartupResult Ok(string? info = null) => new(true, null, info);
    public static StartupResult Fail(string error) => new(false, error);
}

/// <param name="Xml">Definitia XML a sarcinii, asa cum o raporteaza Windows.</param>
public sealed record TaskSnapshot(string Xml, bool Enabled);

/// <summary>Acces minimal la Task Scheduler (inlocuibil in teste). Operatiile arunca <see cref="OsSchedulerException"/>.</summary>
public interface ITaskSchedulerClient
{
    /// <returns>null daca sarcina nu exista.</returns>
    TaskSnapshot? Get(string taskName);

    /// <summary>Creeaza sau actualizeaza sarcina pentru utilizatorul curent (token interactiv, fara elevare).</summary>
    void Register(string taskName, string xml);

    void Delete(string taskName);
}

public sealed class OsSchedulerException : Exception
{
    public OsSchedulerException(string message, Exception? inner = null) : base(message, inner) { }

    /// <summary>true cand cauza este lipsa drepturilor (nu este nevoie de administrator in mod normal).</summary>
    public bool AccessDenied { get; init; }
}

public interface IStartupService
{
    StartupStatus GetStatus();

    /// <summary>true daca executabilul curent nu este in locatia stabila (se poate oferi copierea).</summary>
    bool NeedsLocationChoice { get; }

    string StableExecutablePath { get; }

    StartupResult Enable(bool copyToStableLocation, bool monitoringEnabled);

    StartupResult Disable();

    /// <summary>Activeaza/dezactiveaza doar supravegherea periodica (cand monitorizarea OneDrive se activeaza/dezactiveaza).</summary>
    StartupResult SyncSupervision(bool monitoringEnabled);

    /// <summary>Apelat la inchiderea ceruta de utilizator: aduce prima repornire la ~5 minute de acum. Nu arunca exceptii.</summary>
    bool ScheduleRestart(bool monitoringEnabled);

    ExitRestartInfo GetExitInfo(bool monitoringEnabled);
}

/// <summary>Ce se va intampla dupa inchidere, in functie de starea REALA a supravegherii.</summary>
public sealed record ExitRestartInfo(bool WillRestart, string Message);
