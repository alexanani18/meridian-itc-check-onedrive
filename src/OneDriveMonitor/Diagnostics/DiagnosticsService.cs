using System.Text;
using System.Text.RegularExpressions;
using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Diagnostics;

/// <summary>Starea notificarilor Windows pentru aplicatie (independent de preferinta din Setari).</summary>
public enum WindowsNotificationState { Enabled, Blocked, Unknown }

/// <param name="Value">Valoarea afisata in fereastra.</param>
/// <param name="CopyValue">Valoarea din rezumatul copiat pentru suport tehnic (caile sunt anonimizate).</param>
public sealed record DiagnosticRow(string Label, string Value, string CopyValue);

public sealed record DiagnosticReport(DateTimeOffset GeneratedAt, IReadOnlyList<DiagnosticRow> Rows)
{
    public string? this[string label] => Rows.FirstOrDefault(r => r.Label == label)?.Value;

    /// <summary>Rezumat text pentru suport tehnic: fara date de cont, fara tokenuri, cu caile anonimizate.</summary>
    public string ToSupportText()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Diagnostic {AppInfo.Name} – {GeneratedAt.LocalDateTime:dd.MM.yyyy HH:mm:ss}");
        sb.AppendLine(new string('-', 48));
        var width = Rows.Max(r => r.Label.Length);
        foreach (var row in Rows) sb.AppendLine($"{row.Label.PadRight(width)} : {row.CopyValue}");
        return sb.ToString();
    }
}

/// <summary>
/// Construieste starea reala a aplicatiei din surse existente (motor, configuratie, Task Scheduler, Windows). Nu contine
/// identitati Microsoft, parole, tokenuri, e-mailuri sau informatii despre continutul OneDrive. Nu modifica nimic.
/// </summary>
public sealed class DiagnosticsService
{
    public const string SyncValue = "Neverificată";

    public const string LabelApp = "Aplicație";
    public const string LabelVersion = "Versiune";
    public const string LabelMonitoring = "Monitorizare";
    public const string LabelOneDrive = "OneDrive";
    public const string LabelOneDriveConfig = "Configurare OneDrive";
    public const string LabelSync = "Sincronizare";
    public const string LabelLastCheck = "Ultima verificare";
    public const string LabelStartup = "Pornire cu Windows";
    public const string LabelSupervision = "Supraveghere automată";
    public const string LabelNotifications = "Notificări";
    public const string LabelAppLocation = "Locație aplicație";
    public const string LabelLogsLocation = "Locație jurnale";

    private readonly IMonitorService _monitor;
    private readonly Func<AppConfig> _config;
    private readonly Func<StartupStatus> _startup;
    private readonly Func<WindowsNotificationState> _notifications;
    private readonly Func<string> _executablePath;
    private readonly string _logsDirectory;
    private readonly string _userProfile;

    public DiagnosticsService(IMonitorService monitor, Func<AppConfig> config, Func<StartupStatus> startup,
        Func<WindowsNotificationState> notifications, Func<string> executablePath, string logsDirectory,
        string? userProfile = null)
    {
        _monitor = monitor;
        _config = config;
        _startup = startup;
        _notifications = notifications;
        _executablePath = executablePath;
        _logsDirectory = logsDirectory;
        _userProfile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public string LogsDirectory => _logsDirectory;

    public DiagnosticReport Collect()
    {
        var config = _config();
        var snapshot = _monitor.Current;
        var monitoringOn = config.MonitoringEnabled && snapshot.State != OneDriveState.Disabled;

        string startupText, supervisionText;
        try
        {
            var startup = _startup();
            startupText = startup.State switch
            {
                StartupState.Enabled => "Activată",
                StartupState.NotConfigured => "Dezactivată",
                _ => "Problemă",
            };
            supervisionText = startup.State switch
            {
                StartupState.Enabled => startup.SupervisionActive ? "Activă" : "Inactivă",
                StartupState.NotConfigured => "Inactivă",
                _ => "Problemă",
            };
        }
        catch (Exception)
        {
            startupText = supervisionText = "Problemă";
        }

        var exe = _executablePath();
        var rows = new List<(string, string, string?)>
        {
            (LabelApp, AppInfo.Name, null),
            (LabelVersion, AppInfo.Version, null),
            (LabelMonitoring, monitoringOn ? "Activată" : "Dezactivată", null),
            (LabelOneDrive, monitoringOn ? OneDriveText(snapshot) : "Necunoscut (monitorizare dezactivată)", null),
            (LabelOneDriveConfig, monitoringOn ? ConfigText(snapshot.Config) : "Necunoscută", null),
            (LabelSync, SyncValue, null),
            (LabelLastCheck, snapshot.LastCheck is { } t ? t.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss") : "Niciodată", null),
            (LabelStartup, startupText, null),
            (LabelSupervision, supervisionText, null),
            (LabelNotifications, NotificationsText(config), null),
            (LabelAppLocation, exe, Anonymize(exe)),
            (LabelLogsLocation, _logsDirectory, Anonymize(_logsDirectory)),
        };

        return new DiagnosticReport(DateTimeOffset.Now,
            rows.Select(r => new DiagnosticRow(r.Item1, r.Item2, r.Item3 ?? r.Item2)).ToList());
    }

    private static string OneDriveText(MonitorSnapshot s) => s.State switch
    {
        OneDriveState.Active => "Activ",
        OneDriveState.Unknown => "Necunoscut",
        OneDriveState.Disabled => "Necunoscut (monitorizare dezactivată)",
        _ => "Problemă",
    };

    private static string ConfigText(ConfigState state) => state switch
    {
        ConfigState.Detected => "Detectată",
        ConfigState.Missing => "Lipsă",
        _ => "Necunoscută",
    };

    private string NotificationsText(AppConfig config)
    {
        if (!config.NotificationsEnabled) return "Dezactivate";
        try
        {
            return _notifications() == WindowsNotificationState.Blocked ? "Blocate de Windows" : "Activate";
        }
        catch (Exception)
        {
            return "Activate";
        }
    }

    /// <summary>
    /// Inlocuieste profilul utilizatorului cu %USERPROFILE% si orice alt folder de sub „\Users\” cu un substituent,
    /// ca rezumatul sa nu dezvaluie numele utilizatorului.
    /// </summary>
    public string Anonymize(string text) => AnonymizePath(text, _userProfile);

    public static string AnonymizePath(string text, string? userProfile)
    {
        if (string.IsNullOrEmpty(text)) return text;

        if (!string.IsNullOrWhiteSpace(userProfile))
            text = Regex.Replace(text, Regex.Escape(userProfile.TrimEnd('\\', '/')), "%USERPROFILE%", RegexOptions.IgnoreCase);

        return Regex.Replace(text, @"(?<=\\Users\\)[^\\/:*?""<>|\r\n]+", "<utilizator>", RegexOptions.IgnoreCase);
    }
}
