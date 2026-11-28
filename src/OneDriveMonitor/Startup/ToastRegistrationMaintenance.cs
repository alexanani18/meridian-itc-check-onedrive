using Microsoft.Win32;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Migration;

namespace Meridian.OneDriveMonitor.Startup;

/// <param name="AumidKey">Numele cheii din HKCU\Software\Classes\AppUserModelId.</param>
/// <param name="ServerPath">Executabilul din LocalServer32 al activatorului COM (fara argumente); null daca lipseste.</param>
public sealed record ToastRegistration(string AumidKey, string DisplayName, string? ActivatorClsid, string? ServerPath);

public interface IToastRegistry
{
    IReadOnlyList<ToastRegistration> Enumerate();
    void Remove(ToastRegistration registration);
}

/// <summary>
/// Inregistrarile Toast sunt per executabil (calea determina AUMID-ul). Cand aplicatia se muta in locatia stabila,
/// inregistrarea veche ramane orfana. Aici se elimina DOAR inregistrarile proprii, orfane: numele afisat este al
/// aplicatiei, serverul COM este un MeridianOneDriveMonitor.exe care NU mai exista si nu este executabilul curent.
/// Nu atinge inregistrarile altor aplicatii sau ale unor executabile existente.
/// </summary>
public sealed class ToastRegistrationMaintenance
{
    /// <summary>Numele afisat pe care biblioteca Toast il deriva din titlul assembly-ului (AssemblyTitle = AppInfo.Name).</summary>
    public const string OwnDisplayName = "Meridian OneDrive Monitor";

    private readonly IToastRegistry _registry;
    private readonly ILog _log;
    private readonly Func<string, bool> _fileExists;

    public ToastRegistrationMaintenance(IToastRegistry registry, ILog log, Func<string, bool>? fileExists = null)
    {
        _registry = registry;
        _log = log;
        _fileExists = fileExists ?? File.Exists;
    }

    public IReadOnlyList<ToastRegistration> FindOrphans(string currentExecutable) =>
        _registry.Enumerate().Where(r => IsOwnOrphan(r, currentExecutable)).ToList();

    /// <returns>Numarul inregistrarilor orfane eliminate.</returns>
    public int CleanOrphans(string currentExecutable)
    {
        var removed = 0;
        foreach (var orphan in FindOrphans(currentExecutable))
        {
            try
            {
                _registry.Remove(orphan);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _log.Warn($"Înregistrarea Toast orfană nu a putut fi eliminată [{ex.GetType().Name}].");
            }
        }

        if (removed > 0) _log.Info($"{removed} înregistrări Toast orfane (executabil mutat sau șters) au fost eliminate.");
        return removed;
    }

    /// <summary>Diagnostic: exista o inregistrare Toast pentru executabilul curent?</summary>
    public bool HasRegistrationFor(string executable) =>
        _registry.Enumerate().Any(r => r.DisplayName == OwnDisplayName
            && r.ServerPath is not null
            && string.Equals(r.ServerPath, executable, StringComparison.OrdinalIgnoreCase));

    /// <summary>Eliminarea TUTUROR inregistrarilor proprii (curatare la dezinstalare); executabilul curent este inclus.</summary>
    public int RemoveAllOwn()
    {
        var removed = 0;
        foreach (var r in _registry.Enumerate().Where(IsOwn).ToList())
        {
            try { _registry.Remove(r); removed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _log.Warn($"Înregistrarea Toast nu a putut fi eliminată [{ex.GetType().Name}].");
            }
        }

        return removed;
    }

    // ---- migrare de la identitatea anterioara ----

    /// <summary>Inregistrarile Toast ale aplicatiei anterioare (nume afisat si executabil legacy), indiferent daca executabilul mai exista.</summary>
    public IReadOnlyList<ToastRegistration> FindLegacy() =>
        _registry.Enumerate().Where(IsLegacy).ToList();

