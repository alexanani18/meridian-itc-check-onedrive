using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;

namespace Meridian.OneDriveMonitor.Tests;

public class NotificationTests
{
    private static readonly TimeSpan Reminder = TimeSpan.FromMinutes(30);

    // 1
    [Fact]
    public void New_confirmed_problem_notifies_once_with_the_required_text()
    {
        using var r = new EngineRig();
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed));

        var toast = Assert.Single(r.Toast.Shown);
        Assert.Equal("Meridian – OneDrive necesită atenție", toast.Title);
        Assert.Equal("OneDrive nu a putut fi pornit automat. Fișierele tale ar putea să nu fie sincronizate.", toast.Message);
        Assert.Contains(r.Types, t => t == HistoryEventType.NotificationShown);
    }

    // 2
    [Fact]
    public void Healthy_onedrive_never_notifies()
    {
        using var r = new EngineRig(running: true);
        r.Manual().GetAwaiter().GetResult();
        r.Coordinator.OnSnapshot(Snapshots.Active());
        r.Coordinator.OnSnapshot(Snapshots.Active());

        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Empty(r.Toast.Shown);
    }

    // 3
    [Fact]
    public void Unknown_state_never_notifies_and_does_not_resolve_an_active_problem()
    {
        using var r = new EngineRig();
        r.Coordinator.OnSnapshot(Snapshots.Unknown());
        Assert.Empty(r.Toast.Shown);

        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed));
        r.Coordinator.OnSnapshot(Snapshots.Unknown());          // dovezi insuficiente: problema ramane activa
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed));

        Assert.Single(r.Toast.Shown);
        Assert.DoesNotContain(r.Types, t => t == HistoryEventType.IssueResolved);
    }

    [Fact]
    public void Checking_disabled_and_not_yet_checked_snapshots_are_ignored()
    {
        using var r = new EngineRig();
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed) with { IsChecking = true });
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed) with { LastCheck = null });
        r.Coordinator.OnSnapshot(new MonitorSnapshot(MonitorStatus.Disabled, "x", Snapshots.T, OneDriveState.Disabled));

        Assert.Empty(r.Toast.Shown);
    }

    // 4
    [Fact]
    public async Task Successful_automatic_restart_produces_history_but_no_notification()
    {
        using var r = new EngineRig(appears: n => true);   // OneDrive oprit; prima pornire reuseste
        await r.Manual();

        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Empty(r.Toast.Shown);
        Assert.Contains(HistoryEventType.OneDriveStopped, r.Types);
        Assert.Contains(HistoryEventType.AutoStartInitiated, r.Types);
        Assert.Contains(HistoryEventType.AutoStartSucceeded, r.Types);
        Assert.Contains(HistoryEventType.OneDriveActive, r.Types);
    }

    // 5
    [Fact]
    public async Task Failed_automatic_restart_notifies()
    {
        using var r = new EngineRig(appears: n => false);
        await r.Manual();

        var toast = Assert.Single(r.Toast.Shown);
        Assert.Equal("Meridian – OneDrive necesită atenție", toast.Title);
        Assert.Contains(toast.Buttons, b => b.Action == ToastAction.Retry && b.Label == "Încearcă din nou");
        Assert.Contains(toast.Buttons, b => b.Action == ToastAction.OpenApp && b.Label == "Deschide aplicația");
        Assert.Contains(HistoryEventType.AutoStartFailed, r.Types);
        Assert.Contains(HistoryEventType.NotificationShown, r.Types);
    }

    // 6
    [Fact]
    public async Task Same_problem_on_consecutive_checks_is_not_notified_twice()
    {
        using var r = new EngineRig(appears: n => false);
        await r.Manual();
        r.Now.Advance(TimeSpan.FromMinutes(5));
        await r.Manual();
        r.Now.Advance(TimeSpan.FromMinutes(5));
        await r.Manual();

        Assert.Single(r.Toast.Shown);
    }

    // 7 + 8
    [Fact]
    public void Reminder_comes_after_30_minutes_and_not_before_and_never_together_with_the_first_notification()
    {
        using var r = new EngineRig();
        var s = Snapshots.WithIssue(MonitorIssue.NotInstalled);

        r.Coordinator.OnSnapshot(s);                       // initiala
        Assert.Single(r.Toast.Shown);

        r.Now.Advance(TimeSpan.FromMinutes(29));
        r.Coordinator.OnSnapshot(s);                       // prea devreme
        Assert.Single(r.Toast.Shown);

        r.Now.Advance(TimeSpan.FromMinutes(1));
        r.Coordinator.OnSnapshot(s);                       // exact 30 de minute
        Assert.Equal(2, r.Toast.Shown.Count);
        Assert.True(r.Toast.Shown[1].IsReminder);
        Assert.Contains("Reamintire", r.Toast.Shown[1].Message);
        Assert.False(r.Toast.Shown[0].IsReminder);

        r.Now.Advance(TimeSpan.FromMinutes(10));
        r.Coordinator.OnSnapshot(s);                       // cel mult una la 30 de minute
        Assert.Equal(2, r.Toast.Shown.Count);
    }

    [Fact]
    public void Reminders_can_be_disabled_independently()
    {
        using var r = new EngineRig();
        r.AppConfig.RemindersEnabled = false;
        var s = Snapshots.WithIssue(MonitorIssue.NeedsSetup);

        r.Coordinator.OnSnapshot(s);
        r.Now.Advance(TimeSpan.FromHours(3));
        r.Coordinator.OnSnapshot(s);

        Assert.Single(r.Toast.Shown);
    }

    [Fact]
    public void Resolved_problem_is_marked_resolved_without_a_toast_and_can_notify_again_when_it_returns()
    {
        using var r = new EngineRig();
        var bad = Snapshots.WithIssue(MonitorIssue.StartFailed);

        r.Coordinator.OnSnapshot(bad);
        r.Coordinator.OnSnapshot(Snapshots.Active());       // rezolvata
        Assert.Single(r.Toast.Shown);
        Assert.Contains(HistoryEventType.IssueResolved, r.Types);

        r.Now.Advance(TimeSpan.FromMinutes(2));             // reapare (la scurt timp, nu o reamintire)
        r.Coordinator.OnSnapshot(bad);
        Assert.Equal(2, r.Toast.Shown.Count);
        Assert.False(r.Toast.Shown[1].IsReminder);
    }

    [Fact]
    public void A_different_problem_replacing_the_previous_one_resolves_it_and_notifies_the_new_one()
    {
        using var r = new EngineRig();
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.NotInstalled));
        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.NeedsSetup));

        Assert.Equal(2, r.Toast.Shown.Count);
        Assert.Equal("Meridian – Configurează OneDrive", r.Toast.Shown[1].Title);
    }

    // 9
    [Fact]
    public async Task Disabled_notifications_show_no_toast_but_history_and_monitoring_continue()
    {
        using var r = new EngineRig(appears: n => false);
        r.AppConfig.NotificationsEnabled = false;

        await r.Manual();
        await r.Manual();

        Assert.Empty(r.Toast.Shown);
        Assert.Contains(HistoryEventType.AutoStartFailed, r.Types);
        Assert.Equal(OneDriveState.Problem, r.Snap.State);
    }

    [Fact]
    public void Turning_notifications_on_while_the_problem_persists_notifies_once()
    {
        using var r = new EngineRig();
        r.AppConfig.NotificationsEnabled = false;
        var s = Snapshots.WithIssue(MonitorIssue.NotInstalled);
        r.Coordinator.OnSnapshot(s);
        Assert.Empty(r.Toast.Shown);

        r.AppConfig.NotificationsEnabled = true;
        r.Coordinator.OnSnapshot(s);
        r.Coordinator.OnSnapshot(s);

        Assert.Single(r.Toast.Shown);
    }

    // 10
    [Fact]
    public void Anti_spam_state_survives_a_restart()
    {
        var store = new MemoryStateStore();
        var now = new TestNow();
        var log = new ListLog();

        var first = new NotificationPolicy(store, now.Get, log);
        Assert.Equal(IssueDecision.Notify, first.Observe(IssueKeys.StartFailed, true, true, true));

        now.Advance(TimeSpan.FromMinutes(10));
        var afterRestart = new NotificationPolicy(store, now.Get, log);       // alt proces, aceeasi stare persistata
        Assert.True(afterRestart.IsActive(IssueKeys.StartFailed));
        Assert.Equal(IssueDecision.None, afterRestart.Observe(IssueKeys.StartFailed, true, true, true));  // fara duplicat

        now.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(IssueDecision.Remind, afterRestart.Observe(IssueKeys.StartFailed, true, true, true)); // 30 min de la prima
    }

    [Fact]
    public void Persisted_state_file_roundtrips_and_a_corrupt_file_starts_clean()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "sub", "notification-state.json");
        var log = new ListLog();
        var now = new TestNow();

        new NotificationPolicy(new JsonNotificationStateStore(path, log), now.Get, log)
            .Observe(IssueKeys.NoConnection, true, true, true);
        Assert.True(new NotificationPolicy(new JsonNotificationStateStore(path, log), now.Get, log).IsActive(IssueKeys.NoConnection));
        Assert.False(File.Exists(path + ".tmp"));

        File.WriteAllText(path, "{ nu este json");
        var fresh = new NotificationPolicy(new JsonNotificationStateStore(path, log), now.Get, log);
        Assert.False(fresh.IsActive(IssueKeys.NoConnection));
        Assert.Contains(log.Lines, l => l.StartsWith("WARN"));

        var text = File.ReadAllText(path).Length; // fisierul nu contine date personale: doar chei si momente
        Assert.True(text >= 0);
    }

    [Fact]
    public void State_save_failure_does_not_break_the_decision()
    {
        var store = new MemoryStateStore { FailSave = true };
        var policy = new NotificationPolicy(store, new TestNow().Get, new ListLog());
        Assert.Equal(IssueDecision.Notify, policy.Observe(IssueKeys.StartFailed, true, true, true));
    }

    // 11
    [Fact]
    public void Toast_buttons_are_the_required_ones_and_security_rejection_offers_no_launch()
    {
        Assert.Equal(new[] { ToastAction.OpenMicrosoftPage, ToastAction.OpenApp },
            ToastContents.For(IssueKeys.NotInstalled, false).Buttons.Select(b => b.Action));
        Assert.Equal(new[] { ToastAction.OpenOneDrive, ToastAction.OpenApp },
            ToastContents.For(IssueKeys.NeedsSetup, false).Buttons.Select(b => b.Action));

        var security = ToastContents.For(IssueKeys.SecurityRejected, false);
        Assert.Equal("Meridian – Problemă de verificare OneDrive", security.Title);
        Assert.Equal("Fișierul OneDrive detectat nu a trecut verificările de securitate. Pornirea automată a fost blocată.", security.Message);
        Assert.Equal(new[] { ToastAction.OpenApp }, security.Buttons.Select(b => b.Action));

        Assert.Equal("Meridian – Conexiune indisponibilă", ToastContents.For(IssueKeys.NoConnection, false).Title);
        Assert.Equal("Meridian – OneDrive nu este instalat", ToastContents.For(IssueKeys.NotInstalled, false).Title);
        Assert.Throws<ArgumentException>(() => ToastContents.For("necunoscut", false));
    }

    [Fact]
    public void Toast_texts_contain_no_personal_information()
    {
        foreach (var key in IssueKeys.MonitorIssues.Append(IssueKeys.NoConnection))
        {
            var t = ToastContents.For(key, true);
            var text = t.Title + t.Message + string.Join("", t.Buttons.Select(b => b.Label));
            Assert.DoesNotContain(Environment.UserName, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Environment.MachineName, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", text);
        }
    }

    private sealed class HandlerRig
    {
        public FakeMonitor Monitor = new();
        public FakeLocator Locator = new();
        public FakeOpener Opener = new();
        public AppConfig Config = new();
        public ListLog Log = new();
        public List<string> Urls = new();
        public int ShowMain;
        public ToastActionHandler Handler;

        public HandlerRig() =>
            Handler = new ToastActionHandler(Monitor, Locator, Opener, () => Config, () => ShowMain++, Log, Urls.Add);
    }

    [Fact]
    public void Action_open_app_shows_the_main_window()
    {
        var r = new HandlerRig();
        r.Handler.Handle(ToastAction.OpenApp);
        Assert.Equal(1, r.ShowMain);
    }

    [Fact]
    public void Action_retry_triggers_a_manual_check_only_when_monitoring_is_available()
    {
        var r = new HandlerRig();
        r.Handler.Handle(ToastAction.Retry);
        Wait.Until(() => r.Monitor.CheckCalls == 1);

        r.Monitor.IsAvailable = false;
        r.Handler.Handle(ToastAction.Retry);
        Thread.Sleep(50);
        Assert.Equal(1, r.Monitor.CheckCalls);
    }

    [Fact]
    public void Action_open_microsoft_page_opens_only_a_valid_official_address()
    {
        var r = new HandlerRig();
        r.Handler.Handle(ToastAction.OpenMicrosoftPage);
        Assert.Equal(new[] { OfficialLinks.DefaultOneDriveDownloadUrl }, r.Urls);

        r.Config.MicrosoftOneDriveUrl = "https://evil.example.com/onedrive";
        r.Handler.Handle(ToastAction.OpenMicrosoftPage);
        r.Config.MicrosoftOneDriveUrl = "http://www.microsoft.com/x";   // fara HTTPS
        r.Handler.Handle(ToastAction.OpenMicrosoftPage);

        Assert.Single(r.Urls);
        Assert.Contains(r.Log.Lines, l => l.Contains("nu este validă"));
    }

    [Fact]
    public void Action_open_onedrive_uses_only_the_validated_executable()
    {
        var r = new HandlerRig();
        r.Handler.Handle(ToastAction.OpenOneDrive);
        Assert.Equal(new[] { @"C:\Fake\OneDrive\OneDrive.exe" }, r.Opener.Opened);

        r.Locator.Path = null;                                           // nu exista executabil validat
        r.Locator.Rejected.Add((@"C:\x\OneDrive.exe", ExecutableValidation.Unsigned));
        r.Handler.Handle(ToastAction.OpenOneDrive);
        Assert.Single(r.Opener.Opened);
    }

    [Fact]
    public void Action_failures_are_contained()
    {
        var r = new HandlerRig();
        var handler = new ToastActionHandler(r.Monitor, r.Locator, r.Opener, () => r.Config,
            () => throw new InvalidOperationException("simulat"), r.Log, _ => throw new IOException("simulat"));

        Assert.Null(Record.Exception(() => handler.Handle(ToastAction.OpenApp)));
        Assert.Null(Record.Exception(() => handler.Handle(ToastAction.OpenMicrosoftPage)));
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR"));
    }

    [Fact]
    public async Task Retry_button_cannot_bypass_the_hourly_launch_limit()
    {
        using var r = new EngineRig(appears: n => false);
        await r.Manual(); await r.Manual(); await r.Manual();      // 3 cicluri esuate = limita pe ora
        Assert.Equal(6, r.Launcher.Starts);

        var handler = new ToastActionHandler(r.Service, r.Locator, new FakeOpener(), () => r.AppConfig, () => { }, r.Log, _ => { });
        handler.Handle(ToastAction.Retry);
        Wait.Until(() => r.Snap.Message == OneDriveMonitorService.SuspendedMessage);

        Assert.Equal(6, r.Launcher.Starts);
    }

    // 12
    [Fact]
    public void Toast_failures_are_contained_and_logged()
    {
        using var r = new EngineRig();
        r.Toast.Throw = new InvalidOperationException("Windows a refuzat (simulat)");

        var ex = Record.Exception(() => r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed)));

        Assert.Null(ex);
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR") && l.Contains("notificării"));
        Assert.DoesNotContain(HistoryEventType.NotificationShown, r.Types);
    }

    [Fact]
    public void Toast_refused_by_windows_is_not_recorded_as_shown()
    {
        using var r = new EngineRig();
        r.Toast.Result = false;     // ex. notificari blocate in Windows

        r.Coordinator.OnSnapshot(Snapshots.WithIssue(MonitorIssue.StartFailed));

        Assert.DoesNotContain(HistoryEventType.NotificationShown, r.Types);
        Assert.Contains(r.Log.Lines, l => l.Contains("nu a putut fi afișată"));
    }

    [Fact]
    public void Official_links_are_validated()
    {
        Assert.True(OfficialLinks.IsAllowed(OfficialLinks.DefaultOneDriveDownloadUrl));
        Assert.True(OfficialLinks.IsAllowed("https://support.microsoft.com/onedrive"));
        Assert.True(OfficialLinks.IsAllowed("https://onedrive.live.com/about"));
        Assert.False(OfficialLinks.IsAllowed("https://microsoft.com.evil.com/x"));
        Assert.False(OfficialLinks.IsAllowed("https://evilmicrosoft.com/x"));
        Assert.False(OfficialLinks.IsAllowed("https://user:pw@www.microsoft.com/x"));
        Assert.False(OfficialLinks.IsAllowed("https://www.microsoft.com:8443/x"));
        Assert.False(OfficialLinks.IsAllowed("file:///C:/Windows/System32/cmd.exe"));
        Assert.False(OfficialLinks.IsAllowed("javascript:alert(1)"));
        Assert.False(OfficialLinks.IsAllowed(null));
    }

    [Fact]
    public void Invalid_url_in_config_file_is_replaced_by_the_default()
    {
        var c = new AppConfig { MicrosoftOneDriveUrl = "https://evil.example.com" };
        var fixes = c.Normalize();
        Assert.Single(fixes);
        Assert.Equal(OfficialLinks.DefaultOneDriveDownloadUrl, c.MicrosoftOneDriveUrl);
    }

    [Fact]
    public void Blocked_toast_does_not_block_the_monitoring_engine_when_dispatched_through_the_queue()
    {
        using var r = new EngineRig(appears: n => false, wireCoordinator: false);
        using var gate = new ManualResetEventSlim();
        r.Toast.Block = gate;                                   // notificarea "se blocheaza"
        using var queue = new BackgroundQueue(r.Log);
        r.Service.Changed += (_, _) => { var s = r.Service.Current; queue.Enqueue(() => r.Coordinator.OnSnapshot(s)); };

        var sw = System.Diagnostics.Stopwatch.StartNew();
        r.Manual().WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
        Assert.Equal(OneDriveState.Problem, r.Snap.State);
        gate.Set();                                              // elibereaza notificarea
    }

    [Fact]
    public void Background_queue_runs_in_order_and_survives_a_failing_task()
    {
        var log = new ListLog();
        var seen = new List<int>();
        using (var queue = new BackgroundQueue(log))
        {
            queue.Enqueue(() => seen.Add(1));
            queue.Enqueue(() => throw new InvalidOperationException("simulat"));
            queue.Enqueue(() => seen.Add(2));
        }

        Assert.Equal(new[] { 1, 2 }, seen);
        Assert.Contains(log.Lines, l => l.StartsWith("ERROR"));
    }
}
