using System.Reflection;

namespace Meridian.OneDriveMonitor.App;

public static class AppInfo
{
    public const string Name = "Meridian OneDrive Monitor";

    /// <summary>Brandul afisat ca dezvoltator (metadate executabil, cale de date locale).</summary>
    public const string Brand = "Meridian-ITC";

    /// <summary>Versiunea din metadatele executabilului (proprietatea Version din OneDriveMonitor.csproj).</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+'); // elimina eventualul sufix de revizie
            return plus > 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
