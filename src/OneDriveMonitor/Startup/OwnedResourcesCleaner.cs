using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Startup;

public sealed record CleanupSummary(bool TaskRemoved, int ToastRegistrationsRemoved, bool StableCopyRemoved, string? Problem);

/// <summary>
/// Curatarea controlata a resurselor create pentru pornirea automata (pentru dezinstalare/MVP 5; nu este expusa in interfata):
/// sarcina proprie din Task Scheduler, inregistrarile Toast proprii si, optional, copia din locatia stabila.
/// Nu sterge niciodata configuratia, istoricul, jurnalele, fisierele utilizatorului sau fisiere OneDrive.
/// </summary>
public sealed class OwnedResourcesCleaner
{
    private readonly IStartupService _startup;
    private readonly ToastRegistrationMaintenance _toast;
    private readonly StableLocation _stable;
    private readonly ILog _log;

    public OwnedResourcesCleaner(IStartupService startup, ToastRegistrationMaintenance toast, StableLocation stable, ILog log)
    {
        _startup = startup;
        _toast = toast;
        _stable = stable;
        _log = log;
    }

    public CleanupSummary Run(string currentExecutable, bool removeStableCopy)
    {
        var task = _startup.Disable();
        if (!task.Success) _log.Warn("Sarcina de pornire automată nu a putut fi eliminată la curățare: " + task.Error);

        var toast = _toast.RemoveAllOwn();
        var copy = removeStableCopy && _stable.TryRemoveCopy(currentExecutable);

        _log.Info($"Curățare resurse proprii: sarcină eliminată={task.Success}, înregistrări Toast={toast}, copie stabilă eliminată={copy}.");
        return new CleanupSummary(task.Success, toast, copy, task.Success ? null : task.Error);
    }
}
