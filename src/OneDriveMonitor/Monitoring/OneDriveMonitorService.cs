using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Monitorizare reala OneDrive: verificari periodice (prima dupa o intarziere), pornire automata limitata
/// si o singura verificare la un moment dat. Nu modifica nimic in OneDrive in afara pornirii procesului.
/// </summary>
public sealed class OneDriveMonitorService : IMonitorService, Meridian.OneDriveMonitor.Settings.IMonitorControl, IDisposable
{
    public const string WaitingMessage = "În așteptarea primei verificări.";
    public const string DisabledMessage = "Monitorizarea este dezactivată în configurație.";
    public const string NotInstalledMessage = "OneDrive nu este instalat sau nu a putut fi localizat.";
    public const string StartFailedMessage = "OneDrive nu a pornit după două încercări.";
    public const string SuspendedMessage = "OneDrive este oprit; pornirea automată este suspendată temporar.";
    public const string NeedsSetupMessage = "OneDrive rulează, dar nu are un cont configurat.";
    public const string UnknownConfigMessage = "OneDrive rulează, dar configurația nu a putut fi stabilită fiabil.";
    public const string ActiveMessage = "OneDrive rulează – sincronizare neverificată.";
    public const string ProcessInconclusiveMessage = "Nu s-a putut stabili fiabil dacă OneDrive rulează; nu se încearcă pornirea.";
    public const string ExecutableRejectedMessage = "Executabilul OneDrive găsit nu a trecut validarea de securitate; nu va fi lansat.";
    public const string ExecutableUnverifiableMessage = "Executabilul OneDrive nu a putut fi validat (semnătură neverificabilă); nu va fi lansat.";
    public const string TechnicalErrorMessage = "Verificarea nu a putut fi finalizată (eroare tehnică).";

    private readonly IOneDriveLocator _locator;
    private readonly IOneDriveProcessProbe _process;
    private readonly IOneDriveLauncher _launcher;
    private readonly IOneDriveConfigProbe _config;
    private readonly IDelayProvider _clock;
    private readonly ILog _log;
    private readonly IMonitorEventSink? _sink;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();

    private MonitorOptions _options;
    private MonitorSnapshot _current;
    private Task? _inFlight;
    private Task? _loop;
    private CancellationTokenSource? _loopCts;   // anuleaza bucla si verificarea in curs cand monitorizarea este dezactivata
    private CancellationTokenSource _wake = new(); // intrerupe asteptarea cand se schimba intervalul
    private CancellationTokenSource? _runCts;      // anuleaza verificarea in curs la dezactivare
    private CancellationToken _runToken;           // tokenul verificarii in curs (Publish ignora starile dupa anulare)
    private bool _started;
    private bool _disposed;

    // Stare accesata doar din interiorul verificarii exclusive.
    private readonly Queue<DateTimeOffset> _launchCycles = new();
    private DateTimeOffset _cooldownUntil = DateTimeOffset.MinValue;
    private bool _anyCheckDone;
    private bool? _lastRunning;
    private string? _lastLoggedKey;
    private string? _lastProcessDetail;
    private string? _lastLoggedDetail;
    private OneDriveState _lastLoggedState = OneDriveState.Unknown;

    public OneDriveMonitorService(
        IOneDriveLocator locator,
        IOneDriveProcessProbe process,
        IOneDriveLauncher launcher,
        IOneDriveConfigProbe config,
        MonitorOptions options,
        ILog log,
        IDelayProvider? clock = null,
        IMonitorEventSink? sink = null)
    {
        _sink = sink;
        _locator = locator;
        _process = process;
        _launcher = launcher;
        _config = config;
        _options = options;
        _log = log;
        _clock = clock ?? new SystemDelayProvider();

        _current = options.Enabled
            ? new MonitorSnapshot(MonitorStatus.Unknown, WaitingMessage, null)
            : new MonitorSnapshot(MonitorStatus.Disabled, DisabledMessage, null, OneDriveState.Disabled,
                ProcessState.NotApplicable, ConfigState.NotApplicable);
    }