    /// <summary>
    /// Elimina DOAR inregistrarile anterioare orfane (serverul COM nu mai exista), si DOAR dupa ce inregistrarea noua a
    /// executabilului curent este prezenta. Daca vechiul executabil inca exista sau noua inregistrare lipseste, nu se atinge nimic.
    /// </summary>
    /// <returns>Numarul inregistrarilor anterioare eliminate.</returns>
    public int CleanLegacyOrphans(string currentExecutable)
    {
        var legacyOrphans = FindLegacy().Where(r => !_fileExists(r.ServerPath!)).ToList();
        if (legacyOrphans.Count == 0) return 0;

        if (!HasRegistrationFor(currentExecutable))
        {
            _log.Info("Înregistrările Toast anterioare vor fi curățate după crearea înregistrării noi (la prima notificare).");
            return 0;
        }

        var removed = 0;
        foreach (var r in legacyOrphans)
        {
            try { _registry.Remove(r); removed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                _log.Warn($"Înregistrarea Toast anterioară nu a putut fi eliminată [{ex.GetType().Name}].");
            }
        }

        if (removed > 0) _log.Info($"{removed} înregistrări Toast ale versiunii anterioare (orfane) au fost eliminate.");
        return removed;
    }

    private static bool IsLegacy(ToastRegistration r) =>
        LegacyIdentity.ToastDisplayNames.Contains(r.DisplayName)
        && r.ServerPath is not null
        && string.Equals(Path.GetFileName(r.ServerPath), LegacyIdentity.ExecutableName, StringComparison.OrdinalIgnoreCase);

    private static bool IsOwn(ToastRegistration r) =>
        r.DisplayName == OwnDisplayName
        && r.ServerPath is not null
        && string.Equals(Path.GetFileName(r.ServerPath), StableLocation.ExecutableName, StringComparison.OrdinalIgnoreCase);

    private bool IsOwnOrphan(ToastRegistration r, string currentExecutable) =>
        IsOwn(r)
        && !string.Equals(r.ServerPath, currentExecutable, StringComparison.OrdinalIgnoreCase)
        && !_fileExists(r.ServerPath!);
}

/// <summary>Registry real: HKCU\Software\Classes\AppUserModelId, CLSID\{activator}\LocalServer32 si folderul de iconite al bibliotecii.</summary>
public sealed class WindowsToastRegistry : IToastRegistry
{
    private const string AumidRoot = @"Software\Classes\AppUserModelId";

    public IReadOnlyList<ToastRegistration> Enumerate()
    {
        var result = new List<ToastRegistration>();
        using var root = Registry.CurrentUser.OpenSubKey(AumidRoot);
        if (root is null) return result;

        foreach (var name in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(name);
            if (key is null) continue;

            var display = key.GetValue("DisplayName") as string ?? "";
            var clsid = key.GetValue("CustomActivator") as string;
            result.Add(new ToastRegistration(name, display, clsid, clsid is null ? null : ReadServerPath(clsid)));
        }

        return result;
    }

    public void Remove(ToastRegistration registration)
    {
        // Doar chei derivate din inregistrarea proprie (AUMID + activatorul ei COM + iconita ei).
        using (var root = Registry.CurrentUser.OpenSubKey(AumidRoot, writable: true))
            root?.DeleteSubKeyTree(registration.AumidKey, throwOnMissingSubKey: false);

        if (registration.ActivatorClsid is { } clsid && Guid.TryParse(clsid, out var g))
        {
            using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes\CLSID", writable: true);
            classes?.DeleteSubKeyTree("{" + g.ToString().ToLowerInvariant() + "}", throwOnMissingSubKey: false);
            classes?.DeleteSubKeyTree("{" + g.ToString().ToUpperInvariant() + "}", throwOnMissingSubKey: false);
        }

        var icons = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ToastNotificationManagerCompat", "Apps", registration.AumidKey);
        if (Directory.Exists(icons)) Directory.Delete(icons, recursive: true);
    }

    private static string? ReadServerPath(string clsid)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\CLSID\{clsid}\LocalServer32");
            var command = key?.GetValue(null) as string;
            return command is null ? null : ToastCommand.ExtractExecutable(command);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}

public static class ToastCommand
{
    /// <summary>Extrage executabilul dintr-o comanda de tip "C:\x\app.exe" -ToastActivated.</summary>
    public static string? ExtractExecutable(string command)
    {
        command = command.Trim();
        if (command.Length == 0) return null;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : null;
    }
}
