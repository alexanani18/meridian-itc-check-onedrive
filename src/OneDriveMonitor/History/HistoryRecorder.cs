using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.History;

/// <summary>
/// Transforma tranzitiile de stare (nu fiecare verificare) in evenimente de istoric. O eroare de scriere
/// nu se propaga niciodata catre monitorizare. Nu inregistreaza date personale.
/// </summary>
public sealed class HistoryRecorder : IMonitorEventSink
{
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(60);

    private readonly IHistoryStore _store;
    private readonly ILog _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();

    private string? _lastSnapshotKey;
    private (string Key, DateTimeOffset At)? _last;
    private bool _writeFailureLogged;

    public HistoryRecorder(IHistoryStore store, ILog log, Func<DateTimeOffset>? now = null)
    {
        _store = store;
        _log = log;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public void Record(HistoryEventType type, string title, string? details = null, HistorySeverity? severity = null)
    {
        try
        {
            var evt = new HistoryEvent(_now(), severity ?? DefaultSeverity(type), type, title, details);
            var key = $"{type}|{title}|{details}";

            lock (_lock)
            {
                // Plasa de siguranta: acelasi eveniment identic, repetat imediat, nu se scrie de doua ori.
                if (_last is { } last && last.Key == key && evt.Timestamp - last.At < DuplicateWindow) return;
                _store.Append(evt);
                _last = (key, evt.Timestamp);
                _writeFailureLogged = false;
            }
        }
        catch (Exception ex)
        {
            if (_writeFailureLogged) return; // evitam spam in jurnal daca discul este indisponibil
            _writeFailureLogged = true;
            _log.Error("Evenimentul nu a putut fi scris în istoric.", ex);
        }
    }

    public void Report(MonitorEventKind kind, string? detail)
    {
        switch (kind)
        {
            case MonitorEventKind.DetectedStopped:
                Record(HistoryEventType.OneDriveStopped, "OneDrive detectat ca oprit", "Procesul OneDrive nu rulează.");
                break;
            case MonitorEventKind.AutoStartInitiated:
                Record(HistoryEventType.AutoStartInitiated, "Pornire automată inițiată", detail);
                break;
            case MonitorEventKind.AutoStartSucceeded:
                Record(HistoryEventType.AutoStartSucceeded, "Pornire automată reușită", detail);
                break;
            case MonitorEventKind.AutoStartFailed:
                Record(HistoryEventType.AutoStartFailed, "Pornire automată eșuată", detail);
                break;
        }
    }

    /// <summary>Apelat la fiecare schimbare a starii motorului; scrie doar cand starea confirmata se schimba.</summary>
    public void OnSnapshot(MonitorSnapshot s)
    {
        // Stari intermediare / inainte de prima verificare / dezactivat nu sunt evenimente de stare.
        if (s.IsChecking || s.LastCheck is null || s.State == OneDriveState.Disabled) return;

        var key = $"{s.State}|{s.Issue}|{(s.State == OneDriveState.Unknown ? s.Message : "")}";
        lock (_lock)
        {
            if (key == _lastSnapshotKey) return;
            _lastSnapshotKey = key;
        }

        switch (s.State)
        {
            case OneDriveState.Active:
                Record(HistoryEventType.OneDriveActive, "OneDrive activ", "Proces verificat, configurație detectată; sincronizarea nu este verificată.");
                break;
            case OneDriveState.NeedsSetup:
                Record(HistoryEventType.ConfigMissing, "Configurație OneDrive lipsă", s.Message);
                break;
            case OneDriveState.Unavailable:
                Record(HistoryEventType.OneDriveUnavailable, "OneDrive indisponibil", s.Message);
                break;
            case OneDriveState.Problem when s.Issue == MonitorIssue.SecurityRejected:
                Record(HistoryEventType.SecurityIssue, "Problemă de securitate OneDrive", s.Message);
                break;
            case OneDriveState.Problem:
                break; // pornirea esuata este deja inregistrata prin Report(AutoStartFailed)
            default:
                Record(HistoryEventType.StateUnknown, "Stare necunoscută", s.Message);
                break;
        }
    }

    public void RunRetention(int retentionDays)
    {
        try
        {
            var removed = _store.Purge(_now().AddDays(-retentionDays));
            if (removed > 0) _log.Info($"Istoric: {removed} intrări expirate sau ilizibile eliminate.");
        }
        catch (Exception ex) { _log.Error("Curățarea istoricului a eșuat.", ex); }
    }

    private static HistorySeverity DefaultSeverity(HistoryEventType type) => type switch
    {
        HistoryEventType.AutoStartFailed or HistoryEventType.OneDriveUnavailable or HistoryEventType.SecurityIssue
            or HistoryEventType.ConnectionLost => HistorySeverity.Problem,
        HistoryEventType.OneDriveStopped or HistoryEventType.ConfigMissing or HistoryEventType.StateUnknown
            or HistoryEventType.MonitoringDisabled => HistorySeverity.Warning,
        _ => HistorySeverity.Info,
    };
}
