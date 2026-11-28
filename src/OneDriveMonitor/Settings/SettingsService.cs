using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Settings;

/// <summary>Aplica activarea si intervalul fara restart (implementat de motorul de monitorizare).</summary>
public interface IMonitorControl
{
    void Reconfigure(bool enabled, TimeSpan interval);
}

/// <summary>Controlul pornirii/opririi verificarilor de conectivitate (implementat de <see cref="ConnectivityMonitor"/>).</summary>
public interface IConnectivityControl
{
    void Start();
    void Stop();
}

/// <param name="StartWithWindows">Starea dorita a pornirii automate; null = nemodificata.</param>
/// <param name="CopyToStableLocation">Daca activarea pornirii automate copiaza executabilul in locatia stabila (acord dat de utilizator).</param>
public sealed record SettingsChange(
    bool MonitoringEnabled,
    int IntervalMinutes,
    bool NotificationsEnabled,
    bool RemindersEnabled,
    bool? StartWithWindows = null,
    bool CopyToStableLocation = false);

public sealed record SettingsResult(bool Success, string? Error = null, string? Info = null);

/// <summary>
/// Valideaza, salveaza (atomic, prin <see cref="ConfigService"/>) si apoi aplica imediat setarile. Daca salvarea esueaza
/// nu se aplica nimic, iar valorile anterioare raman active. Pornirea automata se schimba intai in Task Scheduler si
/// se salveaza in configuratie doar dupa confirmare. Nu atinge registry-ul OneDrive si nu opreste procesul OneDrive.
/// </summary>
public sealed class SettingsService
{
    private readonly ConfigService _config;
    private readonly IMonitorControl _monitor;
    private readonly IConnectivityControl? _connectivity;
    private readonly HistoryRecorder? _history;
    private readonly ILog _log;
    private readonly IStartupService? _startup;
    private readonly object _lock = new();

    public SettingsService(ConfigService config, IMonitorControl monitor, IConnectivityControl? connectivity,
        HistoryRecorder? history, ILog log, IStartupService? startup = null)
    {
        _config = config;
        _monitor = monitor;
        _connectivity = connectivity;
        _history = history;
        _log = log;
        _startup = startup;
    }

    public AppConfig Current => _config.Current;

    public IStartupService? Startup => _startup;

    public SettingsResult Apply(SettingsChange change)
    {
        lock (_lock)
        {
            var current = _config.Current;

            // Din interfata nu se accepta intervale in afara listei (minimum 5 minute); o valoare deja prezenta
            // in fisier (editata manual) poate fi pastrata ca atare.
            if (!AppConfig.IntervalChoices.Contains(change.IntervalMinutes) && change.IntervalMinutes != current.CheckIntervalMinutes)
                return new SettingsResult(false, "Intervalul ales nu este permis (minimum 5 minute).");

            var next = current.Clone();
            next.MonitoringEnabled = change.MonitoringEnabled;
            next.CheckIntervalMinutes = change.IntervalMinutes;
            next.NotificationsEnabled = change.NotificationsEnabled;
            next.RemindersEnabled = change.RemindersEnabled;
            if (next.Normalize().Count > 0)
                return new SettingsResult(false, "Setările conțin valori invalide.");

            // 1) Pornirea automata: Task Scheduler intai; configuratia se salveaza doar dupa confirmarea rezultatului.
            string? info = null;
            var startupChanged = false;
            if (change.StartWithWindows is { } wantStartup && _startup is not null)
            {
                var outcome = ApplyStartup(wantStartup, change, next);
                if (!outcome.Success) return outcome;
                info = outcome.Info;
                next.StartWithWindows = wantStartup;
                startupChanged = current.StartWithWindows != wantStartup;
            }

            // 2) Salvare atomica a configuratiei.
            try
            {
                _config.Save(next);  // la eroare, Current ramane neschimbat
            }
            catch (Exception ex)
            {
                _log.Error("Setările nu au putut fi salvate; se păstrează valorile anterioare.", ex);
                var rolledBack = startupChanged && change.StartWithWindows == true && _startup?.Disable().Success == true;
                if (rolledBack) _log.Info("Pornirea automată activată în acest pas a fost anulată (setările nu s-au putut salva).");
                return new SettingsResult(false, "Setările nu au putut fi salvate. Valorile anterioare au fost păstrate.");
            }

            ApplyLive(current, next, startupChanged);

            // 3) Supravegherea periodica urmareste starea monitorizarii.
            if (_startup is not null && current.MonitoringEnabled != next.MonitoringEnabled)
            {
                var sync = _startup.SyncSupervision(next.MonitoringEnabled);
                if (!sync.Success)
                {
                    _log.Warn($"Supravegherea automată nu a putut fi actualizată: {sync.Error}");
                    info = (info is null ? "" : info + " ")
                           + "Setările au fost salvate, dar supravegherea automată nu a putut fi actualizată: " + sync.Error;
                }
            }

            return new SettingsResult(true, null, info);
        }
    }