    public MonitorSnapshot Current => Volatile.Read(ref _current);

    public bool IsAvailable => _options.Enabled && !_disposed;

    public TimeSpan? CheckInterval => _options.Enabled ? _options.Interval : null;

    public event EventHandler? Changed;

    /// <summary>Porneste verificarile periodice. Nu face nimic daca monitorizarea este dezactivata.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;

            if (!_options.Enabled)
            {
                _log.Info("Monitorizare dezactivată în configurație: nu se execută verificări și nu se pornește OneDrive.");
                return;
            }

            StartLoopLocked();
        }
    }

    /// <summary>
    /// Aplica setarile fara restart: activare/dezactivare si interval. Verificarea aflata in desfasurare nu este
    /// intrerupta la schimbarea intervalului; la dezactivare este anulata (nu se mai porneste OneDrive).
    /// Nu opreste si nu modifica procesul OneDrive existent.
    /// </summary>
    public void Reconfigure(bool enabled, TimeSpan interval)
    {
        bool disabledNow = false, enabledNow = false;
        lock (_gate)
        {
            if (_disposed) return;
            var wasEnabled = _options.Enabled;
            var oldInterval = _options.Interval;
            _options = _options with { Enabled = enabled, Interval = interval };

            if (wasEnabled && !enabled)
            {
                _loopCts?.Cancel();
                _runCts?.Cancel();
                _loopCts = null;
                _loop = null;
                disabledNow = true;
            }
            else if (!wasEnabled && enabled)
            {
                enabledNow = true;
                if (_started) StartLoopLocked();
            }
            else if (enabled && interval != oldInterval)
            {
                Interlocked.Exchange(ref _wake, new CancellationTokenSource()).Cancel();
            }
        }

        if (disabledNow)
        {
            _log.Info("Monitorizare dezactivată din setări.");
            PublishForced(Current with
            {
                Status = MonitorStatus.Disabled, State = OneDriveState.Disabled, Message = DisabledMessage,
                Process = ProcessState.NotApplicable, Config = ConfigState.NotApplicable,
                IsChecking = false, Issue = MonitorIssue.None,
            });
        }
        else if (enabledNow)
        {
            _log.Info("Monitorizare activată din setări.");
            PublishForced(Current with
            {
                Status = MonitorStatus.Unknown, State = OneDriveState.Unknown, Message = WaitingMessage,
                Process = ProcessState.Unknown, Config = ConfigState.Unknown, IsChecking = false, Issue = MonitorIssue.None,
            });
        }
    }

    private void StartLoopLocked()
    {
        _loopCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var ct = _loopCts.Token;
        _loop = Task.Run(() => LoopAsync(ct));
    }

    public Task CheckNowAsync(CancellationToken cancellationToken)
    {
        if (!IsAvailable) return Task.CompletedTask;
        return RunExclusive(manual: true).WaitAsync(cancellationToken);
    }

    /// <summary>Echivalentul unei verificari programate (fara bypass de cooldown); pentru teste.</summary>
    internal Task RunScheduledCheckAsync() => RunExclusive(manual: false);

    public void Dispose()
    {
        Task? loop;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            loop = _loop;
        }

        _cts.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* anulare asteptata */ }
        _cts.Dispose();
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await _clock.Delay(_options.InitialDelay, ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                await RunExclusive(manual: false).ConfigureAwait(false);
                var finished = _clock.Now;

                // Asteptare pana la urmatoarea verificare; o schimbare de interval recalculeaza termenul, fara restart.
                while (true)
                {
                    var remaining = finished + _options.Interval - _clock.Now;
                    if (remaining <= TimeSpan.Zero) break;

                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, Volatile.Read(ref _wake).Token);
                    try
                    {
                        await _clock.Delay(remaining, linked.Token).ConfigureAwait(false);
                        break;
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* interval schimbat */ }
                }
            }
        }
        catch (OperationCanceledException) { /* oprire ceruta */ }
        catch (Exception ex) { _log.Error("Bucla de monitorizare s-a oprit neașteptat.", ex); }
    }

    private Task RunExclusive(bool manual)
    {
        lock (_gate)
        {
            // O verificare deja in curs este reutilizata: nu exista executii paralele.
            if (_inFlight is not null) return _inFlight;

            // Token propriu verificarii: legat de oprirea aplicatiei si de bucla activa; dezactivarea din setari il anuleaza.
            var runCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, _loopCts?.Token ?? CancellationToken.None);
            _runCts = runCts;
            _inFlight = Task.Run(async () =>
            {
                try { await ExecuteAsync(manual, runCts.Token).ConfigureAwait(false); }
                finally { lock (_gate) { _inFlight = null; if (ReferenceEquals(_runCts, runCts)) _runCts = null; } runCts.Dispose(); }
            });
            return _inFlight;
        }
    }

    private async Task ExecuteAsync(bool manual, CancellationToken ct)
    {
        _runToken = ct;
        try
        {
            if (manual || !_anyCheckDone)
                _log.Info(manual ? "Verificare manuală OneDrive începută." : "Prima verificare automată OneDrive începută.");

            var prev = Current;
            // Galben doar cand nu exista inca un rezultat real; altfel pastram ultima stare (fara clipire).
            Publish(_anyCheckDone ? prev with { IsChecking = true } : prev with { IsChecking = true, Status = MonitorStatus.Unknown });

            var result = await EvaluateAsync(manual, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            _anyCheckDone = true;
            LogResult(result);
            Publish(Finish(result));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Inchidere aplicatie: nu se mai publica stari.
        }
        catch (Exception ex)
        {
            _log.Error("Eroare tehnică în verificarea OneDrive.", ex);
            _anyCheckDone = true;
            Publish(Finish(new Evaluation(OneDriveState.Unknown, ProcessState.Unknown, ConfigState.Unknown, TechnicalErrorMessage, true)));
        }
    }

    private async Task<Evaluation> EvaluateAsync(bool manual, CancellationToken ct)
    {
        var proc = _process.Check();
        LogProcessDetail(proc);

        if (proc.Evidence == ProcessEvidence.Inconclusive)
        {
            // Dovezi insuficiente: nu se porneste nimic (OneDrive ar putea rula deja) si nu se raporteaza "oprit".
            return new Evaluation(OneDriveState.Unknown, ProcessState.Unknown, ConfigState.Unknown, ProcessInconclusiveMessage, false);
        }

        if (proc.Evidence == ProcessEvidence.NotRunning)
        {
            var found = _locator.Find();
            if (found.TrustedPath is null)
            {
                _lastRunning = false;
                return NoUsableExecutable(found);
            }

            if (_lastRunning != false)
            {
                _log.Warn("OneDrive este instalat, dar nu rulează.");
                Report(MonitorEventKind.DetectedStopped, null);
            }

            _lastRunning = false;

            switch (await TryRecoverAsync(found.TrustedPath, manual, ct).ConfigureAwait(false))
            {
                case Recovery.Failed:
                    return new Evaluation(OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable, StartFailedMessage, true, MonitorIssue.StartFailed);
                case Recovery.Suspended:
                    return new Evaluation(OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable, SuspendedMessage, true, MonitorIssue.StartFailed);
                case Recovery.Inconclusive:
                    return new Evaluation(OneDriveState.Unknown, ProcessState.Unknown, ConfigState.Unknown, ProcessInconclusiveMessage, false);
            }
        }

        _lastRunning = true;
        return _config.Check() switch
        {
            ConfigState.Detected => new Evaluation(OneDriveState.Active, ProcessState.Running, ConfigState.Detected, ActiveMessage, false),
            ConfigState.Missing => new Evaluation(OneDriveState.NeedsSetup, ProcessState.Running, ConfigState.Missing, NeedsSetupMessage, true, MonitorIssue.NeedsSetup),
            _ => new Evaluation(OneDriveState.Unknown, ProcessState.Running, ConfigState.Unknown, UnknownConfigMessage, false),
        };
    }

    private Evaluation NoUsableExecutable(LocatorResult found)
    {
        if (found.Rejected.Count == 0)
            return new Evaluation(OneDriveState.Unavailable, ProcessState.NotRunning, ConfigState.NotApplicable, NotInstalledMessage, true, MonitorIssue.NotInstalled);

        var reasons = string.Join(", ", found.Rejected.Select(r => r.Result).Distinct());
        var key = "rejected:" + reasons;
        if (key != _lastLoggedDetail)
        {
            _lastLoggedDetail = key;
            _log.Warn($"Executabil OneDrive respins la validare ({reasons}); nu se lansează.");
        }

        // Doar imposibilitatea verificarii (ex. eroare Windows) este "necunoscuta"; semnatura lipsa/invalida/straina este problema.
        return found.Rejected.Any(r => r.Result.IsSecurityRejection())
            ? new Evaluation(OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable, ExecutableRejectedMessage, true, MonitorIssue.SecurityRejected)
            : new Evaluation(OneDriveState.Unknown, ProcessState.NotRunning, ConfigState.NotApplicable, ExecutableUnverifiableMessage, false);
    }

    private void LogProcessDetail(ProcessCheckResult proc)
    {
        var key = proc.Detail is null ? null : $"{proc.Evidence}:{proc.Detail}";
        if (key == _lastProcessDetail) return;
        _lastProcessDetail = key;
        if (proc.Detail is not null)
            _log.Warn($"Identificare proces OneDrive ({proc.Evidence}): {proc.Detail}.");
    }

    /// <summary>Evenimentele de detaliu pentru istoric; o eroare a destinatarului nu opreste monitorizarea.</summary>
    private void Report(MonitorEventKind kind, string? detail)
    {
        if (_sink is null) return;
        try { _sink.Report(kind, detail); }
        catch (Exception ex) { _log.Error("Destinatarul evenimentelor monitorizării a eșuat.", ex); }
    }

    private enum Recovery { Started, Failed, Suspended, Inconclusive }

    private async Task<Recovery> TryRecoverAsync(string exe, bool manual, CancellationToken ct)
    {
        var now = _clock.Now;

        // Cooldown dupa un ciclu esuat: sarit doar de verificarea manuala (cerere explicita a utilizatorului).
        if (!manual && now < _cooldownUntil) return Recovery.Suspended;

        while (_launchCycles.Count > 0 && now - _launchCycles.Peek() >= TimeSpan.FromHours(1))
            _launchCycles.Dequeue();

        // Limita pe ora: opreste bucla pornire -> inchidere imediata -> pornire (nu este ocolita manual).
        if (_launchCycles.Count >= _options.MaxLaunchCyclesPerHour) return Recovery.Suspended;

        _launchCycles.Enqueue(now);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            if (attempt == 2) await _clock.Delay(_options.RetryPause, ct).ConfigureAwait(false);

            _log.Info($"Încercarea {attempt} de pornire OneDrive.");
            Report(MonitorEventKind.AutoStartInitiated, $"Încercarea {attempt} din 2");
            Publish(Current with
            {
                Status = MonitorStatus.Unknown,
                State = OneDriveState.Unknown,
                Process = ProcessState.NotRunning,
                Message = $"Se încearcă pornirea OneDrive (încercarea {attempt} din 2).",
                IsChecking = true,
            });

            if (!_launcher.TryStart(exe, out var error))
            {
                _log.Warn($"Încercarea {attempt}: lansarea a eșuat ({error}).");
                continue;
            }

            var appeared = await WaitForProcessAsync(ct).ConfigureAwait(false);
            if (appeared == ProcessEvidence.Running)
            {
                _log.Info($"Încercarea {attempt}: OneDrive a pornit (proces confirmat).");
                Report(MonitorEventKind.AutoStartSucceeded, $"Încercarea {attempt} din 2");
                _cooldownUntil = DateTimeOffset.MinValue;
                return Recovery.Started;
            }

            if (appeared == ProcessEvidence.Inconclusive)
            {
                // Nu se mai lanseaza a doua instanta daca nu se poate exclude ca prima ruleaza.
                _log.Warn($"Încercarea {attempt}: nu s-a putut confirma sau infirma procesul; nu se mai încearcă pornirea.");
                return Recovery.Inconclusive;
            }

            _log.Warn($"Încercarea {attempt}: procesul OneDrive nu a apărut în {_options.LaunchConfirmTimeout.TotalSeconds:0} s.");
        }

        _cooldownUntil = _clock.Now + _options.FailureCooldown;
        _log.Error("Pornirea OneDrive a eșuat după două încercări; pornirea automată este suspendată temporar.");
        Report(MonitorEventKind.AutoStartFailed, "Două încercări eșuate");
        return Recovery.Failed;
    }

    private async Task<ProcessEvidence> WaitForProcessAsync(CancellationToken ct)
    {
        var polls = Math.Max(1, (int)(_options.LaunchConfirmTimeout / _options.PollInterval));
        for (var i = 0; i < polls; i++)
        {
            if (_process.Check().Evidence == ProcessEvidence.Running) return ProcessEvidence.Running;
            await _clock.Delay(_options.PollInterval, ct).ConfigureAwait(false);
        }

        return _process.Check().Evidence; // verdictul final: Running / NotRunning / Inconclusive
    }

    private sealed record Evaluation(OneDriveState State, ProcessState Process, ConfigState Config, string Message, bool IsProblem, MonitorIssue Issue = MonitorIssue.None);

    private MonitorSnapshot Finish(Evaluation e)
    {
        var now = _clock.Now;
        var prev = Current;
        var status = e.State switch
        {
            OneDriveState.Active => MonitorStatus.Healthy,
            OneDriveState.NeedsSetup or OneDriveState.Unavailable or OneDriveState.Problem => MonitorStatus.Problem,
            _ => MonitorStatus.Unknown,
        };
        var isProblem = e.IsProblem && e.State != OneDriveState.Unknown;

        return new MonitorSnapshot(status, e.Message, now, e.State, e.Process, e.Config,
            isProblem ? e.Message : prev.LastProblem,
            isProblem ? now : prev.LastProblemAt,
            IsChecking: false, Issue: e.Issue);
    }

    // Jurnalizeaza doar schimbarile de stare, nu fiecare interval.
    private void LogResult(Evaluation e)
    {
        var key = $"{e.State}|{e.Process}|{e.Config}";
        if (key == _lastLoggedKey) return;

        var text = $"Rezultat verificare: {MonitorStatusText.Label(e.State)} " +
                   $"(proces: {MonitorStatusText.Label(e.Process)}, configurație: {MonitorStatusText.Label(e.Config)}).";
        if (e.State == OneDriveState.Active && _lastLoggedState is OneDriveState.Problem or OneDriveState.NeedsSetup or OneDriveState.Unavailable)
            _log.Info("Revenire la funcționare normală. " + text);
        else if (e.IsProblem) _log.Warn(text);
        else _log.Info(text);

        if (e.State == OneDriveState.NeedsSetup) _log.Warn("Configurația contului OneDrive lipsește.");

        _lastLoggedKey = key;
        _lastLoggedState = e.State;
    }

    /// <summary>Publica starea verificarii in curs; ignorata daca verificarea a fost anulata (inchidere sau dezactivare).</summary>
    private void Publish(MonitorSnapshot snapshot)
    {
        if (_runToken.IsCancellationRequested) return;
        PublishForced(snapshot);
    }

    private void PublishForced(MonitorSnapshot snapshot)
    {
        Volatile.Write(ref _current, snapshot);
        if (_cts.IsCancellationRequested) return;

        try { Changed?.Invoke(this, EventArgs.Empty); }
        catch (Exception ex) { _log.Error("Un abonat al stării monitorizării a aruncat o excepție.", ex); }
    }
}
