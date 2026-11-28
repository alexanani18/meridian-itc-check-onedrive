namespace Meridian.OneDriveMonitor.History;

public enum HistorySeverity { Info, Warning, Problem }

public enum HistoryEventType
{
    MonitorStarted,
    MonitorStopped,
    OneDriveActive,
    OneDriveStopped,
    AutoStartInitiated,
    AutoStartSucceeded,
    AutoStartFailed,
    ConfigMissing,
    OneDriveUnavailable,
    SecurityIssue,
    StateUnknown,
    ConnectionLost,
    ConnectionRestored,
    NotificationShown,
    IssueResolved,
    MonitoringEnabled,
    MonitoringDisabled,
    StartupEnabled,
    StartupDisabled,
    StartupProblem,
}

/// <summary>Un eveniment din istoric. Nu contine date personale sau identitati de cont.</summary>
public sealed record HistoryEvent(
    DateTimeOffset Timestamp,
    HistorySeverity Severity,
    HistoryEventType Type,
    string Title,
    string? Details = null);

public static class HistoryText
{
    public static string Label(HistorySeverity s) => s switch
    {
        HistorySeverity.Warning => "Atenție",
        HistorySeverity.Problem => "Problemă",
        _ => "Informare",
    };
}