    private SettingsResult ApplyStartup(bool want, SettingsChange change, AppConfig next)
    {
        var status = _startup!.GetStatus();

        if (want)
        {
            // Activare sau reparare (NeedsRepair). Deja valida: nimic de facut.
            if (status.State == StartupState.Enabled) return new SettingsResult(true);

            var result = _startup.Enable(change.CopyToStableLocation, next.MonitoringEnabled);
            if (!result.Success) return new SettingsResult(false, result.Error);

            _history?.Record(HistoryEventType.StartupEnabled,
                status.State == StartupState.NeedsRepair ? "Pornire automată reparată" : "Pornire automată activată",
                "Sarcină Task Scheduler proprie, la autentificare.");
            return new SettingsResult(true, null, result.Info);
        }

        if (status.State is StartupState.NotConfigured or StartupState.Conflict) return new SettingsResult(true);

        var disabled = _startup.Disable();
        if (!disabled.Success) return new SettingsResult(false, disabled.Error);

        _history?.Record(HistoryEventType.StartupDisabled, "Pornire automată dezactivată", "Sarcina proprie a fost eliminată.");
        return new SettingsResult(true);
    }

    private void ApplyLive(AppConfig previous, AppConfig next, bool startupChanged)
    {
        try { _monitor.Reconfigure(next.MonitoringEnabled, TimeSpan.FromMinutes(next.CheckIntervalMinutes)); }
        catch (Exception ex) { _log.Error("Aplicarea setărilor de monitorizare a eșuat.", ex); }

        try
        {
            if (next.MonitoringEnabled) _connectivity?.Start();
            else _connectivity?.Stop();
        }
        catch (Exception ex) { _log.Error("Aplicarea setărilor de conectivitate a eșuat.", ex); }

        if (previous.MonitoringEnabled != next.MonitoringEnabled)
        {
            _history?.Record(
                next.MonitoringEnabled ? HistoryEventType.MonitoringEnabled : HistoryEventType.MonitoringDisabled,
                next.MonitoringEnabled ? "Monitorizare activată" : "Monitorizare dezactivată",
                "Modificat din Setări.");
        }

        if (previous.CheckIntervalMinutes != next.CheckIntervalMinutes)
            _log.Info($"Interval de verificare modificat la {next.CheckIntervalMinutes} minute.");
        if (previous.NotificationsEnabled != next.NotificationsEnabled)
            _log.Info($"Notificările Windows au fost {(next.NotificationsEnabled ? "activate" : "dezactivate")}.");
        if (previous.RemindersEnabled != next.RemindersEnabled)
            _log.Info($"Reamintirile au fost {(next.RemindersEnabled ? "activate" : "dezactivate")}.");
        if (startupChanged)
            _log.Info($"Pornirea automată cu Windows a fost {(next.StartWithWindows ? "activată" : "dezactivată")}.");
    }
}
