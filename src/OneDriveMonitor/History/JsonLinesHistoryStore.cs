using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Meridian.OneDriveMonitor.History;

public interface IHistoryStore
{
    void Append(HistoryEvent evt);

    /// <summary>Cele mai recente evenimente, cele mai noi primele. Liniile ilizibile sunt omise si numarate.</summary>
    HistoryReadResult ReadRecent(int max);

    /// <summary>Sterge evenimentele mai vechi de <paramref name="cutoff"/> (si liniile ilizibile). Intoarce cate au fost eliminate.</summary>
    int Purge(DateTimeOffset cutoff);
}

public sealed record HistoryReadResult(IReadOnlyList<HistoryEvent> Events, int SkippedCorruptLines);

/// <summary>
/// Istoric local in format JSON Lines (un eveniment pe linie): adaugarea este o scriere atomica la sfarsitul fisierului,
/// deci o inchidere brusca poate afecta cel mult ultima linie; restul ramane recuperabil. O linie corupta este omisa,
/// nu invalideaza fisierul. Fisierul se rescrie (temporar + inlocuire) doar la curatarea retentiei.
/// </summary>
public sealed class JsonLinesHistoryStore : IHistoryStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false,
    };

    private readonly string _path;
    private readonly object _lock = new();

    public JsonLinesHistoryStore(string path) => _path = path;

    public void Append(HistoryEvent evt)
    {
        var line = JsonSerializer.Serialize(evt with { Timestamp = evt.Timestamp.ToUniversalTime() }, Json) + "\n";

        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var stream = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);

            // Daca o scriere anterioara a fost intrerupta (fara linie noua la sfarsit), noul eveniment incepe pe linia lui,
            // ca sa nu se lipeasca de fragmentul ramas.
            var needsNewline = false;
            if (stream.Length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                needsNewline = stream.ReadByte() != '\n';
            }

            stream.Seek(0, SeekOrigin.End);
            var bytes = new UTF8Encoding(false).GetBytes((needsNewline ? "\n" : "") + line);
            stream.Write(bytes, 0, bytes.Length);   // o singura scriere pentru toata linia
            stream.Flush(true);
        }
    }

    public HistoryReadResult ReadRecent(int max)
    {
        var (events, skipped) = ReadAll();
        return new HistoryReadResult(
            events.OrderByDescending(e => e.Timestamp).Take(Math.Max(0, max)).ToList(), skipped);
    }

    public int Purge(DateTimeOffset cutoff)
    {
        lock (_lock)
        {
            if (!File.Exists(_path)) return 0;

            var (events, skipped) = ReadAll();
            var keep = events.Where(e => e.Timestamp >= cutoff).OrderBy(e => e.Timestamp).ToList();
            var removed = events.Count - keep.Count + skipped;
            if (removed == 0) return 0;

            var temp = _path + ".tmp";
            File.WriteAllLines(temp, keep.Select(e => JsonSerializer.Serialize(e, Json)), new UTF8Encoding(false));
            File.Replace(temp, _path, null);
            return removed;
        }
    }

    private (List<HistoryEvent> Events, int Skipped) ReadAll()
    {
        var events = new List<HistoryEvent>();
        var skipped = 0;

        lock (_lock)
        {
            if (!File.Exists(_path)) return (events, 0);

            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var evt = JsonSerializer.Deserialize<HistoryEvent>(line, Json);
                    if (evt is null || string.IsNullOrEmpty(evt.Title) || !Enum.IsDefined(evt.Type) || !Enum.IsDefined(evt.Severity))
                        skipped++;
                    else events.Add(evt);
                }
                catch (JsonException) { skipped++; }
            }
        }

        return (events, skipped);
    }
}

public static class HistoryCsv
{
    /// <summary>Exporta evenimentele in CSV (UTF-8 cu BOM, pentru Excel). Neutralizeaza celulele care ar putea fi interpretate ca formule.</summary>
    public static void Export(string path, IEnumerable<HistoryEvent> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Data si ora,Tip,Eveniment,Detalii");
        foreach (var e in events)
        {
            sb.AppendLine(string.Join(',',
                Cell(e.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                Cell(HistoryText.Label(e.Severity)),
                Cell(e.Title),
                Cell(e.Details ?? "")));
        }

        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
    }

    public static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
