using System.Xml.Linq;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Tests;

/// <summary>
/// Task Scheduler simulat in memorie (nu modifica sistemul). Reproduce normalizarea reala observata pe Windows:
/// valorile implicite sunt omise la citire, iar utilizatorul din principal devine SID.
/// </summary>
public sealed class FakeTaskScheduler : ITaskSchedulerClient
{
    public const string Sid = "S-1-5-21-111-222-333-1001";
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private readonly object _lock = new();
    private readonly Dictionary<string, TaskSnapshot> _tasks = new(StringComparer.OrdinalIgnoreCase);

    public bool Normalize { get; set; } = true;
    public Exception? ThrowOnGet { get; set; }
    public Exception? ThrowOnRegister { get; set; }
    public Exception? ThrowOnDelete { get; set; }
    public List<string> Calls { get; } = new();

    public IReadOnlyList<string> Names { get { lock (_lock) return _tasks.Keys.ToList(); } }

    public TaskSnapshot? Get(string taskName)
    {
        lock (_lock)
        {
            Calls.Add("Get:" + taskName);
            if (ThrowOnGet is not null) throw ThrowOnGet;
            return _tasks.TryGetValue(taskName, out var t) ? t : null;
        }
    }

    public void Register(string taskName, string xml)
    {
        lock (_lock)
        {
            Calls.Add("Register:" + taskName);
            if (ThrowOnRegister is not null) throw ThrowOnRegister;
            var stored = Normalize ? NormalizeLikeWindows(xml) : xml;
            var enabled = !EnabledSettingFalse(xml);
            _tasks[taskName] = new TaskSnapshot(stored, enabled);
        }
    }

    public void Delete(string taskName)
    {
        lock (_lock)
        {
            Calls.Add("Delete:" + taskName);
            if (ThrowOnDelete is not null) throw ThrowOnDelete;
            _tasks.Remove(taskName);
        }
    }

    /// <summary>Plaseaza direct o definitie (ex. sarcina straina sau modificata extern).</summary>
    public void Seed(string taskName, string xml, bool enabled = true)
    {
        lock (_lock) _tasks[taskName] = new TaskSnapshot(xml, enabled);
    }

    public string Xml(string taskName) => _tasks[taskName].Xml;

    private static bool EnabledSettingFalse(string xml) =>
        string.Equals((string?)XDocument.Parse(xml).Root?.Element(Ns + "Settings")?.Element(Ns + "Enabled"), "false", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeLikeWindows(string xml)
    {
        var doc = XDocument.Parse(xml);
        var settings = doc.Root!.Element(Ns + "Settings")!;
        settings.Element(Ns + "Enabled")?.Remove();                    // implicit "true" este omis
        var principal = doc.Root.Element(Ns + "Principals")!.Element(Ns + "Principal")!;
        principal.Element(Ns + "UserId")!.Value = Sid;                 // utilizatorul din principal devine SID
        principal.Element(Ns + "RunLevel")?.Remove();                  // LeastPrivilege este implicit
        foreach (var e in doc.Descendants(Ns + "LogonTrigger").Elements(Ns + "Enabled").Where(e => e.Value == "true").ToList()) e.Remove();
        foreach (var e in doc.Descendants(Ns + "TimeTrigger").Elements(Ns + "Enabled").Where(e => e.Value == "true").ToList()) e.Remove();
        return doc.Declaration + Environment.NewLine + doc.Root;
    }
}

/// <summary>Executabile de test pe disc local fix, in afara folderului temporar (cerinta validarii pentru Task Scheduler).</summary>
public sealed class TestExeDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(AppContext.BaseDirectory, "startup-tests", Guid.NewGuid().ToString("N"));

    public TestExeDir() => Directory.CreateDirectory(Path);

    public string CreateExe(string subfolder = "src", string name = "MeridianOneDriveMonitor.exe", string content = "exe-de-test")
    {
        var dir = System.IO.Path.Combine(Path, subfolder);
        Directory.CreateDirectory(dir);
        var file = System.IO.Path.Combine(dir, name);
        File.WriteAllText(file, content);
        return file;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* best effort */ }
    }
}

public sealed class FakeStartup : IStartupService
{
    public StartupStatus Status { get; set; } = new(StartupState.NotConfigured);
    public bool NeedsLocationChoice { get; set; }
    public string StableExecutablePath { get; set; } = @"C:\Stabil\App\MeridianOneDriveMonitor.exe";
    public StartupResult EnableResult { get; set; } = StartupResult.Ok();
    public StartupResult DisableResult { get; set; } = StartupResult.Ok();
    public StartupResult SyncResult { get; set; } = StartupResult.Ok();
    public List<string> Calls { get; } = new();
    public List<bool> CopyArgs { get; } = new();

    public StartupStatus GetStatus() => Status;

    public StartupResult Enable(bool copyToStableLocation, bool monitoringEnabled)
    {
        Calls.Add($"Enable(copy={copyToStableLocation},monitoring={monitoringEnabled})");
        CopyArgs.Add(copyToStableLocation);
        if (EnableResult.Success) Status = new StartupStatus(StartupState.Enabled, monitoringEnabled, @"C:\x\app.exe");
        return EnableResult;
    }

    public StartupResult Disable()
    {
        Calls.Add("Disable");
        if (DisableResult.Success) Status = new StartupStatus(StartupState.NotConfigured);
        return DisableResult;
    }

    public StartupResult SyncSupervision(bool monitoringEnabled)
    {
        Calls.Add($"Sync({monitoringEnabled})");
        return SyncResult;
    }

    public bool ScheduleRestart(bool monitoringEnabled)
    {
        Calls.Add($"Schedule({monitoringEnabled})");
        return true;
    }

    public ExitRestartInfo GetExitInfo(bool monitoringEnabled) => new(false, "x");
}

public sealed class FakeToastRegistry : IToastRegistry
{
    public List<ToastRegistration> Items { get; } = new();
    public HashSet<string> Failing { get; } = new();

    public IReadOnlyList<ToastRegistration> Enumerate() => Items.ToList();

    public void Remove(ToastRegistration registration)
    {
        if (Failing.Contains(registration.AumidKey)) throw new UnauthorizedAccessException("simulat");
        Items.RemoveAll(i => i.AumidKey == registration.AumidKey);
    }
}

public sealed class FakePrompt : Meridian.OneDriveMonitor.UI.IStartupPrompt
{
    public Meridian.OneDriveMonitor.UI.LocationChoice Choice { get; set; } = Meridian.OneDriveMonitor.UI.LocationChoice.CopyToStable;
    public int Asked;

    public Meridian.OneDriveMonitor.UI.LocationChoice AskLocation(IWin32Window? owner, string currentPath, string stablePath)
    {
        Asked++;
        return Choice;
    }
}

public sealed class IntegrationFactAttribute : FactAttribute
{
    public IntegrationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("MERIDIAN_INTEGRATION") != "1")
            Skip = "Verificare reală Windows (Task Scheduler): se rulează explicit cu MERIDIAN_INTEGRATION=1.";
    }
}
