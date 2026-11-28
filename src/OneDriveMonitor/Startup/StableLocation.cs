using System.Security.Cryptography;

namespace Meridian.OneDriveMonitor.Startup;

public sealed record CopyResult(bool Success, string? Error = null, bool AlreadyUpToDate = false);

/// <summary>
/// Locatia stabila a executabilului (…\Meridian-ITC\OneDriveMonitor\App\). Destinatia nu este configurabila:
/// aplicatia copiaza doar spre aceasta locatie, cu verificare (SHA-256) inainte de inlocuire, fara a sterge originalul.
/// </summary>
public sealed class StableLocation
{
    public const string ExecutableName = "MeridianOneDriveMonitor.exe";

    private readonly string _directory;

    public StableLocation(string appDirectory) => _directory = Path.GetFullPath(appDirectory);

    public string Directory => _directory;

    public string ExecutablePath => Path.Combine(_directory, ExecutableName);

    public bool IsStable(string? path) =>
        !string.IsNullOrWhiteSpace(path)
        && string.Equals(Path.GetFullPath(path), ExecutablePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Verifica ca un executabil poate fi folosit de o sarcina: cale locala fixa, fisier .exe existent, nu in zone temporare.</summary>
    public static string? CheckLaunchable(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            return "Calea executabilului nu este validă.";

        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal))
            return "Executabilul se află pe o locație de rețea; folosește un folder local.";

        try
        {
            if (new DriveInfo(root).DriveType != DriveType.Fixed)
                return "Executabilul se află pe o unitate amovibilă sau de rețea; folosește un folder local.";
        }
        catch (Exception) { return "Unitatea executabilului nu poate fi verificată."; }

        if (!string.Equals(Path.GetExtension(full), ".exe", StringComparison.OrdinalIgnoreCase))
            return "Fișierul nu este un executabil (.exe).";

        if (!File.Exists(full)) return "Executabilul nu există la calea indicată.";

        var temp = Path.GetFullPath(Path.GetTempPath());
        if (full.StartsWith(temp, StringComparison.OrdinalIgnoreCase))
            return "Executabilul se află într-un folder temporar; mută-l într-o locație permanentă.";

        return null;
    }

    public CopyResult CopyFrom(string sourcePath)
    {
        var problem = CheckLaunchable(sourcePath);
        if (problem is not null) return new CopyResult(false, problem);

        var source = Path.GetFullPath(sourcePath);
        if (IsStable(source)) return new CopyResult(true, AlreadyUpToDate: true);

        var temp = ExecutablePath + ".copy-" + Guid.NewGuid().ToString("N");
        try
        {
            System.IO.Directory.CreateDirectory(_directory);
            var sourceHash = Hash(source);

            if (File.Exists(ExecutablePath))
            {
                if (Hash(ExecutablePath).AsSpan().SequenceEqual(sourceHash)) return new CopyResult(true, AlreadyUpToDate: true);

                // Nu suprascriem un executabil activ: daca este blocat (ruleaza), ne oprim.
                // Un antivirus poate bloca scurt un fisier proaspat scris: se reincearca putin inainte de a-l socoti "in uz".
                if (!CanOpenExclusively(ExecutablePath))
                    return new CopyResult(false, "Executabilul din locația stabilă este în uz; închide-l și încearcă din nou.");
            }

            File.Copy(source, temp, overwrite: false);
            if (!Hash(temp).AsSpan().SequenceEqual(sourceHash))
                return new CopyResult(false, "Copia nu a trecut verificarea de integritate; nu a fost folosită.");

            if (File.Exists(ExecutablePath)) Retry(() => File.Replace(temp, ExecutablePath, null));
            else Retry(() => File.Move(temp, ExecutablePath));

            // Verificare finala a fisierului aflat la destinatie, inainte ca o sarcina sa il foloseasca.
            return Hash(ExecutablePath).AsSpan().SequenceEqual(sourceHash)
                ? new CopyResult(true)
                : new CopyResult(false, "Executabilul copiat nu a putut fi verificat.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new CopyResult(false, "Copierea executabilului a eșuat (verifică spațiul liber și drepturile de scriere).");
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { /* curatare best-effort */ }
        }
    }

    /// <summary>Sterge DOAR copia din locatia stabila (pentru curatare); nu o atinge daca este executabilul curent.</summary>
    public bool TryRemoveCopy(string currentExecutable)
    {
        if (IsStable(currentExecutable) || !File.Exists(ExecutablePath)) return false;
        try { File.Delete(ExecutablePath); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Scanarea antivirus poate bloca scurt un fisier nou; operatiile de inlocuire se reincearca de cateva ori.</summary>
    private static void Retry(Action action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (IOException) when (attempt < 4) { Thread.Sleep(150); }
        }
    }

    private static bool CanOpenExclusively(string path)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                using var probe = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (IOException) { Thread.Sleep(150); }
        }

        return false;
    }

    private static byte[] Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(stream);
    }
}
