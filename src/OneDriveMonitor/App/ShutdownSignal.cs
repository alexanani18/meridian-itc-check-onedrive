using System.Security.Principal;

namespace Meridian.OneDriveMonitor.App;

/// <summary>
/// Semnal de inchidere controlata (folosit de installer la actualizare/dezinstalare): eveniment numit per utilizator si sesiune,
/// creat doar de instanta care ruleaza. Nu exista alt canal de comanda: semnalul doar opreste aplicatia, fara confirmare.
/// </summary>
public sealed class ShutdownSignal : IDisposable
{
    private readonly EventWaitHandle _event;
    private RegisteredWaitHandle? _wait;

    public ShutdownSignal(string name, Action onSignal)
    {
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, name);
        _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) => onSignal(), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    public static string DefaultName() =>
        $@"Local\Meridian.OneDriveMonitor.Shutdown.{WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName}";

    /// <returns>true daca o instanta asculta semnalul si a fost notificata.</returns>
    public static bool Request(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out var existing)) return false;
        using (existing) existing.Set();
        return true;
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref _wait, null)?.Unregister(null);
        _event.Dispose();
    }
}
