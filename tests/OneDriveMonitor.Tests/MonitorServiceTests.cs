using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Tests;

/// <summary>Teste unitare cu componente simulate: nu pornesc si nu opresc OneDrive real.</summary>
public class MonitorServiceTests
{
    private sealed class Rig : IDisposable
    {
        public FakeLocator Locator = new();
        public FakeProcess Process = new();
        public FakeConfigProbe Config = new();
        public FakeClock Clock = new();
        public ListLog Log = new();
        public FakeLauncher Launcher;
        public OneDriveMonitorService Service;

        public Rig(Func<int, bool>? appearsOnAttempt = null, MonitorOptions? options = null, bool running = false)
        {
            Process.Running = running;
            Launcher = new FakeLauncher(Process, appearsOnAttempt);
            Service = new OneDriveMonitorService(Locator, Process, Launcher, Config,
                options ?? new MonitorOptions(), Log, Clock);
        }

        public Task Manual() => Service.CheckNowAsync(CancellationToken.None);
        public MonitorSnapshot Snap => Service.Current;
        public void Dispose() => Service.Dispose();
    }

    // 1
    [Fact]
    public async Task Installed_and_running_is_active_without_launching()
    {
        using var r = new Rig(running: true);
        await r.Manual();

        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Equal(MonitorStatus.Healthy, r.Snap.Status);
        Assert.Equal(ProcessState.Running, r.Snap.Process);
        Assert.Equal(ConfigState.Detected, r.Snap.Config);
        Assert.NotNull(r.Snap.LastCheck);
        Assert.Equal(0, r.Launcher.Starts); // nu reporneste ce ruleaza deja
    }

    // 2 + 3
    [Fact]
    public async Task Installed_but_stopped_is_started_and_returns_to_normal()
    {
        using var r = new Rig(appearsOnAttempt: n => true);
        await r.Manual();

        Assert.Equal(1, r.Launcher.Starts);
        Assert.Equal(@"C:\Fake\OneDrive\OneDrive.exe", r.Launcher.Paths.Single());
        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Contains(r.Log.Lines, l => l.Contains("nu rulează"));
        Assert.Contains(r.Log.Lines, l => l.Contains("proces confirmat"));
        Assert.DoesNotContain(r.Log.Lines, l => l.StartsWith("ERROR"));
    }

    // 4
    [Fact]
    public async Task First_attempt_fails_second_succeeds()
    {
        using var r = new Rig(appearsOnAttempt: n => n == 2);
        await r.Manual();

        Assert.Equal(2, r.Launcher.Starts);
        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Contains(r.Log.Lines, l => l.Contains("Încercarea 2"));
        Assert.Contains(TimeSpan.FromSeconds(30), r.Clock.DelaysCopy()); // pauza dintre incercari
    }

    // 5
    [Fact]
    public async Task Both_attempts_fail_marks_problem()
    {
        using var r = new Rig(appearsOnAttempt: n => false);
        await r.Manual();

        Assert.Equal(2, r.Launcher.Starts); // maximum doua incercari
        Assert.Equal(OneDriveState.Problem, r.Snap.State);
        Assert.Equal(MonitorStatus.Problem, r.Snap.Status);
        Assert.Equal(OneDriveMonitorService.StartFailedMessage, r.Snap.LastProblem);
        Assert.NotNull(r.Snap.LastProblemAt);
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR") && l.Contains("eșuat"));
    }

    [Fact]
    public async Task Launch_call_without_exception_is_not_success_without_the_process()
    {
        // lansarea "reuseste" (fara exceptie), dar procesul nu apare niciodata
        using var r = new Rig(appearsOnAttempt: n => false);
        await r.Manual();
        Assert.Equal(ProcessState.NotRunning, r.Snap.Process);
        Assert.NotEqual(OneDriveState.Active, r.Snap.State);
    }

    // 6
    [Fact]
    public async Task Not_installed_is_unavailable_and_never_launches()
    {
        using var r = new Rig();
        r.Locator.Path = null;
        await r.Manual();

        Assert.Equal(OneDriveState.Unavailable, r.Snap.State);
        Assert.Equal(MonitorStatus.Problem, r.Snap.Status);
        Assert.Equal(ProcessState.NotRunning, r.Snap.Process); // dovedit ca nu ruleaza
        Assert.Equal(0, r.Launcher.Starts);
    }

    // 7, 8, 9
    [Theory]
    [InlineData(ConfigState.Detected, OneDriveState.Active, MonitorStatus.Healthy)]
    [InlineData(ConfigState.Missing, OneDriveState.NeedsSetup, MonitorStatus.Problem)]
    [InlineData(ConfigState.Unknown, OneDriveState.Unknown, MonitorStatus.Unknown)]
    public async Task Config_state_maps_to_the_expected_status(ConfigState config, OneDriveState state, MonitorStatus status)
    {
        using var r = new Rig(running: true);
        r.Config.State = config;
        await r.Manual();

        Assert.Equal(state, r.Snap.State);
        Assert.Equal(status, r.Snap.Status);
        Assert.Equal(config, r.Snap.Config);
        Assert.Equal(ProcessState.Running, r.Snap.Process);
    }

