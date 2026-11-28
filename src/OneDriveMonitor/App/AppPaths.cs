namespace Meridian.OneDriveMonitor.App;

/// <summary>Locatiile datelor locale ale aplicatiei (per utilizator).</summary>
public static class AppPaths
{
    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppInfo.Brand, "OneDriveMonitor");

    /// <summary>
    /// Locatia datelor aplicatiei anterioare (doar pentru migrare, citire). Nu este scrisa si nu este stearsa niciodata de aplicatie.
    /// </summary>
    public static string LegacyDataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ROCKTRANS", "OneDriveMonitor");

    public static string LogsDirectory { get; } = Path.Combine(DataDirectory, "Logs");

    public static string ConfigFile { get; } = Path.Combine(DataDirectory, "config.json");

    /// <summary>Locatia stabila a executabilului folosit de Task Scheduler si de inregistrarea Toast.</summary>
    public static string AppDirectory { get; } = Path.Combine(DataDirectory, "App");

    /// <summary>Istoricul structurat al evenimentelor (JSON Lines).</summary>
    public static string HistoryFile { get; } = Path.Combine(DataDirectory, "history.jsonl");

    /// <summary>Starea minima anti-spam a notificarilor (supravietuieste repornirii).</summary>
    public static string NotificationStateFile { get; } = Path.Combine(DataDirectory, "notification-state.json");
}
