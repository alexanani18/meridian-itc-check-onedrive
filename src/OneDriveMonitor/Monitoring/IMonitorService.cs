namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>UI-ul si tray-ul citesc doar starea expusa aici.</summary>
public interface IMonitorService
{
    MonitorSnapshot Current { get; }

    /// <summary>false daca nu exista monitorizare activa (dezactivata sau placeholder): "Verifică acum" ramane dezactivat.</summary>
    bool IsAvailable { get; }

    /// <summary>Intervalul verificarilor automate; null daca nu exista.</summary>
    TimeSpan? CheckInterval { get; }

    /// <summary>Ridicat cand <see cref="Current"/> se schimba (poate veni de pe alt thread).</summary>
    event EventHandler? Changed;

    /// <summary>Verificare imediata. Daca una este deja in curs, se asteapta aceea (fara executii paralele).</summary>
    Task CheckNowAsync(CancellationToken cancellationToken);
}
