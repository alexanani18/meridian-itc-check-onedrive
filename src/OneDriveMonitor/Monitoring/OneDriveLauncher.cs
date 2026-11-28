using System.Diagnostics;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>Deschide interfata OneDrive (fara argumente) pentru un executabil deja validat.</summary>
public interface IOneDriveUiOpener
{
    bool TryOpen(string executablePath, out string? error);
}

/// <summary>
/// Porneste OneDrive discret (/background) direct (fara shell, fara cmd/PowerShell), cu drepturile utilizatorului
/// curent. Executabilul este revalidat complet imediat inainte de lansare (reduce fereastra TOCTOU).
/// </summary>
public sealed class OneDriveLauncher : IOneDriveLauncher, IOneDriveUiOpener
{
    private readonly IExecutableValidator _validator;

    /// <param name="validator">Validator fara cache: verificarea dinaintea lansarii trebuie sa fie proaspata.</param>
    public OneDriveLauncher(IExecutableValidator validator) => _validator = validator;

    public bool TryStart(string executablePath, out string? error) =>
        Start(executablePath, "/background", out error);

    /// <summary>
    /// Lanseaza din nou OneDrive.exe fara argumente: o instanta existenta preia cererea si isi arata interfata
    /// (comportament al aplicatiei Microsoft, netestat aici cu OneDrive real).
    /// </summary>
    public bool TryOpen(string executablePath, out string? error) =>
        Start(executablePath, null, out error);

    private bool Start(string executablePath, string? argument, out string? error)
    {
        error = null;

        var validation = _validator.Validate(executablePath);
        if (validation != ExecutableValidation.Trusted)
        {
            error = $"Executabil nevalidat ({validation}); nu se lansează.";
            return false;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.GetFullPath(executablePath),
                WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executablePath))!,
                UseShellExecute = false,
                CreateNoWindow = argument is not null,
            };
            if (argument is not null) startInfo.ArgumentList.Add(argument); // argument separat, fara interpretare prin shell

            using var process = Process.Start(startInfo);
            return true; // procesul poate fi un lansator care se inchide; succesul real il confirma serviciul
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }
}
