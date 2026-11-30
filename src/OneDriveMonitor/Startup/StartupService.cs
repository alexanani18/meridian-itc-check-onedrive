using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Startup;

/// <summary>
/// Pornirea automata prin Task Scheduler, doar cu sarcina proprie. Starea efectiva se citeste din Task Scheduler;
/// config.json retine doar preferinta. Nu se atinge nicio sarcina straina (nici macar cu acelasi nume).
/// </summary>
public sealed class StartupService : IStartupService
{
    public static readonly TimeSpan RestartDelay = TimeSpan.FromMinutes(5);

    private readonly ITaskSchedulerClient _client;
    private readonly StableLocation _stable;
    private readonly Func<string> _currentExecutable;
    private readonly Func<string> _userId;
    private readonly Func<DateTime> _now;
    private readonly ILog _log;
    private readonly string _taskName;
    private readonly Func<string?> _userSid;
    private readonly Func<string?>? _legacyConflict;
    private readonly Func<string, bool>? _isInstalledExecutable;
    private readonly object _lock = new();

    public StartupService(ITaskSchedulerClient client, StableLocation stable, Func<string> currentExecutable,
        Func<string> userId, ILog log, Func<DateTime>? now = null, string taskName = TaskDefinition.DefaultTaskName,
        Func<string?>? userSid = null, Func<string?>? legacyConflict = null, Func<string, bool>? isInstalledExecutable = null)
    {
        _isInstalledExecutable = isInstalledExecutable;
        _legacyConflict = legacyConflict;
        _client = client;
        _stable = stable;
        _currentExecutable = currentExecutable;
        _userId = userId;
        _log = log;
        _now = now ?? (() => DateTime.Now);
        _taskName = taskName;
        _userSid = userSid ?? DefaultSid;
    }

    public string StableExecutablePath => _stable.ExecutablePath;

    /// <summary>Executabilul instalat de installer este deja intr-o locatie permanenta (si actualizata): nu se propune copierea.</summary>
    public bool NeedsLocationChoice
    {
        get
        {
            var current = _currentExecutable();
            return !_stable.IsStable(current) && _isInstalledExecutable?.Invoke(current) != true;
        }
    }

    public StartupStatus GetStatus()
    {
        lock (_lock) return ReadStatus().Status;
    }

    public StartupResult Enable(bool copyToStableLocation, bool monitoringEnabled)
    {
        // Cat timp pornirea automata a versiunii anterioare este activa, o a doua sarcina de supraveghere ar duce la doi monitori.
        if (_legacyConflict?.Invoke() is { } conflict)
        {
            _log.Warn("Activarea pornirii automate este blocată: " + conflict);
            return StartupResult.Fail(conflict);
        }

        return EnableCore(copyToStableLocation, monitoringEnabled);
    }

    /// <summary>Activarea folosita de migrarea sarcinii anterioare: ea rezolva conflictul, deci nu este blocata de el.</summary>
    public StartupResult EnableForMigration(bool monitoringEnabled) => EnableCore(false, monitoringEnabled);

    private StartupResult EnableCore(bool copyToStableLocation, bool monitoringEnabled)
    {
        lock (_lock)
        {
            var current = _currentExecutable();
            string exe;

            if (copyToStableLocation && !_stable.IsStable(current))
            {
                var copy = _stable.CopyFrom(current);
                if (!copy.Success)
                {
                    _log.Warn($"Copierea în locația stabilă a eșuat: {copy.Error}");
                    return StartupResult.Fail(copy.Error ?? "Copierea executabilului a eșuat.");
                }

                exe = _stable.ExecutablePath;
                _log.Info(copy.AlreadyUpToDate
                    ? "Executabilul din locația stabilă este deja actual."
                    : "Executabilul a fost copiat în locația stabilă.");
            }
            else exe = current;

            var problem = StableLocation.CheckLaunchable(exe);
            if (problem is not null)
            {
                _log.Warn($"Executabil nepotrivit pentru pornirea automată: {problem}");
                return StartupResult.Fail(problem);
            }

            return Register(exe, monitoringEnabled, DateTime.MinValue, copyToStableLocation && exe != current
                ? $"Executabilul a fost copiat în locația stabilă; copia va fi folosită la următoarea pornire."
                : null);
        }
    }

