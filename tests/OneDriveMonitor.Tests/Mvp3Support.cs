using System.Text.Json;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;
using Meridian.OneDriveMonitor.Settings;

namespace Meridian.OneDriveMonitor.Tests;

// ---- Simulari pentru MVP 3: nu afiseaza notificari reale si nu ating OneDrive real ----

public sealed class FakeToast : IToastService
{
    private readonly object _lock = new();
    private readonly List<ToastRequest> _shown = new();

    public bool Result { get; set; } = true;
    public Exception? Throw { get; set; }
    public ManualResetEventSlim? Block { get; set; }

    public List<ToastRequest> Shown { get { lock (_lock) return _shown.ToList(); } }
    public event Action<ToastAction>? ActionInvoked;

    public bool Show(ToastRequest request)
    {
        Block?.Wait(5000);
        if (Throw is not null) throw Throw;
        lock (_lock) _shown.Add(request);
        return Result;
    }

    public void Raise(ToastAction action) => ActionInvoked?.Invoke(action);
}

public sealed class MemoryHistoryStore : IHistoryStore
{
    private readonly object _lock = new();
    private readonly List<HistoryEvent> _events = new();
    public bool Fail { get; set; }

    public List<HistoryEvent> Events { get { lock (_lock) return _events.ToList(); } }

    public void Append(HistoryEvent evt)
    {
        if (Fail) throw new IOException("disc indisponibil (simulat)");
        lock (_lock) _events.Add(evt);
    }

    public HistoryReadResult ReadRecent(int max)
    {
        lock (_lock) return new HistoryReadResult(_events.OrderByDescending(e => e.Timestamp).Take(max).ToList(), 0);
    }

    public int Purge(DateTimeOffset cutoff)
    {
        lock (_lock) return _events.RemoveAll(e => e.Timestamp < cutoff);
    }
}

public sealed class MemoryStateStore : INotificationStateStore
{
    public string? Json { get; private set; }
    public bool FailSave { get; set; }

    public NotificationState Load() =>
        Json is null ? new NotificationState() : JsonSerializer.Deserialize<NotificationState>(Json)!;

    public void Save(NotificationState state)
    {
        if (FailSave) throw new IOException("simulat");
        Json = JsonSerializer.Serialize(state);
    }
}

public sealed class TestNow
{
    public DateTimeOffset Value { get; set; } = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);
    public DateTimeOffset Get() => Value;
    public void Advance(TimeSpan by) => Value += by;
}

public sealed class FakeOpener : IOneDriveUiOpener
{
    public List<string> Opened { get; } = new();
    public bool TryOpen(string executablePath, out string? error) { Opened.Add(executablePath); error = null; return true; }
}

public sealed class FakeMonitorControl : IMonitorControl, IConnectivityControl
{
    public List<(bool Enabled, TimeSpan Interval)> Calls { get; } = new();
    public int Starts, Stops;
    public void Reconfigure(bool enabled, TimeSpan interval) => Calls.Add((enabled, interval));
    public void Start() => Starts++;
    public void Stop() => Stops++;
}

public sealed class FakeProbe : IConnectivityProbe
{
    private readonly Queue<ConnectivityResult> _results;
    public ConnectivityResult Default { get; set; } = ConnectivityResult.Online;
    public Func<CancellationToken, Task<ConnectivityResult>>? Custom { get; set; }
    public int Calls;

    public FakeProbe(params ConnectivityResult[] results) => _results = new Queue<ConnectivityResult>(results);

    public Task<ConnectivityResult> CheckAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Calls);
        if (Custom is not null) return Custom(cancellationToken);
        return Task.FromResult(_results.Count > 0 ? _results.Dequeue() : Default);
    }
}

public sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;
    public int Requests;

    public FakeHttpHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => _send = send;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Requests);
        return _send(request, cancellationToken);
    }
}

public static class Snapshots
{
    public static readonly DateTimeOffset T = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    public static MonitorSnapshot Active() =>
        new(MonitorStatus.Healthy, OneDriveMonitorService.ActiveMessage, T, OneDriveState.Active, ProcessState.Running, ConfigState.Detected);

    public static MonitorSnapshot WithIssue(MonitorIssue issue) => issue switch
    {
        MonitorIssue.StartFailed => new(MonitorStatus.Problem, OneDriveMonitorService.StartFailedMessage, T,
            OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable, Issue: issue),
        MonitorIssue.NotInstalled => new(MonitorStatus.Problem, OneDriveMonitorService.NotInstalledMessage, T,
            OneDriveState.Unavailable, ProcessState.NotRunning, ConfigState.NotApplicable, Issue: issue),
        MonitorIssue.NeedsSetup => new(MonitorStatus.Problem, OneDriveMonitorService.NeedsSetupMessage, T,
            OneDriveState.NeedsSetup, ProcessState.Running, ConfigState.Missing, Issue: issue),
        MonitorIssue.SecurityRejected => new(MonitorStatus.Problem, OneDriveMonitorService.ExecutableRejectedMessage, T,
            OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable, Issue: issue),
        _ => Active(),
    };

    public static MonitorSnapshot Unknown(string message = "necunoscut") =>
        new(MonitorStatus.Unknown, message, T, OneDriveState.Unknown, ProcessState.Unknown, ConfigState.Unknown);
}

public static class Pump
{
    /// <summary>Proceseaza mesajele Windows Forms pana cand conditia este adevarata (pentru teste STA fara bucla de mesaje).</summary>
    public static void Until(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("Condiția nu s-a îndeplinit la timp.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }
}

/// <summary>Motor real cu simulari, legat de istoric si notificari (ca in Program, dar sincron si fara Windows).</summary>
public sealed class EngineRig : IDisposable
{
    public FakeLocator Locator = new();
    public FakeProcess Process = new();
    public FakeConfigProbe Config = new();
    public FakeClock Clock = new();
    public ListLog Log = new();
    public FakeToast Toast = new();
    public MemoryHistoryStore Store = new();
    public MemoryStateStore State = new();
    public TestNow Now = new();
    public AppConfig AppConfig = new();
    public FakeLauncher Launcher;
    public HistoryRecorder History;
    public NotificationCoordinator Coordinator;
    public OneDriveMonitorService Service;

    public EngineRig(Func<int, bool>? appears = null, MonitorOptions? options = null, bool running = false, bool wireCoordinator = true)
    {
        Process.Running = running;
        Launcher = new FakeLauncher(Process, appears);
        History = new HistoryRecorder(Store, Log, Now.Get);
        var policy = new NotificationPolicy(State, Now.Get, Log);
        Coordinator = new NotificationCoordinator(policy, Toast, History, () => AppConfig, Log);
        Service = new OneDriveMonitorService(Locator, Process, Launcher, Config, options ?? new MonitorOptions(), Log, Clock, History);
        if (wireCoordinator) Service.Changed += (_, _) =>
        {
            var s = Service.Current;
            History.OnSnapshot(s);
            Coordinator.OnSnapshot(s);
        };
    }

    public Task Manual() => Service.CheckNowAsync(CancellationToken.None);
    public MonitorSnapshot Snap => Service.Current;
    public IReadOnlyList<HistoryEventType> Types => Store.Events.Select(e => e.Type).ToList();
    public void Dispose() => Service.Dispose();
}
