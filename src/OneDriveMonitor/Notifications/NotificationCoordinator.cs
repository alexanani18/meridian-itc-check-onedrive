using System.Threading.Channels;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Notifications;

/// <summary>
/// Leaga motorul si conectivitatea de politica anti-spam, de Toast si de istoric. Doar problemele CONFIRMATE
/// declanseaza notificari; starea necunoscuta, verificarile in curs si monitorizarea dezactivata sunt ignorate.
/// Nicio eroare de notificare sau de istoric nu se propaga catre apelant.
/// </summary>
public sealed class NotificationCoordinator
{
    private readonly NotificationPolicy _policy;
    private readonly IToastService _toast;
    private readonly HistoryRecorder _history;
    private readonly Func<AppConfig> _config;
    private readonly ILog _log;
    private readonly object _lock = new();

    public NotificationCoordinator(NotificationPolicy policy, IToastService toast, HistoryRecorder history,
        Func<AppConfig> config, ILog log)
    {
        _policy = policy;
        _toast = toast;
        _history = history;
        _config = config;
        _log = log;
    }

    public void OnSnapshot(MonitorSnapshot s)
    {
        // Doar rezultate definitive: nu verificari in curs, nu inainte de prima verificare, nu necunoscut, nu dezactivat.
        if (s.IsChecking || s.LastCheck is null || s.State is OneDriveState.Unknown or OneDriveState.Disabled) return;

        var active = IssueKeys.For(s.Issue);
        lock (_lock)
        {
            foreach (var key in IssueKeys.MonitorIssues)
                Handle(key, present: key == active);
        }
    }

    /// <summary>
    /// Prima observatie "online" dupa pornire: o problema de conexiune ramasa activa din sesiunea anterioara este inchisa
    /// fara notificare, ca reaparitia ei ulterioara sa fie tratata ca problema noua (nu ca simpla reamintire).
    /// </summary>
    public void OnConnectivityVerified()
    {
        lock (_lock) Handle(IssueKeys.NoConnection, present: false);
    }

    public void OnConnectivity(ConnectivityChange change)
    {
        switch (change.Transition)
        {
            case ConnectivityTransition.SuspectStarted:
                _log.Info("Prima observație de conexiune indisponibilă; se reconfirmă după ~5 minute.");
                return;
            case ConnectivityTransition.Cleared:
                _log.Info("Conexiunea a revenit înainte de confirmare; fără notificare.");
                return;
            case ConnectivityTransition.Confirmed:
                Safe(() => _history.Record(HistoryEventType.ConnectionLost, "Conexiune indisponibilă",
                    "Nu a fost detectată o conexiune funcțională la internet (confirmat după ~5 minute)."));
                lock (_lock) Handle(IssueKeys.NoConnection, present: true);
                return;
            case ConnectivityTransition.Restored:
                Safe(() => _history.Record(HistoryEventType.ConnectionRestored, "Conexiune restabilită"));
                lock (_lock) Handle(IssueKeys.NoConnection, present: false);
                return;
        }
    }

    private void Handle(string key, bool present)
    {
        IssueDecision decision;
        try
        {
            var cfg = _config();
            decision = _policy.Observe(key, present, cfg.NotificationsEnabled, cfg.RemindersEnabled);
        }
        catch (Exception ex)
        {
            _log.Error("Politica de notificări a eșuat.", ex);
            return;
        }

        switch (decision)
        {
            case IssueDecision.Notify:
            case IssueDecision.Remind:
                ShowToast(key, decision == IssueDecision.Remind);
                break;
            case IssueDecision.Resolved:
                _log.Info($"Problemă rezolvată: {key}.");
                // Pentru conexiune, evenimentul „Conexiune restabilită” acopera deja rezolvarea.
                if (key != IssueKeys.NoConnection)
                    Safe(() => _history.Record(HistoryEventType.IssueResolved, "Problemă rezolvată", IssueKeys.Label(key)));
                break;
        }
    }

    private void ShowToast(string key, bool reminder)
    {
        try
        {
            var request = ToastContents.For(key, reminder);
            if (_toast.Show(request))
                Safe(() => _history.Record(HistoryEventType.NotificationShown, request.Title,
                    reminder ? "Reamintire pentru o problemă nerezolvată." : "Notificare pentru o problemă nouă."));
            else
                _log.Warn($"Notificarea pentru „{key}” nu a putut fi afișată (Windows a refuzat sau serviciul a eșuat).");
        }
        catch (Exception ex)
        {
            _log.Error("Afișarea notificării a eșuat; monitorizarea continuă.", ex);
        }
    }

    private void Safe(Action action)
    {
        try { action(); }
        catch (Exception ex) { _log.Error("Operația auxiliară a eșuat.", ex); }
    }
}

/// <summary>
/// Coada seriala pe un thread din fundal: motorul de monitorizare nu asteapta niciodata dupa Toast sau scrierea
/// istoricului, iar evenimentele sunt procesate in ordine.
/// </summary>
public sealed class BackgroundQueue : IDisposable
{
    private readonly Channel<Action> _channel = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _consumer;
    private readonly ILog _log;

    public BackgroundQueue(ILog log)
    {
        _log = log;
        _consumer = Task.Run(async () =>
        {
            await foreach (var work in _channel.Reader.ReadAllAsync())
            {
                try { work(); }
                catch (Exception ex) { _log.Error("Eroare într-o sarcină de fundal.", ex); }
            }
        });
    }

    public void Enqueue(Action work) => _channel.Writer.TryWrite(work);

    /// <summary>Opreste acceptarea de lucru si asteapta (limitat) ce a ramas.</summary>
    public void Dispose()
    {
        _channel.Writer.TryComplete();
        try { _consumer.Wait(TimeSpan.FromSeconds(2)); }
        catch (AggregateException) { }
    }
}