    public StartupResult Disable()
    {
        lock (_lock)
        {
            var read = ReadStatus();
            switch (read.Status.State)
            {
                case StartupState.NotConfigured:
                case StartupState.Conflict:        // sarcina cu acest nume nu este a noastra: nu exista nimic de eliminat si nu o atingem
                    return StartupResult.Ok();
                case StartupState.Unavailable:
                    return StartupResult.Fail(read.Status.Problem!);
            }

            try
            {
                _client.Delete(_taskName);
                if (_client.Get(_taskName) is not null)
                    return StartupResult.Fail("Sarcina de pornire automată nu a putut fi eliminată.");
            }
            catch (OsSchedulerException ex)
            {
                _log.Error("Eliminarea sarcinii a eșuat.", ex);
                return StartupResult.Fail(Friendly(ex, "eliminată"));
            }

            _log.Info("Sarcina de pornire automată a fost eliminată.");
            return StartupResult.Ok();
        }
    }

    public StartupResult SyncSupervision(bool monitoringEnabled)
    {
        lock (_lock)
        {
            var read = ReadStatus();
            if (read.Status.State != StartupState.Enabled || read.Status.ExecutablePath is null) return StartupResult.Ok();
            if (read.Status.SupervisionActive == monitoringEnabled) return StartupResult.Ok();

            var result = Register(read.Status.ExecutablePath, monitoringEnabled, DateTime.MinValue, null);
            if (result.Success)
                _log.Info(monitoringEnabled ? "Supravegherea automată a fost reactivată." : "Supravegherea automată a fost dezactivată (monitorizare oprită).");
            return result;
        }
    }

    public bool ScheduleRestart(bool monitoringEnabled)
    {
        try
        {
            lock (_lock)
            {
                if (!monitoringEnabled) return false;

                var read = ReadStatus();
                if (read.Status is not { State: StartupState.Enabled, ExecutablePath: not null }) return false;

                // Prima repornire la ~5 minute de la inchidere; apoi repetarea continua din acel moment.
                var result = Register(read.Status.ExecutablePath, true, _now() + RestartDelay, null);
                if (result.Success) _log.Info("Repornirea automată a fost programată peste ~5 minute.");
                return result.Success;
            }
        }
        catch (Exception ex)
        {
            _log.Error("Programarea repornirii a eșuat.", ex);
            return false;
        }
    }

    public ExitRestartInfo GetExitInfo(bool monitoringEnabled)
    {
        const string stopped = "Monitorizarea va fi oprită temporar.";
        StartupStatus status;
        try { status = GetStatus(); }
        catch (Exception) { status = new StartupStatus(StartupState.Unavailable); }

        switch (status)
        {
            case { State: StartupState.Enabled, SupervisionActive: true } when monitoringEnabled:
                return new ExitRestartInfo(true,
                    stopped + "\n\nPornirea automată este activată: aplicația va fi repornită automat în aproximativ 5 minute.");

            case { State: StartupState.Enabled }:
                return new ExitRestartInfo(false,
                    stopped + "\n\nMonitorizarea OneDrive este dezactivată, deci aplicația nu va fi repornită automat. " +
                    "Va rămâne închisă până la pornirea manuală sau până la următoarea autentificare în Windows.");

            case { State: StartupState.NotConfigured }:
                return new ExitRestartInfo(false,
                    stopped + "\n\nRepornirea automată nu este activă. Aplicația va rămâne închisă până la pornirea manuală " +
                    "sau până la activarea pornirii automate din Setări.");

            default:
                return new ExitRestartInfo(false,
                    stopped + "\n\nRepornirea automată nu este disponibilă acum (configurația de pornire necesită atenție). " +
                    "Aplicația va rămâne închisă până la pornirea manuală.");
        }
    }

    // ---- interne ----

    private sealed record Read(StartupStatus Status, TaskSnapshot? Snapshot);

