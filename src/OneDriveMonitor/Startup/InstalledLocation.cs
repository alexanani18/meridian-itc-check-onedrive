using Microsoft.Win32;

namespace Meridian.OneDriveMonitor.Startup;

/// <summary>
/// Detecteaza executabilul instalat cu installerul (Inno Setup, per utilizator). Folderul instalat este permanent si este
/// actualizat de installer, deci pornirea automata il foloseste direct, fara copia din locatia stabila (care ar ramane veche).
/// </summary>
public static class InstalledLocation
{
    /// <summary>AppId-ul permanent al installerului (identic in installer/MeridianOneDriveMonitor.iss).</summary>
    public const string AppId = "{98649B7A-43D2-4BBE-9B13-1867E77B1109}";

    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppId + "_is1";

    public static bool IsInstalledExecutable(string? executablePath) => Contains(executablePath, ReadInstallLocation());

    /// <summary>true daca executabilul se afla direct in folderul de instalare inregistrat.</summary>
    public static bool Contains(string? executablePath, string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || string.IsNullOrWhiteSpace(installLocation)) return false;
        try
        {
            if (!Path.IsPathFullyQualified(executablePath) || !Path.IsPathFullyQualified(installLocation)) return false;
            var directory = Path.GetDirectoryName(Path.GetFullPath(executablePath));
            var installed = Path.GetFullPath(installLocation).TrimEnd(Path.DirectorySeparatorChar);
            return string.Equals(directory, installed, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string? ReadInstallLocation()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