    [Fact]
    public async Task Missing_config_is_recorded_as_last_problem_but_unknown_is_not()
    {
        using var r = new Rig(running: true);
        r.Config.State = ConfigState.Unknown;
        await r.Manual();
        Assert.Null(r.Snap.LastProblem);

        r.Config.State = ConfigState.Missing;
        await r.Manual();
        Assert.Equal(OneDriveMonitorService.NeedsSetupMessage, r.Snap.LastProblem);

        r.Config.State = ConfigState.Detected;
        await r.Manual();
        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Equal(OneDriveMonitorService.NeedsSetupMessage, r.Snap.LastProblem); // istoricul ramane
        Assert.Contains(r.Log.Lines, l => l.Contains("Revenire la funcționare normală"));
    }

    // 10
    [Fact]
    public async Task Disabled_monitoring_does_nothing()
    {
        using var r = new Rig(options: new MonitorOptions { Enabled = false, InitialDelay = TimeSpan.Zero });
        r.Service.Start();
        await r.Manual();
        await Task.Delay(100);

        Assert.False(r.Service.IsAvailable);
        Assert.Equal(OneDriveState.Disabled, r.Snap.State);
        Assert.Equal(MonitorStatus.Disabled, r.Snap.Status);
        Assert.Equal(0, r.Process.Calls);
        Assert.Equal(0, r.Launcher.Starts);
        Assert.Empty(r.Clock.DelaysCopy());
    }

    // 11
    [Fact]
    public async Task Manual_check_does_not_wait_for_the_initial_delay()
    {
        using var r = new Rig(running: true);
        r.Clock.GateLongDelays = true; // bucla automata ramane blocata in asteptarea initiala
        r.Service.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count > 0);
        Assert.Equal(TimeSpan.FromMinutes(2), r.Clock.DelaysCopy()[0]);
        Assert.Equal(0, r.Process.Calls);

