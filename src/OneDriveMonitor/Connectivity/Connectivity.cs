using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Connectivity;

public enum ConnectivityResult
{
    Online,
    /// <summary>Toate punctele de test au esuat la nivel de retea (conexiune refuzata, DNS, retea inaccesibila).</summary>
    Offline,
    /// <summary>Timeout, raspuns neasteptat (portal captiv, proxy) sau rezultate mixte: nu dovedeste nimic.</summary>
    Inconclusive,
}

public interface IConnectivityProbe
{
    Task<ConnectivityResult> CheckAsync(CancellationToken cancellationToken);
}

public enum ConnectionState
{
    Unknown,
    Online,
    /// <summary>Prima observatie fara conexiune; inca nu se notifica.</summary>
    Suspect,
    /// <summary>Lipsa conexiunii a persistat cel putin perioada de confirmare.</summary>
    Offline,
}

public enum ConnectivityTransition { None, SuspectStarted, Cleared, Confirmed, Restored }

/// <summary>
/// Masina de stari pura: o singura observatie "fara conexiune" nu este o alarma. Doar a doua observatie,
/// la cel putin <see cref="ConfirmAfter"/> dupa prima, confirma. Rezultatele neconcludente nu schimba nimic.
/// </summary>
public sealed class ConnectivityTracker
{
    public static readonly TimeSpan DefaultConfirmAfter = TimeSpan.FromMinutes(5);

    // Verificarile periodice nu sunt exact la 5:00; o toleranta mica evita amanarea confirmarii cu inca un ciclu.
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(15);

    private DateTimeOffset _suspectSince;

    public ConnectivityTracker(TimeSpan? confirmAfter = null) => ConfirmAfter = confirmAfter ?? DefaultConfirmAfter;

    public TimeSpan ConfirmAfter { get; }

    public ConnectionState State { get; private set; } = ConnectionState.Unknown;

    public ConnectivityTransition Observe(ConnectivityResult result, DateTimeOffset now)
    {
        switch (result)
        {
            case ConnectivityResult.Online:
                var before = State;
                State = ConnectionState.Online;
                return before switch
                {
                    ConnectionState.Suspect => ConnectivityTransition.Cleared,
                    ConnectionState.Offline => ConnectivityTransition.Restored,
                    _ => ConnectivityTransition.None,
                };

            case ConnectivityResult.Offline:
                switch (State)
                {
                    case ConnectionState.Unknown or ConnectionState.Online:
                        State = ConnectionState.Suspect;
                        _suspectSince = now;
                        return ConnectivityTransition.SuspectStarted;
                    case ConnectionState.Suspect when now - _suspectSince >= ConfirmAfter - Tolerance:
                        State = ConnectionState.Offline;
                        return ConnectivityTransition.Confirmed;
                    default:
                        return ConnectivityTransition.None;
                }

            default:
                return ConnectivityTransition.None;
        }
    }
}

public sealed record ConnectivityChange(ConnectivityTransition Transition, ConnectionState State);

/// <summary>
/// Verificare periodica a conectivitatii (la ~5 minute, doar cat timp monitorizarea este activa), neblocanta,
/// cu timeout. Nu opreste si nu reseteaza OneDrive si nu afirma ca sincronizarea a esuat.
/// </summary>
public sealed class ConnectivityMonitor : Meridian.OneDriveMonitor.Settings.IConnectivityControl, IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMinutes(5);

    private readonly IConnectivityProbe _probe;
    private readonly IDelayProvider _clock;
    private readonly ILog _log;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _probeTimeout;
    private readonly ConnectivityTracker _tracker;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private bool _disposed;
    private string? _lastInconclusiveLog;

    public ConnectivityMonitor(IConnectivityProbe probe, IDelayProvider clock, ILog log,
        TimeSpan? initialDelay = null, TimeSpan? interval = null, TimeSpan? probeTimeout = null, ConnectivityTracker? tracker = null)
    {
        _probe = probe;
        _clock = clock;
        _log = log;
        _initialDelay = initialDelay ?? TimeSpan.FromMinutes(2);
        _interval = interval ?? DefaultInterval;
        _probeTimeout = probeTimeout ?? TimeSpan.FromSeconds(20);
        _tracker = tracker ?? new ConnectivityTracker(_interval);
    }

    public ConnectionState State => _tracker.State;

    /// <summary>Ridicata de pe un thread din fundal la fiecare tranzitie relevanta.</summary>
    public event EventHandler<ConnectivityChange>? Changed;

    /// <summary>
    /// Ridicata o singura data, la prima observatie "online" dupa pornire (starea initiala era necunoscuta). Permite inchiderea
    /// unei probleme de conexiune ramase active in starea persistata a notificarilor (aplicatia a fost repornita dupa restabilire).
    /// </summary>
    public event EventHandler? FirstOnline;

    public void Start()
    {
        lock (_gate)
        {
            if (_disposed || _loop is not null) return;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _loop = Task.Run(() => LoopAsync(ct));
        }
    }

    /// <summary>Opreste verificarile (monitorizare dezactivata). Starea curenta se pastreaza pentru o eventuala reluare.</summary>
    public void Stop()
    {
        CancellationTokenSource? cts;
        lock (_gate)
        {
            cts = _cts;
            _cts = null;
            _loop = null;
        }

        cts?.Cancel();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop();
    }

    /// <summary>O singura verificare (folosita de bucla si de teste).</summary>
    public async Task CheckOnceAsync(CancellationToken ct)
    {
        ConnectivityResult result;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(_probeTimeout);
            try { result = await _probe.CheckAsync(timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { result = ConnectivityResult.Inconclusive; }
            catch (Exception ex)
            {
                _log.Warn($"Verificarea conectivității a eșuat tehnic [{ex.GetType().Name}].");
                result = ConnectivityResult.Inconclusive;
            }
        }

        ct.ThrowIfCancellationRequested();

        if (result == ConnectivityResult.Inconclusive)
        {
            if (_lastInconclusiveLog is null)
                _log.Info("Verificare conectivitate neconcludentă (nu se consideră lipsă de internet).");
            _lastInconclusiveLog = "x";
        }
        else _lastInconclusiveLog = null;

        var wasUnknown = _tracker.State == ConnectionState.Unknown;
        var transition = _tracker.Observe(result, _clock.Now);
        if (wasUnknown && result == ConnectivityResult.Online)
        {
            try { FirstOnline?.Invoke(this, EventArgs.Empty); }
            catch (Exception ex) { _log.Error("Un abonat al conectivității a aruncat o excepție.", ex); }
        }

        if (transition == ConnectivityTransition.None) return;

        _log.Info($"Conectivitate: {transition} (stare: {_tracker.State}).");
        try { Changed?.Invoke(this, new ConnectivityChange(transition, _tracker.State)); }
        catch (Exception ex) { _log.Error("Un abonat al conectivității a aruncat o excepție.", ex); }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        try
        {
            await _clock.Delay(_initialDelay, ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                await CheckOnceAsync(ct).ConfigureAwait(false);
                await _clock.Delay(_interval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* oprire ceruta */ }
        catch (Exception ex) { _log.Error("Bucla de conectivitate s-a oprit neașteptat.", ex); }
    }
}
