using System.Text.Json;
using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Config;

/// <summary>Citire/scriere sigura a configuratiei JSON. Load() nu arunca exceptii: la orice problema intoarce valori implicite.</summary>
public sealed class ConfigService
{
    private const long MaxFileBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string _path;
    private readonly ILog _log;

    public ConfigService(string path, ILog log)
    {
        _path = path;
        _log = log;
    }

    public AppConfig Current { get; private set; } = new();

    public AppConfig Load()
    {
        AppConfig config;

        if (!File.Exists(_path))
        {
            _log.Info("Fișier de configurare inexistent; se creează cu valori implicite.");
            config = new AppConfig();
            TrySave(config);
        }
        else
        {
            config = TryRead() ?? RecoverFromCorrupt();
            var fixes = config.Normalize();
            if (fixes.Count > 0)
            {
                _log.Warn("Configurație corectată: " + string.Join("; ", fixes));
                TrySave(config);
            }
        }

        Current = config;
        _log.Info("Configurație inițializată.");
        return config;
    }

    /// <summary>Scrie atomic: fisier temporar, apoi inlocuire. Arunca la esec (apelantul decide).</summary>
    public void Save(AppConfig config)
    {
        config.Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions));

        if (File.Exists(_path)) File.Replace(temp, _path, null);
        else File.Move(temp, _path);

        Current = config;
    }

    private AppConfig? TryRead()
    {
        try
        {
            if (new FileInfo(_path).Length > MaxFileBytes) return null;
            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_path), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Configurația nu poate fi citită [{ex.GetType().Name}].");
            return null;
        }
    }

    private AppConfig RecoverFromCorrupt()
    {
        try
        {
            var backup = Path.Combine(
                Path.GetDirectoryName(_path)!,
                $"config.corrupt-{DateTime.Now:yyyyMMddHHmmss}.json");
            File.Move(_path, backup);
            _log.Warn($"Configurație coruptă păstrată ca {Path.GetFileName(backup)}; se folosesc valorile implicite.");
        }
        catch (Exception ex)
        {
            _log.Error("Configurația coruptă nu a putut fi redenumită; se folosesc valorile implicite.", ex);
        }

        var config = new AppConfig();
        TrySave(config);
        return config;
    }

    private void TrySave(AppConfig config)
    {
        try { Save(config); }
        catch (Exception ex) { _log.Error("Configurația nu a putut fi salvată.", ex); }
    }
}
