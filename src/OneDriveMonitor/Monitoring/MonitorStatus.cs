namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>Nivelul vizual (culoarea din tray). Detaliile sunt in <see cref="OneDriveState"/>.</summary>
public enum MonitorStatus
{
    /// <summary>Galben: verificare in curs sau stare necunoscuta.</summary>
    Unknown,
    /// <summary>Verde: OneDrive ruleaza si are o configuratie detectata (nu confirma sincronizarea).</summary>
    Healthy,
    /// <summary>Rosu: OneDrive lipseste, nu porneste sau necesita configurare.</summary>
    Problem,
    /// <summary>Gri: monitorizare dezactivata.</summary>
    Disabled,
}

public enum OneDriveState
{
    Unknown,
    Active,
    NeedsSetup,
    Unavailable,
    Problem,
    Disabled,
}

public enum ProcessState { Unknown, Running, NotRunning, NotApplicable }

public enum ConfigState { Unknown, Detected, Missing, NotApplicable }

/// <summary>Problema confirmata (pentru notificari si istoric); None cand nu exista o problema confirmata.</summary>
public enum MonitorIssue { None, StartFailed, NotInstalled, NeedsSetup, SecurityRejected }

public sealed record MonitorSnapshot(
    MonitorStatus Status,
    string Message,
    DateTimeOffset? LastCheck,
    OneDriveState State = OneDriveState.Unknown,
    ProcessState Process = ProcessState.Unknown,
    ConfigState Config = ConfigState.Unknown,
    string? LastProblem = null,
    DateTimeOffset? LastProblemAt = null,
    bool IsChecking = false,
    MonitorIssue Issue = MonitorIssue.None);

public static class MonitorStatusText
{
    public static string Label(MonitorStatus status) => status switch
    {
        MonitorStatus.Healthy => "Funcționare normală",
        MonitorStatus.Problem => "Problemă detectată",
        MonitorStatus.Disabled => "Monitorizare dezactivată",
        _ => "Necunoscută",
    };

    public static string Label(OneDriveState state) => state switch
    {
        OneDriveState.Active => "Activ",
        OneDriveState.NeedsSetup => "Necesită configurare",
        OneDriveState.Unavailable => "OneDrive indisponibil",
        OneDriveState.Problem => "Problemă",
        OneDriveState.Disabled => "Monitorizare dezactivată",
        _ => "Necunoscută",
    };

    public static string Label(ProcessState state) => state switch
    {
        ProcessState.Running => "Pornit",
        ProcessState.NotRunning => "Oprit",
        ProcessState.NotApplicable => "—",
        _ => "Necunoscut",
    };

    public static string Label(ConfigState state) => state switch
    {
        ConfigState.Detected => "Detectată",
        ConfigState.Missing => "Lipsește",
        ConfigState.NotApplicable => "—",
        _ => "Necunoscută",
    };
}
