using Meridian.OneDriveMonitor.Config;

namespace Meridian.OneDriveMonitor.Monitoring;

public sealed record MonitorOptions
{
    public bool Enabled { get; init; } = true;

    /// <summary>Asteptare inainte de prima verificare automata.</summary>
    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromMinutes(2);

    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>Cat se asteapta aparitia procesului dupa o lansare.</summary>
    public TimeSpan LaunchConfirmTimeout { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Pauza intre prima si a doua incercare de pornire.</summary>
    public TimeSpan RetryPause { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Dupa un ciclu esuat (2 incercari), nu se mai lanseaza automat atat timp.</summary>
    public TimeSpan FailureCooldown { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Maximum de cicluri de pornire intr-o ora (acopera si cazul "se inchide imediat dupa pornire").</summary>
    public int MaxLaunchCyclesPerHour { get; init; } = 3;

    public static MonitorOptions FromConfig(AppConfig config) => new()
    {
        Enabled = config.MonitoringEnabled,
        InitialDelay = TimeSpan.FromSeconds(config.InitialCheckDelaySeconds),
        Interval = TimeSpan.FromMinutes(config.CheckIntervalMinutes),
    };
}
