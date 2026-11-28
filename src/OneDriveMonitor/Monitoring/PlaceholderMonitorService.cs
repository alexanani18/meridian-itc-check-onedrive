namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Nu verifica nimic (folosit doar in teste/UI fara motor real). Starea este mereu "necunoscuta"
/// (sau "dezactivata") si nu raporteaza niciodata verde sau o ultima verificare.
/// </summary>
public sealed class PlaceholderMonitorService : IMonitorService
{
    public const string NotImplementedMessage = "Monitorizarea OneDrive nu este implementată.";
    public const string DisabledMessage = "Monitorizarea este dezactivată în configurație.";

    public PlaceholderMonitorService(bool monitoringEnabled)
    {
        Current = monitoringEnabled
            ? new MonitorSnapshot(MonitorStatus.Unknown, NotImplementedMessage, null)
            : new MonitorSnapshot(MonitorStatus.Disabled, DisabledMessage, null, OneDriveState.Disabled,
                ProcessState.NotApplicable, ConfigState.NotApplicable);
    }

    public MonitorSnapshot Current { get; }

    public bool IsAvailable => false;

    public TimeSpan? CheckInterval => null;

    public event EventHandler? Changed { add { } remove { } }

    public Task CheckNowAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException("Verificarea OneDrive nu este disponibilă fără motorul de monitorizare.");
}
