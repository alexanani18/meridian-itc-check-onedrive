using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Tests;

public class FileLoggerTests
{
    [Fact]
    public void Writes_readable_lines_to_daily_file()
    {
        using var dir = new TempDir();
        var logs = Path.Combine(dir.Path, "Logs");
        var logger = new FileLogger(logs);

        logger.Info("Salut");
        logger.Error("Eroare", new InvalidOperationException("x"));

        var file = Assert.Single(Directory.GetFiles(logs, "monitor-*.log"));
        var lines = File.ReadAllLines(file);
        Assert.Equal(2, lines.Length);
        Assert.Contains("[INFO ]", lines[0]);
        Assert.Contains("Salut", lines[0]);
        Assert.Contains("[ERROR]", lines[1]);
        Assert.Contains("InvalidOperationException", lines[1]);
    }

    [Fact]
    public void Purge_removes_only_logs_older_than_retention()
    {
        using var dir = new TempDir();
        var now = new DateTime(2026, 10, 22);
        File.WriteAllText(Path.Combine(dir.Path, "monitor-20260801.log"), "vechi");
        File.WriteAllText(Path.Combine(dir.Path, "monitor-20260922.log"), "limita");   // exact 30 zile
        File.WriteAllText(Path.Combine(dir.Path, "monitor-20261021.log"), "recent");
        File.WriteAllText(Path.Combine(dir.Path, "alt-fisier.log"), "strain");
        File.WriteAllText(Path.Combine(dir.Path, "monitor-nu-data.log"), "strain");

        new FileLogger(dir.Path).PurgeOldLogs(30, now);

        var left = Directory.GetFiles(dir.Path).Select(Path.GetFileName).OrderBy(x => x).ToArray();
        Assert.Equal(
            new[] { "alt-fisier.log", "monitor-20260922.log", "monitor-20261021.log", "monitor-nu-data.log" },
            left);
    }

    [Fact]
    public void Never_throws_when_directory_is_unusable()
    {
        using var dir = new TempDir();
        var blocker = Path.Combine(dir.Path, "fisier");
        File.WriteAllText(blocker, "x");

        var logger = new FileLogger(Path.Combine(blocker, "Logs")); // un fisier blocheaza calea
        var ex = Record.Exception(() => { logger.Info("test"); logger.PurgeOldLogs(30); });

        Assert.Null(ex);
    }
}
