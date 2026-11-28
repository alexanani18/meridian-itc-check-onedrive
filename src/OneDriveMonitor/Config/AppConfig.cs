namespace Meridian.OneDriveMonitor.Config;

/// <summary>
/// Configuratia locala. Nu contine parole, tokenuri sau date de autentificare.
/// Campurile necunoscute din fisier sunt ignorate la citire (compatibilitate intre versiuni).
/// </summary>
public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 1;
    public const int MinIntervalMinutes = 1;
    public const int MaxIntervalMinutes = 60;
    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 365;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Monitorizarea dorita de utilizator (nu inseamna ca functionalitatea exista in MVP 1).</summary>
    public bool MonitoringEnabled { get; set; } = true;

    /// <summary>Rezervat pentru MVP 4. Nu este folosit in MVP 1.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Intervalul verificarilor automate OneDrive.</summary>
    public int CheckIntervalMinutes { get; set; } = 5;

    /// <summary>Asteptarea de la pornirea aplicatiei pana la prima verificare automata.</summary>
    public int InitialCheckDelaySeconds { get; set; } = 120;

    /// <summary>Notificari Toast pentru probleme (istoricul si monitorizarea continua oricum).</summary>
    public bool NotificationsEnabled { get; set; } = true;

    /// <summary>Reamintire (la 30 de minute) pentru problemele nerezolvate.</summary>
    public bool RemindersEnabled { get; set; } = true;

    /// <summary>Pagina oficiala Microsoft deschisa din notificarea „OneDrive nu este instalat”. Validata la incarcare.</summary>
    public string MicrosoftOneDriveUrl { get; set; } = OfficialLinks.DefaultOneDriveDownloadUrl;

    /// <summary>Intervalele oferite in interfata (minute). Fisierul poate contine alte valori valide (1-60).</summary>
    public static readonly int[] IntervalChoices = { 5, 10, 15, 30 };

    public AppConfig Clone() => (AppConfig)MemberwiseClone();

    public int LogRetentionDays { get; set; } = 30;

    /// <summary>Corecteaza valorile invalide la valori sigure; intoarce descrierea corectiilor.</summary>
    public List<string> Normalize()
    {
        var fixes = new List<string>();

        if (CheckIntervalMinutes is < MinIntervalMinutes or > MaxIntervalMinutes)
        {
            fixes.Add($"CheckIntervalMinutes={CheckIntervalMinutes} în afara [{MinIntervalMinutes},{MaxIntervalMinutes}] → 5");
            CheckIntervalMinutes = 5;
        }

        if (!OfficialLinks.IsAllowed(MicrosoftOneDriveUrl))
        {
            fixes.Add("MicrosoftOneDriveUrl nu este o adresă HTTPS Microsoft validă → valoarea implicită");
            MicrosoftOneDriveUrl = OfficialLinks.DefaultOneDriveDownloadUrl;
        }

        if (InitialCheckDelaySeconds is < 0 or > 3600)
        {
            fixes.Add($"InitialCheckDelaySeconds={InitialCheckDelaySeconds} în afara [0,3600] → 120");
            InitialCheckDelaySeconds = 120;
        }

        if (LogRetentionDays is < MinRetentionDays or > MaxRetentionDays)
        {
            fixes.Add($"LogRetentionDays={LogRetentionDays} în afara [{MinRetentionDays},{MaxRetentionDays}] → 30");
            LogRetentionDays = 30;
        }

        if (SchemaVersion != CurrentSchemaVersion)
        {
            fixes.Add($"SchemaVersion={SchemaVersion} → {CurrentSchemaVersion}");
            SchemaVersion = CurrentSchemaVersion;
        }

        return fixes;
    }
}