    private Read ReadStatus()
    {
        TaskSnapshot? snapshot;
        try { snapshot = _client.Get(_taskName); }
        catch (OsSchedulerException ex)
        {
            _log.Warn($"Task Scheduler nu a putut fi interogat: {ex.Message}");
            return new Read(new StartupStatus(StartupState.Unavailable, Problem: Friendly(ex, "citită")), null);
        }

        if (snapshot is null) return new Read(new StartupStatus(StartupState.NotConfigured), null);

        var accepted = new[] { _userId(), _userSid() }.OfType<string>().ToArray();
        var inspection = TaskDefinition.Inspect(snapshot.Xml, accepted);
        if (!inspection.IsOurs)
        {
            return new Read(new StartupStatus(StartupState.Conflict,
                Problem: $"Există deja o sarcină numită „{_taskName}” care nu aparține aplicației. Nu a fost modificată; redenumește-o din Task Scheduler."),
                snapshot);
        }

        var problems = inspection.Problems.ToList();
        if (!snapshot.Enabled && !problems.Contains("Sarcina este dezactivată în Task Scheduler."))
            problems.Add("Sarcina este dezactivată în Task Scheduler.");

        if (inspection.ExecutablePath is not null && !File.Exists(inspection.ExecutablePath))
            problems.Add("Executabilul configurat nu mai există (a fost mutat sau șters).");

        if (problems.Count > 0)
        {
            return new Read(new StartupStatus(StartupState.NeedsRepair, false, inspection.ExecutablePath,
                "Configurația de pornire automată necesită reparare. " + string.Join(" ", problems)), snapshot);
        }

        return new Read(new StartupStatus(StartupState.Enabled, inspection.SupervisionActive, inspection.ExecutablePath), snapshot);
    }

    /// <summary>Inregistreaza sarcina proprie, apoi o recitește: succes doar daca Windows o confirma valida.</summary>
    private StartupResult Register(string exe, bool supervise, DateTime supervisionStart, string? info)
    {
        var existing = ReadStatus();
        switch (existing.Status.State)
        {
            case StartupState.Conflict:
                _log.Warn("Conflict de nume cu o sarcină străină; nu se modifică.");
                return StartupResult.Fail(existing.Status.Problem!);
            case StartupState.Unavailable:
                return StartupResult.Fail(existing.Status.Problem!);
        }

        var wasPresent = existing.Snapshot is not null;
        var start = supervisionStart == DateTime.MinValue ? _now() + RestartDelay : supervisionStart;
        var xml = TaskDefinition.Build(new TaskSpec(_userId(), exe, supervise, start));

        try
        {
            _client.Register(_taskName, xml);
        }
        catch (OsSchedulerException ex)
        {
            _log.Error("Înregistrarea sarcinii a eșuat.", ex);
            return StartupResult.Fail(Friendly(ex, "creată"));
        }

        var verified = ReadStatus();
        if (verified.Status.State != StartupState.Enabled
            || !string.Equals(verified.Status.ExecutablePath, exe, StringComparison.OrdinalIgnoreCase)
            || verified.Status.SupervisionActive != supervise)
        {
            _log.Error($"Sarcina înregistrată nu a trecut verificarea ({verified.Status.State}).");
            if (!wasPresent)
            {
                try { _client.Delete(_taskName); } catch (OsSchedulerException) { /* nu lasam o sarcina pe jumatate valida */ }
            }

            return StartupResult.Fail("Sarcina de pornire automată a fost creată, dar Windows nu a confirmat configurarea corectă.");
        }

        _log.Info($"Sarcina de pornire automată {(wasPresent ? "actualizată" : "creată")} și verificată (supraveghere: {(supervise ? "activă" : "inactivă")}).");
        return StartupResult.Ok(info);
    }

    private static string? DefaultSid() => System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;

    private static string Friendly(OsSchedulerException ex, string verb) =>
        ex.AccessDenied
            ? $"Windows nu a permis ca sarcina să fie {verb} (politici de securitate sau drepturi insuficiente). Contactează administratorul."
            : $"Sarcina nu a putut fi {verb}: {ex.Message}";
}
