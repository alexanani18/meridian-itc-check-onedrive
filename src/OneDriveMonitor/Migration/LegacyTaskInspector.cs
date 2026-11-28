using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Migration;

public enum LegacyTaskKind
{
    Absent,
    /// <summary>Exista o sarcina cu numele vechi, dar apartenenta nu poate fi demonstrata (marcaj sau actiune lipsa). Nu se atinge.</summary>
    Foreign,
    /// <summary>Apartine demonstrabil aplicatiei anterioare si este activata in Task Scheduler.</summary>
    OwnedActive,
    /// <summary>Apartine aplicatiei anterioare, dar este dezactivata (nu poate lansa nimic).</summary>
    OwnedDisabled,
    /// <summary>Task Scheduler nu a putut fi interogat.</summary>
    Unreadable,
}

public sealed record LegacyTaskInfo(LegacyTaskKind Kind, TaskSnapshot? Snapshot = null, TaskInspection? Inspection = null, string? Problem = null);

/// <summary>
/// Citeste (fara a modifica) sarcina Task Scheduler a aplicatiei anterioare si stabileste daca apartine demonstrabil acesteia:
/// marcajul de proprietate din descriere SI o actiune care lanseaza executabilul anterior. Numele singur nu este dovada.
/// </summary>
public sealed class LegacyTaskInspector
{
    public const string ActiveConflictMessage =
        "Pornirea automată a versiunii anterioare este încă activă în Task Scheduler și ar lansa două aplicații de monitorizare. " +
        "Închide versiunea anterioară din System Tray, dezactivează-i pornirea automată din Setări sau din Task Scheduler, apoi încearcă din nou.";

    private readonly ITaskSchedulerClient _client;
    private readonly Func<string> _userId;
    private readonly Func<string?> _userSid;
    private readonly string _taskName;
    private readonly string _marker;

    public LegacyTaskInspector(ITaskSchedulerClient client, Func<string> userId, Func<string?> userSid,
        string taskName = LegacyIdentity.TaskName, string marker = LegacyIdentity.TaskOwnershipMarker)
    {
        _client = client;
        _userId = userId;
        _userSid = userSid;
        _taskName = taskName;
        _marker = marker;
    }

    public string TaskName => _taskName;

    public LegacyTaskInfo Inspect()
    {
        TaskSnapshot? snapshot;
        try { snapshot = _client.Get(_taskName); }
        catch (OsSchedulerException ex) { return new LegacyTaskInfo(LegacyTaskKind.Unreadable, Problem: ex.Message); }

        if (snapshot is null) return new LegacyTaskInfo(LegacyTaskKind.Absent);

        var accepted = new[] { _userId(), _userSid() }.OfType<string>().ToArray();
        var inspection = TaskDefinition.Inspect(snapshot.Xml, accepted, _marker);
        var runsLegacyExe = string.Equals(Path.GetFileName(inspection.ExecutablePath ?? ""), LegacyIdentity.ExecutableName,
            StringComparison.OrdinalIgnoreCase);
        if (!inspection.IsOurs || !runsLegacyExe) return new LegacyTaskInfo(LegacyTaskKind.Foreign, snapshot, inspection);

        return new LegacyTaskInfo(snapshot.Enabled ? LegacyTaskKind.OwnedActive : LegacyTaskKind.OwnedDisabled, snapshot, inspection);
    }

    /// <summary>
    /// Mesajul de blocare pentru activarea pornirii automate Meridian cat timp sarcina anterioara demonstrabil a aplicatiei este activa
    /// (altfel ar exista doua sarcini de supraveghere); null daca nu exista conflict sau starea nu poate fi stabilita.
    /// </summary>
    public string? ActiveConflict() => Inspect().Kind == LegacyTaskKind.OwnedActive ? ActiveConflictMessage : null;
}
