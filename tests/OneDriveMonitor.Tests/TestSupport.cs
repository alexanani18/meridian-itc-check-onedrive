using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Tests;

public sealed class TempDir : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "rtodm-tests-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* best effort */ }
    }
}

public sealed class ListLog : ILog
{
    private readonly object _lock = new();
    private readonly List<string> _lines = new();

    public List<string> Lines { get { lock (_lock) return _lines.ToList(); } }
    public void Info(string message) { lock (_lock) _lines.Add("INFO " + message); }
    public void Warn(string message) { lock (_lock) _lines.Add("WARN " + message); }
    public void Error(string message, Exception? ex = null) { lock (_lock) _lines.Add("ERROR " + message); }
}

public static class Sta
{
    /// <summary>Ruleaza codul pe un thread STA (necesar pentru Windows Forms) si propaga exceptiile.</summary>
    public static void Run(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception("Eșec pe thread-ul STA: " + error, error);
    }
}

// ---- Simulari pentru motorul de monitorizare (nu ating OneDrive real) ----

public sealed class FakeLocator : IOneDriveLocator
{
    public string? Path { get; set; } = @"C:\Fake\OneDrive\OneDrive.exe";
    public List<(string Path, ExecutableValidation Result)> Rejected { get; } = new();
    public int Calls;

    public LocatorResult Find()
    {
        Interlocked.Increment(ref Calls);
        return new LocatorResult(Path, Rejected.ToList());
    }
}

public sealed class FakeProcess : IOneDriveProcessProbe
{
    public volatile bool Running;
    public volatile bool Inconclusive;
    public int Calls;
    public string? Detail { get; set; }
    public Action? OnProbe { get; set; }

    public ProcessCheckResult Check()
    {
        Interlocked.Increment(ref Calls);
        OnProbe?.Invoke();
        if (Inconclusive) return new ProcessCheckResult(ProcessEvidence.Inconclusive, Detail ?? "simulat");
        return new ProcessCheckResult(Running ? ProcessEvidence.Running : ProcessEvidence.NotRunning, Detail);
    }
}

public sealed class FakeValidator : IExecutableValidator
{
    public Dictionary<string, ExecutableValidation> Results { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ExecutableValidation Default { get; set; } = ExecutableValidation.NotFound;
    public List<string> Asked { get; } = new();

    public ExecutableValidation Validate(string path)
    {
        Asked.Add(path);
        return Results.TryGetValue(path, out var r) ? r : Default;
    }
}

public sealed class FakeVerifier : IAuthenticodeVerifier
{
    public SignatureInfo Info { get; set; } = new(SignatureStatus.Unsigned);
    public Exception? Throw { get; set; }
    public int Calls;

    public SignatureInfo Verify(string path)
    {
        Calls++;
        return Throw is null ? Info : throw Throw;
    }
}

public sealed class FakeEnumerator : IProcessEnumerator
{
    public int CurrentSessionId { get; set; } = 1;
    public string? CurrentUserSid { get; set; } = "S-1-5-21-1-1-1-1001";
    public List<ProcessInfo> Processes { get; } = new();
    public IReadOnlyList<ProcessInfo> FindByName(string processName) => Processes.ToList();
}

/// <summary>Lansator simulat: <c>appearsOnAttempt</c> decide la ce incercari procesul "apare" efectiv.</summary>
public sealed class FakeLauncher : IOneDriveLauncher
{
    private readonly FakeProcess _process;
    private readonly Func<int, bool> _appearsOnAttempt;
    private readonly Func<int, bool> _launchOk;
    public int Starts;
    public List<string> Paths { get; } = new();

    public FakeLauncher(FakeProcess process, Func<int, bool>? appearsOnAttempt = null, Func<int, bool>? launchOk = null)
    {
        _process = process;
        _appearsOnAttempt = appearsOnAttempt ?? (_ => true);
        _launchOk = launchOk ?? (_ => true);
    }

    public bool TryStart(string executablePath, out string? error)
    {
        var n = Interlocked.Increment(ref Starts);
        lock (Paths) Paths.Add(executablePath);
        if (!_launchOk(n)) { error = "simulat"; return false; }
        error = null;
        if (_appearsOnAttempt(n)) _process.Running = true;
        return true;
    }
}

public sealed class FakeConfigProbe : IOneDriveConfigProbe
{
    public ConfigState State { get; set; } = ConfigState.Detected;
    public ConfigState Check() => State;
}

/// <summary>Timp simulat: pauzele scurte avanseaza ceasul instant; cele lungi (>= 1 min) pot fi blocate.</summary>
public sealed class FakeClock : IDelayProvider
{
    private readonly object _lock = new();
    private DateTimeOffset _now = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly SemaphoreSlim _gate = new(0);

    public bool GateLongDelays { get; set; }
    public bool GateAllDelays { get; set; }
    public List<TimeSpan> Delays { get; } = new();

    public DateTimeOffset Now { get { lock (_lock) return _now; } }
    public void Advance(TimeSpan by) { lock (_lock) _now += by; }
    public void ReleaseLongDelay() => _gate.Release();

    public async Task Delay(TimeSpan delay, CancellationToken cancellationToken)
    {
        lock (_lock) Delays.Add(delay);
        cancellationToken.ThrowIfCancellationRequested();
        if (GateAllDelays || (GateLongDelays && delay >= TimeSpan.FromMinutes(1)))
        {
            await _gate.WaitAsync(cancellationToken);
            return;
        }

        Advance(delay);
        await Task.Yield();
    }

    public List<TimeSpan> DelaysCopy() { lock (_lock) return Delays.ToList(); }
}

public sealed class FakeMonitor : IMonitorService
{
    public MonitorSnapshot Current { get; private set; } = new(MonitorStatus.Unknown, "inițial", null);
    public bool IsAvailable { get; set; } = true;
    public TimeSpan? CheckInterval { get; set; } = TimeSpan.FromMinutes(5);
    public int CheckCalls;
    public event EventHandler? Changed;

    public void Set(MonitorSnapshot snapshot)
    {
        Current = snapshot;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task CheckNowAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref CheckCalls);
        return Task.CompletedTask;
    }
}

public static class Wait
{
    public static void Until(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("Condiția nu s-a îndeplinit la timp.");
            Thread.Sleep(10);
        }
    }
}

public static class FormTestExtensions
{
    /// <summary>Afiseaza fereastra (handle, Shown, mesaje reale) dar nevazuta: opacitate 0 si fara buton in bara de activitati, ca testele sa nu clipeasca pe ecran.</summary>
    public static void ShowQuietly(this Form form)
    {
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.Show();
    }
}
