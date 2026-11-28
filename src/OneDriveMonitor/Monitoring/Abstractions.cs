namespace Meridian.OneDriveMonitor.Monitoring;

/// <param name="TrustedPath">Primul executabil care a trecut validarea completa; null daca nu exista.</param>
/// <param name="Rejected">Candidati existenti dar respinsi (cu motiv). Absenti: cai inexistente sau care nu sunt OneDrive.exe.</param>
public sealed record LocatorResult(string? TrustedPath, IReadOnlyList<(string Path, ExecutableValidation Result)> Rejected)
{
    public static LocatorResult None { get; } = new(null, Array.Empty<(string, ExecutableValidation)>());
}

/// <summary>Localizeaza si valideaza executabilul OneDrive.</summary>
public interface IOneDriveLocator
{
    LocatorResult Find();
}

public enum ProcessEvidence
{
    /// <summary>Exista un proces OneDrive verificat ca apartinand utilizatorului curent.</summary>
    Running,
    /// <summary>Dovedit ca nu exista un astfel de proces.</summary>
    NotRunning,
    /// <summary>Dovezi insuficiente (acces restrictionat, semnatura neverificabila etc.).</summary>
    Inconclusive,
}

public sealed record ProcessCheckResult(ProcessEvidence Evidence, string? Detail = null);

/// <summary>Verifica daca OneDrive ruleaza in contextul utilizatorului curent.</summary>
public interface IOneDriveProcessProbe
{
    ProcessCheckResult Check();
}

/// <summary>Porneste executabilul in contextul utilizatorului curent, dupa revalidare.</summary>
public interface IOneDriveLauncher
{
    /// <summary>true daca lansarea a fost cerută fara eroare (nu confirma ca procesul ruleaza).</summary>
    bool TryStart(string executablePath, out string? error);
}

/// <summary>Cauta indicii locale ca OneDrive are un cont configurat, fara a citi identitati.</summary>
public interface IOneDriveConfigProbe
{
    ConfigState Check();
}

public enum MonitorEventKind { DetectedStopped, AutoStartInitiated, AutoStartSucceeded, AutoStartFailed }

/// <summary>Primeste evenimentele de detaliu ale motorului (pentru istoric). Nu trebuie sa arunce; erorile sunt ignorate de motor.</summary>
public interface IMonitorEventSink
{
    void Report(MonitorEventKind kind, string? detail);
}

/// <summary>Timp si pauze, inlocuibile in teste.</summary>
public interface IDelayProvider
{
    DateTimeOffset Now { get; }
    Task Delay(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class SystemDelayProvider : IDelayProvider
{
    public DateTimeOffset Now => DateTimeOffset.Now;

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, cancellationToken);
}
