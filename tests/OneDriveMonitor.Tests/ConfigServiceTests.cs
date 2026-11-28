using Meridian.OneDriveMonitor.Config;

namespace Meridian.OneDriveMonitor.Tests;

public class ConfigServiceTests
{
    [Fact]
    public void Missing_file_creates_defaults()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "sub", "config.json");

        var config = new ConfigService(path, new ListLog()).Load();

        Assert.True(File.Exists(path));
        Assert.Equal(5, config.CheckIntervalMinutes);
        Assert.Equal(30, config.LogRetentionDays);
        Assert.False(config.StartWithWindows);
    }

    [Fact]
    public void Corrupt_file_is_preserved_and_defaults_used()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, "{ nu este json ");

        var log = new ListLog();
        var config = new ConfigService(path, log).Load();

        Assert.Equal(5, config.CheckIntervalMinutes);
        Assert.Single(Directory.GetFiles(dir.Path, "config.corrupt-*.json"));
        Assert.Contains(log.Lines, l => l.StartsWith("WARN"));
        // fisierul nou este valid
        Assert.Equal(5, new ConfigService(path, new ListLog()).Load().CheckIntervalMinutes);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"CheckIntervalMinutes\":\"abc\"}")]
    public void Wrong_shape_is_treated_as_corrupt(string json)
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, json);

        var config = new ConfigService(path, new ListLog()).Load();

        Assert.Equal(5, config.CheckIntervalMinutes);
        Assert.Single(Directory.GetFiles(dir.Path, "config.corrupt-*.json"));
    }

    [Fact]
    public void Out_of_range_values_are_normalized()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, "{\"CheckIntervalMinutes\":0,\"LogRetentionDays\":99999,\"StartWithWindows\":true}");

        var config = new ConfigService(path, new ListLog()).Load();

        Assert.Equal(5, config.CheckIntervalMinutes);
        Assert.Equal(30, config.LogRetentionDays);
        Assert.True(config.StartWithWindows); // valorile valide se pastreaza
    }

    [Fact]
    public void Save_roundtrips_and_leaves_no_temp_file()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        var service = new ConfigService(path, new ListLog());
        service.Load();

        service.Save(new AppConfig { CheckIntervalMinutes = 15, MonitoringEnabled = false });
        var reloaded = new ConfigService(path, new ListLog()).Load();

        Assert.Equal(15, reloaded.CheckIntervalMinutes);
        Assert.False(reloaded.MonitoringEnabled);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Config_file_contains_no_credential_fields()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        new ConfigService(path, new ListLog()).Load();

        var text = File.ReadAllText(path).ToLowerInvariant();
        Assert.DoesNotContain("password", text);
        Assert.DoesNotContain("token", text);
        Assert.DoesNotContain("account", text);
    }
}
