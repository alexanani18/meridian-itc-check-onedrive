namespace Meridian.OneDriveMonitor.Migration;

/// <summary>
/// Identificatorii aplicatiei anterioare, folositi EXCLUSIV pentru detectare si migrare (vezi docs/MIGRARE-IDENTITATE-LEGACY.md).
/// Nu sunt afisati utilizatorului si nu sunt scrisi in resursele noi.
/// </summary>
internal static class LegacyIdentity
{
    public const string TaskName = "ROCKTRANS.OneDriveMonitor";
    public const string TaskOwnershipMarker = "ManagedBy=ROCKTRANS.OneDriveMonitor";
    public const string MutexPrefix = @"Local\ROCKTRANS.OneDriveMonitor.";
    public const string ExecutableName = "RocktransOneDriveMonitor.exe";
    /// <summary>Numele afisat al inregistrarii Toast depinde de metadatele build-ului (titlu sau nume de assembly): ambele variante au existat.</summary>
    public static readonly string[] ToastDisplayNames = { "ROCKTRANS OneDrive Monitor", "RocktransOneDriveMonitor" };
}
