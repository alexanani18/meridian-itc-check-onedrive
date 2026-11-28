using System.Text.Json;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Notifications;

namespace Meridian.OneDriveMonitor.Migration;

public enum MigrationOutcome
{
    /// <summary>Nu exista fisier vechi pentru acest element.</summary>
    NothingToMigrate,
    /// <summary>Elementul a fost importat complet.</summary>
    Migrated,
    /// <summary>Istoricul a fost importat; liniile ilizibile din fisierul vechi au fost omise (originalul ramane intact).</summary>
    MigratedSkippingInvalidLines,
    /// <summary>Exista deja un fisier nou: nu este suprascris si nu este combinat cu cel vechi.</summary>
    KeptExisting,
    /// <summary>Fisierul vechi este corupt sau nevalid: nu a fost importat.</summary>
    SourceInvalid,
    /// <summary>Importul a esuat (drepturi, spatiu, I/O); nimic nu a fost scris la destinatie.</summary>
    Failed,
}

public sealed record MigrationItem(string Name, MigrationOutcome Outcome, string? Detail = null);

public sealed record DataMigrationResult(bool LegacyFound, IReadOnlyList<MigrationItem> Items)
{
    public static DataMigrationResult None { get; } = new(false, Array.Empty<MigrationItem>());

    public bool HasFailures => Items.Any(i => i.Outcome is MigrationOutcome.Failed or MigrationOutcome.SourceInvalid);

    public MigrationItem? Item(string name) => Items.FirstOrDefault(i => i.Name == name);
}

/// <summary>
/// Migreaza configuratia, istoricul si starea anti-spam din locatia aplicatiei anterioare, la prima rulare.
/// Politica (deterministica): se importa DOAR un element lipsa din locatia noua; daca exista deja un fisier nou,
/// acesta ramane neatins si NU se combina cu cel vechi. Originalele nu sunt sterse sau modificate; jurnalele raman in locatia veche.
/// Scrierea este atomica (fisier temporar, apoi mutare fara suprascriere), deci o intrerupere nu lasa un fisier partial
/// la numele final, iar rularea repetata este idempotenta.
/// </summary>
public sealed class LegacyDataMigrator
{
    public const string ConfigName = "config.json";
    public const string HistoryName = "history.jsonl";
    public const string StateName = "notification-state.json";

    private const long MaxJsonBytes = 1024 * 1024;
    private const string TempMarker = ".migrating-";

    private static readonly JsonSerializerOptions Json = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILog _log;

    public LegacyDataMigrator(ILog log) => _log = log;

    public DataMigrationResult Run(string legacyDirectory, string newDirectory)
    {
        try
        {
            if (string.Equals(Path.GetFullPath(legacyDirectory).TrimEnd('\\'), Path.GetFullPath(newDirectory).TrimEnd('\\'),
                    StringComparison.OrdinalIgnoreCase)
                || !Directory.Exists(legacyDirectory))
                return DataMigrationResult.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.Warn($"Locația datelor anterioare nu poate fi verificată [{ex.GetType().Name}]; nu se migrează.");
            return DataMigrationResult.None;
        }

        CleanInterruptedCopies(newDirectory);

        var items = new List<MigrationItem>
        {
            MigrateJson<AppConfig>(ConfigName, legacyDirectory, newDirectory),
            MigrateHistory(legacyDirectory, newDirectory),
            MigrateJson<NotificationState>(StateName, legacyDirectory, newDirectory),
        };

        foreach (var item in items)
            _log.Info($"Migrare date anterioare – {item.Name}: {item.Outcome}{(item.Detail is null ? "" : " (" + item.Detail + ")")}.");

        var result = new DataMigrationResult(true, items);
        if (result.HasFailures)
            _log.Warn("Migrarea datelor anterioare nu a fost completă; fișierele vechi au rămas neatinse în locația lor.");
        return result;
    }

    private MigrationItem MigrateJson<T>(string name, string legacyDir, string newDir) where T : class
    {
        var source = Path.Combine(legacyDir, name);
        var dest = Path.Combine(newDir, name);
        try
        {
            if (!File.Exists(source)) return new MigrationItem(name, MigrationOutcome.NothingToMigrate);
            if (File.Exists(dest)) return new MigrationItem(name, MigrationOutcome.KeptExisting);

            if (new FileInfo(source).Length > MaxJsonBytes)
                return new MigrationItem(name, MigrationOutcome.SourceInvalid, "fișier prea mare");

            var text = File.ReadAllText(source);
            if (JsonSerializer.Deserialize<T>(text, Json) is null)
                return new MigrationItem(name, MigrationOutcome.SourceInvalid, "conținut gol");

            Directory.CreateDirectory(newDir);
            var temp = dest + TempMarker + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, text);
                File.Move(temp, dest);   // fara suprascriere: daca destinatia a aparut intre timp, ramane cea noua
            }
            finally
            {
                TryDelete(temp);
            }

            return new MigrationItem(name, MigrationOutcome.Migrated);
        }
        catch (JsonException)
        {
            return new MigrationItem(name, MigrationOutcome.SourceInvalid, "JSON invalid");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MigrationItem(name, MigrationOutcome.Failed, ex.GetType().Name);
        }
    }

    private MigrationItem MigrateHistory(string legacyDir, string newDir)
    {
        var source = Path.Combine(legacyDir, HistoryName);
        var dest = Path.Combine(newDir, HistoryName);
        try
        {
            if (!File.Exists(source)) return new MigrationItem(HistoryName, MigrationOutcome.NothingToMigrate);
            if (File.Exists(dest)) return new MigrationItem(HistoryName, MigrationOutcome.KeptExisting);

            // Citirea valideaza fiecare linie (liniile ilizibile sunt omise si numarate); sursa nu este modificata.
            var read = new JsonLinesHistoryStore(source).ReadRecent(int.MaxValue);
            if (read.Events.Count == 0)
            {
                return read.SkippedCorruptLines > 0
                    ? new MigrationItem(HistoryName, MigrationOutcome.SourceInvalid, "nicio linie validă")
                    : new MigrationItem(HistoryName, MigrationOutcome.NothingToMigrate, "fișier gol");
            }

            Directory.CreateDirectory(newDir);
            var temp = dest + TempMarker + Guid.NewGuid().ToString("N");
            try
            {
                var tempStore = new JsonLinesHistoryStore(temp);
                foreach (var evt in read.Events.OrderBy(e => e.Timestamp)) tempStore.Append(evt);
                File.Move(temp, dest);
            }
            finally
            {
                TryDelete(temp);
            }

            return read.SkippedCorruptLines > 0
                ? new MigrationItem(HistoryName, MigrationOutcome.MigratedSkippingInvalidLines,
                    $"{read.Events.Count} importate, {read.SkippedCorruptLines} linii invalide omise")
                : new MigrationItem(HistoryName, MigrationOutcome.Migrated, $"{read.Events.Count} evenimente");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new MigrationItem(HistoryName, MigrationOutcome.Failed, ex.GetType().Name);
        }
    }

    /// <summary>O copiere intrerupta lasa doar fisiere temporare cu marcajul propriu; se elimina la urmatoarea rulare.</summary>
    private static void CleanInterruptedCopies(string newDirectory)
    {
        try
        {
            if (!Directory.Exists(newDirectory)) return;
            foreach (var stale in Directory.EnumerateFiles(newDirectory, "*" + TempMarker + "*")) TryDelete(stale);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* curatare best-effort */ }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* best-effort */ }
    }
}