        await r.Manual().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, r.Process.Calls);
        Assert.Equal(OneDriveState.Active, r.Snap.State);
    }

    [Fact]
    public void Scheduled_checks_follow_initial_delay_then_interval()
    {
        using var r = new Rig(running: true);
        r.Clock.GateLongDelays = true;
        r.Service.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count == 1);
        Assert.Equal(0, r.Process.Calls);

        r.Clock.ReleaseLongDelay(); // trece "cele 2 minute"
        Wait.Until(() => r.Process.Calls == 1 && r.Clock.DelaysCopy().Count == 2);

        Assert.Equal(TimeSpan.FromMinutes(5), r.Clock.DelaysCopy()[1]);
        Assert.Equal(OneDriveState.Active, r.Snap.State);
    }

    // 12
    [Fact]
    public async Task Concurrent_checks_run_only_once()
    {
        using var r = new Rig(running: true);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var probes = 0;
        r.Process.OnProbe = () =>
        {
            if (Interlocked.Increment(ref probes) == 1) { entered.Set(); release.Wait(5000); }
        };

        var first = r.Manual();
        Assert.True(entered.Wait(5000));
        var second = r.Manual();   // cerut cat timp prima ruleaza
        var scheduled = r.Service.RunScheduledCheckAsync();
        release.Set();
        await Task.WhenAll(first, second, scheduled).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, r.Process.Calls);
        Assert.Equal(1, probes);
    }

    // 13
    [Fact]
    public async Task Dispose_cancels_the_waiting_loop()
    {
        using var r = new Rig(running: true);
        r.Clock.GateLongDelays = true;
        r.Service.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count == 1);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        r.Service.Dispose();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
        Assert.Equal(0, r.Process.Calls);
        Assert.False(r.Service.IsAvailable);
        await r.Manual(); // dupa inchidere nu mai face nimic
        Assert.Equal(0, r.Process.Calls);
    }

    [Fact]
    public async Task Dispose_cancels_a_launch_in_progress_without_reporting_a_problem()
    {
        using var r = new Rig(appearsOnAttempt: n => false);
        r.Clock.GateAllDelays = true; // asteptarea procesului ramane blocata
        var check = r.Manual();
        Wait.Until(() => r.Launcher.Starts == 1 && r.Clock.DelaysCopy().Count >= 1);

        r.Service.Dispose();
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, r.Launcher.Starts); // a doua incercare nu mai are loc
        Assert.NotEqual(OneDriveState.Problem, r.Snap.State);
        Assert.Null(r.Snap.LastProblem);
    }

    // 16
    [Fact]
    public async Task Failed_cycle_triggers_cooldown_for_scheduled_checks_but_not_manual()
    {
        using var r = new Rig(appearsOnAttempt: n => false);
        await r.Manual();
        Assert.Equal(2, r.Launcher.Starts);

        await r.Service.RunScheduledCheckAsync();   // in cooldown
        Assert.Equal(2, r.Launcher.Starts);
        Assert.Equal(OneDriveMonitorService.SuspendedMessage, r.Snap.Message);
        Assert.Equal(OneDriveState.Problem, r.Snap.State);

        r.Clock.Advance(TimeSpan.FromMinutes(16));  // cooldown expirat
        await r.Service.RunScheduledCheckAsync();
        Assert.Equal(4, r.Launcher.Starts);
    }

    [Fact]
    public async Task Manual_check_may_bypass_failure_cooldown()
    {
        using var r = new Rig(appearsOnAttempt: n => false);
        await r.Manual();
        await r.Manual();
        Assert.Equal(4, r.Launcher.Starts);
    }

    [Fact]
    public async Task Hourly_cap_stops_start_close_start_loops()
    {
        using var r = new Rig(appearsOnAttempt: n => true);

        for (var i = 1; i <= 3; i++)
        {
            r.Process.Running = false;          // OneDrive se inchide imediat dupa pornire
            await r.Manual();
            Assert.Equal(i, r.Launcher.Starts);
        }

        r.Process.Running = false;
        await r.Manual();                       // al 4-lea ciclu in aceeasi ora: refuzat
        Assert.Equal(3, r.Launcher.Starts);
        Assert.Equal(OneDriveMonitorService.SuspendedMessage, r.Snap.Message);

        r.Clock.Advance(TimeSpan.FromMinutes(61)); // fereastra de o ora a trecut
        r.Process.Running = false;
        await r.Manual();
        Assert.Equal(4, r.Launcher.Starts);
    }

    [Fact]
    public async Task Launch_exception_counts_as_failed_attempt()
    {
        var process = new FakeProcess();
        var launcher = new FakeLauncher(process, launchOk: n => false);
        var log = new ListLog();
        using var service = new OneDriveMonitorService(new FakeLocator(), process, launcher, new FakeConfigProbe(),
            new MonitorOptions(), log, new FakeClock());

        await service.CheckNowAsync(CancellationToken.None);

        Assert.Equal(2, launcher.Starts);
        Assert.Equal(OneDriveState.Problem, service.Current.State);
        Assert.Contains(log.Lines, l => l.Contains("lansarea a eșuat"));
    }

    [Fact]
    public async Task Unchanged_state_is_not_logged_on_every_check()
    {
        using var r = new Rig(running: true);
        await r.Manual();
        await r.Manual();
        await r.Manual();

        Assert.Single(r.Log.Lines, l => l.Contains("Rezultat verificare"));
    }

    [Fact]
    public async Task Technical_error_yields_unknown_state_and_is_logged()
    {
        using var r = new Rig(running: true);
        r.Process.OnProbe = () => throw new InvalidOperationException("simulat");
        await r.Manual();

        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Equal(OneDriveMonitorService.TechnicalErrorMessage, r.Snap.Message);
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR"));
    }

    [Fact]
    public async Task Changed_is_raised_with_checking_flag_then_final_result()
    {
        using var r = new Rig(running: true);
        var seen = new List<MonitorSnapshot>();
        r.Service.Changed += (_, _) => { lock (seen) seen.Add(r.Service.Current); };

        await r.Manual();

        lock (seen)
        {
            Assert.True(seen.First().IsChecking);
            Assert.False(seen.Last().IsChecking);
            Assert.Equal(OneDriveState.Active, seen.Last().State);
        }
    }
}

public class OptionsAndConfigTests
{
    [Fact]
    public void Options_come_from_config()
    {
        var o = MonitorOptions.FromConfig(new AppConfig { CheckIntervalMinutes = 7, MonitoringEnabled = false, InitialCheckDelaySeconds = 45 });
        Assert.Equal(TimeSpan.FromMinutes(7), o.Interval);
        Assert.Equal(TimeSpan.FromSeconds(45), o.InitialDelay);
        Assert.False(o.Enabled);
    }

    [Fact]
    public void Default_config_matches_required_timings()
    {
        var o = MonitorOptions.FromConfig(new AppConfig());
        Assert.Equal(TimeSpan.FromMinutes(2), o.InitialDelay);
        Assert.Equal(TimeSpan.FromMinutes(5), o.Interval);
        Assert.Equal(TimeSpan.FromSeconds(30), o.LaunchConfirmTimeout);
    }

    [Fact]
    public void Invalid_initial_delay_is_normalized()
    {
        var c = new AppConfig { InitialCheckDelaySeconds = -5 };
        c.Normalize();
        Assert.Equal(120, c.InitialCheckDelaySeconds);
    }
}
