using System.Text.Json;
using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Notifications;

public enum IssueDecision { None, Notify, Remind, Resolved }

public sealed class IssueRecord
{
    public bool Active { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset? LastNotified { get; set; }
}

/// <summary>Starea minima anti-spam: doar chei de probleme si momente. Fara date personale.</summary>
public sealed class NotificationState
{
    public Dictionary<string, IssueRecord> Issues { get; set; } = new();
}

public interface INotificationStateStore
{
    NotificationState Load();
    void Save(NotificationState state);
}

/// <summary>Stare persistata in JSON, scriere atomica; un fisier lipsa sau corupt inseamna stare goala (se poate notifica din nou).</summary>
public sealed class JsonNotificationStateStore : INotificationStateStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly ILog _log;

    public JsonNotificationStateStore(string path, ILog log)
    {
        _path = path;
        _log = log;
    }

    public NotificationState Load()
    {
        try
        {
            if (!File.Exists(_path)) return new NotificationState();
            return JsonSerializer.Deserialize<NotificationState>(File.ReadAllText(_path), Json) ?? new NotificationState();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Starea notificărilor nu a putut fi citită; se pornește de la zero [{ex.GetType().Name}].");
            return new NotificationState();
        }
    }

    public void Save(NotificationState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state, Json));
        if (File.Exists(_path)) File.Replace(temp, _path, null);
        else File.Move(temp, _path);
    }
}

/// <summary>
/// Politica anti-spam bazata pe tranzitii: o problema noua se notifica o data; cat timp persista, cel mult o
/// reamintire la 30 de minute; la rezolvare se marcheaza rezolvata, iar reaparitia ulterioara este o problema noua.
/// </summary>
public sealed class NotificationPolicy
{
    public static readonly TimeSpan ReminderInterval = TimeSpan.FromMinutes(30);

    private readonly INotificationStateStore _store;
    private readonly Func<DateTimeOffset> _now;
    private readonly ILog _log;
    private readonly object _lock = new();
    private readonly NotificationState _state;

    public NotificationPolicy(INotificationStateStore store, Func<DateTimeOffset> now, ILog log)
    {
        _store = store;
        _now = now;
        _log = log;
        _state = store.Load();
    }

    public bool IsActive(string key)
    {
        lock (_lock) return _state.Issues.TryGetValue(key, out var r) && r.Active;
    }

    public IssueDecision Observe(string key, bool present, bool notificationsEnabled, bool remindersEnabled)
    {
        lock (_lock)
        {
            var now = _now();
            _state.Issues.TryGetValue(key, out var record);

            if (!present)
            {
                if (record is not { Active: true }) return IssueDecision.None;
                record.Active = false;
                Persist();
                return IssueDecision.Resolved;
            }

            if (record is not { Active: true })
            {
                // Problema noua. Cu notificarile oprite se urmareste fara a marca "notificat" (la reactivare se va notifica).
                record = new IssueRecord { Active = true, FirstSeen = now };
                _state.Issues[key] = record;
                if (notificationsEnabled) record.LastNotified = now;
                Persist();
                return notificationsEnabled ? IssueDecision.Notify : IssueDecision.None;
            }

            if (!notificationsEnabled) return IssueDecision.None;

            if (record.LastNotified is null)
            {
                record.LastNotified = now;       // notificarile au fost reactivate cat timp problema persista
                Persist();
                return IssueDecision.Notify;
            }

            if (remindersEnabled && now - record.LastNotified.Value >= ReminderInterval)
            {
                record.LastNotified = now;
                Persist();
                return IssueDecision.Remind;
            }

            return IssueDecision.None;
        }
    }

    private void Persist()
    {
        try { _store.Save(_state); }
        catch (Exception ex) { _log.Warn($"Starea notificărilor nu a putut fi salvată [{ex.GetType().Name}]."); }
    }
}
