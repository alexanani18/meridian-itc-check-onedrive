using System.Security.Principal;
using Meridian.OneDriveMonitor.Migration;

namespace Meridian.OneDriveMonitor.App;

/// <summary>
/// Instanta unica per utilizator si sesiune Windows, prin mutex numit.
/// Numele contine SID-ul utilizatorului, deci utilizatori diferiti nu se blocheaza intre ei.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private Mutex? _mutex;

    private SingleInstanceGuard(Mutex mutex) => _mutex = mutex;

    public static string DefaultName() => $@"Local\Meridian.OneDriveMonitor.{CurrentSid()}";

    /// <summary>Numele mutex-ului aplicatiei anterioare (doar pentru detectare in timpul migrarii).</summary>
    internal static string LegacyName() => LegacyIdentity.MutexPrefix + CurrentSid();

    private static string CurrentSid() => WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;

    /// <returns>true daca aceasta este prima instanta (guard-ul trebuie eliberat la iesire).</returns>
    public static bool TryAcquire(string name, out SingleInstanceGuard? guard)
    {
        var mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        if (!createdNew)
        {
            mutex.Dispose();
            guard = null;
            return false;
        }

        guard = new SingleInstanceGuard(mutex);
        return true;
    }

    /// <summary>
    /// true daca un mutex cu acest nume exista deja (o instanta a versiunii anterioare ruleaza). Doar se deschide si se
    /// inchide handle-ul: mutex-ul strain nu este achizitionat, modificat si niciun proces nu este oprit.
    /// </summary>
    public static bool IsHeldElsewhere(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var existing)) return false;
            existing.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;   // exista, dar nu poate fi deschis: se considera activ (mai sigur decat doua motoare)
        }
    }

    public void Dispose()
    {
        var mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex is null) return;

        try { mutex.ReleaseMutex(); }
        catch (ApplicationException) { /* eliberat de pe alt thread; inchiderea handle-ului il elibereaza oricum */ }
        mutex.Dispose();
    }
}
