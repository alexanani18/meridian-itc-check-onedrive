using System.Globalization;
using System.Text;

namespace Meridian.OneDriveMonitor.Logging;

/// <summary>
/// Jurnal local text, un fisier pe zi (monitor-yyyyMMdd.log). Nu arunca niciodata exceptii.
/// Sigur la scriere din mai multe procese (a doua instanta isi logheaza tentativa).
/// Nu inregistreaza date personale: doar mesaje si tipul/mesajul exceptiilor.
/// </summary>
public sealed class FileLogger : ILog
{
    private const string FilePrefix = "monitor-";
    private const string FileExtension = ".log";
    private const string DateFormat = "yyyyMMdd";

    private readonly string _directory;
    private readonly object _lock = new();
    private readonly int _pid = Environment.ProcessId;

    public FileLogger(string directory) => _directory = directory;

    public void Info(string message) => Write("INFO ", message);

    public void Warn(string message) => Write("WARN ", message);

    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message} [{ex.GetType().Name}: {ex.Message}]");

    /// <summary>Sterge fisierele de jurnal mai vechi de <paramref name="retentionDays"/> zile.</summary>
    public void PurgeOldLogs(int retentionDays) => PurgeOldLogs(retentionDays, DateTime.Now);

    public void PurgeOldLogs(int retentionDays, DateTime now)
    {
        try
        {
            if (!Directory.Exists(_directory)) return;
            var cutoff = now.Date.AddDays(-retentionDays);

            foreach (var file in Directory.EnumerateFiles(_directory, FilePrefix + "*" + FileExtension))
            {
                var stamp = Path.GetFileNameWithoutExtension(file)[FilePrefix.Length..];
                if (!DateTime.TryParseExact(stamp, DateFormat, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var fileDate) || fileDate >= cutoff)
                    continue;

                try { File.Delete(file); }
                catch (Exception ex) { Warn($"Nu s-a putut șterge un jurnal vechi [{ex.GetType().Name}]."); }
            }
        }
        catch (Exception ex)
        {
            Warn($"Curățarea jurnalelor a eșuat [{ex.GetType().Name}: {ex.Message}].");
        }
    }

    private void Write(string level, string message)
    {
        var now = DateTime.Now;
        var line = $"{now:yyyy-MM-dd HH:mm:ss.fff} [{level}] [pid {_pid}] {message}{Environment.NewLine}";
        var path = Path.Combine(_directory, FilePrefix + now.ToString(DateFormat, CultureInfo.InvariantCulture) + FileExtension);

        lock (_lock)
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.CreateDirectory(_directory);
                    using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    var bytes = Encoding.UTF8.GetBytes(line);
                    stream.Write(bytes, 0, bytes.Length);
                    return;
                }
                catch (IOException) { Thread.Sleep(20); }
                catch (UnauthorizedAccessException) { return; }
            }
        }
    }
}
