using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Migration;

public enum LegacyTaskOutcome
{
    /// <summary>Nu exista sarcina anterioara.</summary>
    NotPresent,
    /// <summary>Exista o sarcina cu numele vechi, dar apartenenta nu poate fi demonstrata: nu este atinsa.</summary>
    ForeignLeftUntouched,
    /// <summary>Sarcina noua a fost creata si verificata, apoi sarcina anterioara a fost eliminata.</summary>
    Migrated,
    /// <summary>Sarcina noua era deja activa si valida; sarcina anterioara (duplicat) a fost eliminata.</summary>
    LegacyRemovedNewAlreadyActive,
    /// <summary>Executabilul curent nu este in locatia stabila: copierea necesita acordul utilizatorului (Setari). Nimic modificat.</summary>
    DeferredNeedsStableLocation,
    /// <summary>Sarcina anterioara este dezactivata/modificata sau starea sarcinii noi nu permite migrarea sigura. Nimic modificat.</summary>
    NotMigratable,
    /// <summary>Migrarea a esuat; sarcina anterioara a ramas, iar sarcina noua a fost anulata ca sa nu existe doua active.</summary>
    Failed,
}

public sealed record LegacyTaskResult(LegacyTaskOutcome Outcome, string? Detail = null);

/// <summary>
/// Migreaza sarcina Task Scheduler a aplicatiei anterioare. Sarcina veche este atinsa NUMAI daca <see cref="LegacyTaskInspector"/>
/// o declara a aplicatiei anterioare (marcaj + actiune). Ordinea: creeaza sarcina noua -> verifica -> abia apoi elimina sarcina veche.
/// Fereastra in care exista ambele sarcini nu poate produce doi monitori: aceasta instanta detine mutex-ul nou SI pe cel anterior
/// (vezi SingleInstanceGuard), deci orice lansare a unui executabil de catre una dintre sarcini iese imediat.
/// La orice esec nu raman doua sarcini active. Nu porneste sarcini, nu opreste procese si nu cere administrator.
/// </summary>
public sealed class LegacyTaskMigrator
{
    private readonly LegacyTaskInspector _inspector;
    private readonly ITaskSchedulerClient _client;
    private readonly IStartupService _startup;
    private readonly Func<bool, StartupResult>? _enable;
    private readonly ILog _log;

    /// <param name="enable">
    /// Activarea sarcinii noi in cadrul migrarii (ocoleste blocarea pentru conflict, pe care migrarea tocmai o rezolva);
    /// implicit <see cref="IStartupService.Enable"/>.
    /// </param>
    public LegacyTaskMigrator(ITaskSchedulerClient client, IStartupService startup, Func<string> userId,
        Func<string?> userSid, ILog log,
        string legacyTaskName = LegacyIdentity.TaskName, string legacyMarker = LegacyIdentity.TaskOwnershipMarker,
        Func<bool, StartupResult>? enable = null)
    {
        _client = client;
        _startup = startup;
        _enable = enable;
        _log = log;
        _inspector = new LegacyTaskInspector(client, userId, userSid, legacyTaskName, legacyMarker);
    }

    public LegacyTaskResult Run()
    {
        try
        {
            var result = RunCore();
            if (result.Outcome != LegacyTaskOutcome.NotPresent)
                _log.Info($"Migrare sarcină Task Scheduler anterioară: {result.Outcome}{(result.Detail is null ? "" : " (" + result.Detail + ")")}.");
            return result;
        }
        catch (OsSchedulerException ex)
        {
            _log.Warn($"Sarcina anterioară nu a putut fi verificată: {ex.Message}");
            return new LegacyTaskResult(LegacyTaskOutcome.Failed, ex.Message);
        }
    }

    private LegacyTaskResult RunCore()
    {
        var legacy = _inspector.Inspect();
        switch (legacy.Kind)
        {
            case LegacyTaskKind.Absent:
                return new LegacyTaskResult(LegacyTaskOutcome.NotPresent);
            case LegacyTaskKind.Foreign:
                return new LegacyTaskResult(LegacyTaskOutcome.ForeignLeftUntouched);
            case LegacyTaskKind.Unreadable:
                return new LegacyTaskResult(LegacyTaskOutcome.Failed, legacy.Problem);
            case LegacyTaskKind.OwnedDisabled:
                // Preferinta utilizatorului: o sarcina dezactivata nu poate lansa nimic si nu este nici reactivata, nici stearsa.
                return new LegacyTaskResult(LegacyTaskOutcome.NotMigratable, "sarcina anterioară este dezactivată");
        }

        var current = _startup.GetStatus();
        switch (current.State)
        {
            case StartupState.Enabled:
                return RemoveLegacy(LegacyTaskOutcome.LegacyRemovedNewAlreadyActive, rollbackNew: false);

            case StartupState.NotConfigured:
                break;

            default:   // Conflict / NeedsRepair / Unavailable: nu se construieste peste o stare neclara
                return new LegacyTaskResult(LegacyTaskOutcome.NotMigratable, $"sarcina nouă: {current.State}");
        }

        // O sarcina anterioara modificata fata de definitia aplicatiei nu se reproduce automat intr-una noua.
        if (!legacy.Inspection!.IsValid)
            return new LegacyTaskResult(LegacyTaskOutcome.NotMigratable, "sarcina anterioară a fost modificată");

        // Nu se copiaza si nu se suprascrie niciun executabil fara acordul utilizatorului.
        if (_startup.NeedsLocationChoice)
            return new LegacyTaskResult(LegacyTaskOutcome.DeferredNeedsStableLocation);

        var supervise = legacy.Inspection.SupervisionActive;
        var created = _enable is not null
            ? _enable(supervise)
            : _startup.Enable(copyToStableLocation: false, monitoringEnabled: supervise);
        if (!created.Success)
            return new LegacyTaskResult(LegacyTaskOutcome.Failed, created.Error);

        if (!_startup.GetStatus().IsEnabled)
        {
            _startup.Disable();
            return new LegacyTaskResult(LegacyTaskOutcome.Failed, "sarcina nouă nu a putut fi verificată");
        }

        return RemoveLegacy(LegacyTaskOutcome.Migrated, rollbackNew: true);
    }

    private LegacyTaskResult RemoveLegacy(LegacyTaskOutcome success, bool rollbackNew)
    {
        try
        {
            _client.Delete(_inspector.TaskName);
            if (_client.Get(_inspector.TaskName) is null) return new LegacyTaskResult(success);
        }
        catch (OsSchedulerException ex)
        {
            _log.Warn($"Sarcina anterioară nu a putut fi eliminată: {ex.Message}");
        }

        // Sarcina anterioara a ramas: o sarcina noua creata de aceasta migrare se anuleaza, ca sa nu existe doua active.
        if (rollbackNew) _startup.Disable();
        return new LegacyTaskResult(LegacyTaskOutcome.Failed, "sarcina anterioară nu a putut fi eliminată");
    }
}
