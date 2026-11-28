using Microsoft.Win32;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Localizeaza OneDrive.exe combinand mai multe surse (App Paths, cheia Run a utilizatorului, locatii
/// standard per-user si per-machine). Doar un candidat care trece <see cref="IExecutableValidator"/> este selectat.
/// </summary>
public sealed class OneDriveLocator : IOneDriveLocator
{
    public const string ExecutableName = "OneDrive.exe";

    private readonly Func<IEnumerable<string>> _candidates;
    private readonly IExecutableValidator _validator;

    public OneDriveLocator(IExecutableValidator validator) : this(DefaultCandidates, validator) { }

    public OneDriveLocator(Func<IEnumerable<string>> candidates, IExecutableValidator validator)
    {
        _candidates = candidates;
        _validator = validator;
    }

    public LocatorResult Find()
    {
        var rejected = new List<(string, ExecutableValidation)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in _candidates())
        {
            if (string.IsNullOrWhiteSpace(candidate) || !seen.Add(candidate)) continue;

            var result = _validator.Validate(candidate);
            switch (result)
            {
                case ExecutableValidation.Trusted:
                    return new LocatorResult(Path.GetFullPath(candidate), rejected);
                case ExecutableValidation.NotFound or ExecutableValidation.NotOneDrive:
                    break; // nu este un candidat real
                default:
                    rejected.Add((candidate, result));
                    break;
            }
        }

        return new LocatorResult(null, rejected);
    }

    /// <summary>Cale absoluta locala (nu UNC / device path) care se termina in OneDrive.exe.</summary>
    public static bool HasSafeShape(string path) =>
        Path.IsPathFullyQualified(path)
        && !path.StartsWith(@"\\", StringComparison.Ordinal)
        && string.Equals(Path.GetFileName(path), ExecutableName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Extrage calea executabilului dintr-o comanda (ex. "C:\x\OneDrive.exe" /background).</summary>
    public static string? ExtractExePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = command.Trim();

        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }

        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? command[..(exe + 4)] : null;
    }

    private static IEnumerable<string> DefaultCandidates()
    {
        yield return ReadRegistry(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\App Paths\OneDrive.exe");
        yield return ReadRegistry(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\App Paths\OneDrive.exe");

        var run = ReadRegistry(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive");
        yield return ExtractExePath(run) ?? "";

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(local, "Microsoft", "OneDrive", ExecutableName);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft OneDrive", ExecutableName);
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft OneDrive", ExecutableName);
    }

    private static string ReadRegistry(RegistryKey root, string subKey, string? valueName = null)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            return key?.GetValue(valueName) as string ?? "";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "";
        }
    }
}
