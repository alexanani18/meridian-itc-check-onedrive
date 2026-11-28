using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

public class SettingsServiceTests
{
    private sealed class Rig : IDisposable
    {
        public TempDir Dir = new();
        public string Path;
        public ConfigService Config;
        public FakeMonitorControl Control = new();
        public MemoryHistoryStore Store = new();
        public ListLog Log = new();
        public SettingsService Service;

        public Rig()
        {
            Path = System.IO.Path.Combine(Dir.Path, "config.json");
            Config = new ConfigService(Path, Log);
            Config.Load();
            Service = new SettingsService(Config, Control, Control, new HistoryRecorder(Store, Log), Log);
        }

        public SettingsChange Same() => new(Config.Current.MonitoringEnabled, Config.Current.CheckIntervalMinutes,
            Config.Current.NotificationsEnabled, Config.Current.RemindersEnabled);

        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void Defaults_match_the_specification()
    {
        var c = new AppConfig();
        Assert.True(c.MonitoringEnabled);
        Assert.Equal(5, c.CheckIntervalMinutes);
        Assert.True(c.NotificationsEnabled);
        Assert.True(c.RemindersEnabled);
        Assert.False(c.StartWithWindows);
        Assert.Equal(new[] { 5, 10, 15, 30 }, AppConfig.IntervalChoices);
    }

    // 28
    [Fact]
    public void Enabling_monitoring_applies_immediately_and_is_recorded()
    {
        using var r = new Rig();
        Assert.True(r.Service.Apply(r.Same() with { MonitoringEnabled = false }).Success);
        r.Control.Calls.Clear();
        r.Control.Starts = r.Control.Stops = 0;

        var result = r.Service.Apply(r.Same() with { MonitoringEnabled = true });

        Assert.True(result.Success);
        Assert.Equal((true, TimeSpan.FromMinutes(5)), r.Control.Calls.Single());
        Assert.Equal(1, r.Control.Starts);
        Assert.Contains(r.Store.Events, e => e.Type == HistoryEventType.MonitoringEnabled);
    }

    // 29
    [Fact]
    public void Disabling_monitoring_applies_immediately_stops_connectivity_and_is_recorded()
    {
        using var r = new Rig();

        var result = r.Service.Apply(r.Same() with { MonitoringEnabled = false });

        Assert.True(result.Success);
        Assert.Equal((false, TimeSpan.FromMinutes(5)), r.Control.Calls.Single());
        Assert.Equal(1, r.Control.Stops);
        Assert.False(r.Config.Current.MonitoringEnabled);
        Assert.Contains(r.Store.Events, e => e.Type == HistoryEventType.MonitoringDisabled);
    }

    // 30
    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(30)]
    public void Allowed_intervals_are_applied(int minutes)
    {
        using var r = new Rig();
        Assert.True(r.Service.Apply(r.Same() with { IntervalMinutes = minutes }).Success);
        Assert.Equal(TimeSpan.FromMinutes(minutes), r.Control.Calls.Single().Interval);
        Assert.Equal(minutes, r.Config.Current.CheckIntervalMinutes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(45)]
    [InlineData(0)]
    [InlineData(-5)]
    public void Intervals_outside_the_list_are_rejected_and_nothing_changes(int minutes)
    {
        using var r = new Rig();

        var result = r.Service.Apply(r.Same() with { IntervalMinutes = minutes });

        Assert.False(result.Success);
        Assert.Empty(r.Control.Calls);
        Assert.Equal(5, r.Config.Current.CheckIntervalMinutes);
    }

    [Fact]
    public void A_non_listed_interval_already_in_the_file_can_be_kept()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, "{\"CheckIntervalMinutes\": 7}");
        var config = new ConfigService(path, new ListLog());
        config.Load();
        var control = new FakeMonitorControl();
        var service = new SettingsService(config, control, control, null, new ListLog());

        var result = service.Apply(new SettingsChange(true, 7, false, true));

        Assert.True(result.Success);
        Assert.Equal(7, config.Current.CheckIntervalMinutes);
        Assert.False(config.Current.NotificationsEnabled);
    }

    // 31 + 32
    [Fact]
    public void Notification_and_reminder_toggles_are_saved_and_visible_to_the_live_config()
    {
        using var r = new Rig();

        Assert.True(r.Service.Apply(r.Same() with { NotificationsEnabled = false, RemindersEnabled = false }).Success);

        Assert.False(r.Config.Current.NotificationsEnabled);
        Assert.False(r.Config.Current.RemindersEnabled);
        Assert.False(new ConfigService(r.Path, new ListLog()).Load().NotificationsEnabled);   // pe disc
    }

    [Fact]
    public void Toggling_notifications_takes_effect_on_the_very_next_observation_without_restart()
    {
        using var r = new EngineRig();
        var control = new FakeMonitorControl();
        using var dir = new TempDir();
        var cfg = new ConfigService(Path.Combine(dir.Path, "c.json"), new ListLog());
        cfg.Load();
        var coordinator = new NotificationCoordinator(
            new NotificationPolicy(new MemoryStateStore(), r.Now.Get, r.Log), r.Toast, r.History, () => cfg.Current, r.Log);
        var settings = new SettingsService(cfg, control, control, null, r.Log);
        var problem = Snapshots.WithIssue(MonitorIssue.NotInstalled);

        settings.Apply(new SettingsChange(true, 5, false, true));
        coordinator.OnSnapshot(problem);
        Assert.Empty(r.Toast.Shown);

        settings.Apply(new SettingsChange(true, 5, true, true));
        coordinator.OnSnapshot(problem);
        Assert.Single(r.Toast.Shown);
    }

    // 33
    [Fact]
    public void Saved_configuration_is_atomic_and_valid_on_disk()
    {
        using var r = new Rig();
        r.Service.Apply(new SettingsChange(false, 15, false, false));

        var text = File.ReadAllText(r.Path);
        Assert.Contains("\"CheckIntervalMinutes\": 15", text);
        Assert.False(File.Exists(r.Path + ".tmp"));
        var reloaded = new ConfigService(r.Path, new ListLog()).Load();
        Assert.False(reloaded.MonitoringEnabled);
        Assert.Equal(15, reloaded.CheckIntervalMinutes);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", text, StringComparison.OrdinalIgnoreCase);
    }

    // 34
    [Fact]
    public void Save_failure_reports_an_error_keeps_the_previous_values_and_applies_nothing()
    {
        using var dir = new TempDir();
        var blocker = Path.Combine(dir.Path, "fisier");
        File.WriteAllText(blocker, "x");                                   // un fisier in locul directorului de configurare
        var log = new ListLog();
        var config = new ConfigService(Path.Combine(blocker, "config.json"), log);
        var control = new FakeMonitorControl();
        var store = new MemoryHistoryStore();
        var service = new SettingsService(config, control, control, new HistoryRecorder(store, log), log);

        var result = service.Apply(new SettingsChange(false, 30, false, false));

        Assert.False(result.Success);
        Assert.Contains("nu au putut fi salvate", result.Error);
        Assert.True(config.Current.MonitoringEnabled);          // valorile precedente raman
        Assert.Equal(5, config.Current.CheckIntervalMinutes);
        Assert.True(config.Current.NotificationsEnabled);
        Assert.Empty(control.Calls);                            // nimic aplicat
        Assert.Equal(0, control.Stops);
        Assert.Empty(store.Events);
        Assert.Contains(log.Lines, l => l.StartsWith("ERROR"));
    }

    [Fact]
    public void Corrupt_existing_config_is_replaced_safely_on_load_and_settings_can_then_be_saved()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, "{ stricat");
        var config = new ConfigService(path, new ListLog());
        config.Load();
        var control = new FakeMonitorControl();

        Assert.True(new SettingsService(config, control, control, null, new ListLog()).Apply(new SettingsChange(true, 10, true, true)).Success);
        Assert.Single(Directory.GetFiles(dir.Path, "config.corrupt-*.json"));
    }

    // 29 + 30 + 35 cu motorul real
    [Fact]
    public async Task Disabling_stops_the_cycle_without_touching_onedrive_and_enabling_restarts_it_without_app_restart()
    {
        using var r = new EngineRig(running: true);
        r.Clock.GateLongDelays = true;
        r.Service.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count == 1);
        r.Clock.ReleaseLongDelay();
        Wait.Until(() => r.Process.Calls == 1 && r.Clock.DelaysCopy().Count == 2);      // prima verificare, apoi asteptare 5 min

        r.Service.Reconfigure(false, TimeSpan.FromMinutes(5));

        Assert.Equal(OneDriveState.Disabled, r.Snap.State);
        Assert.Equal(MonitorStatus.Disabled, r.Snap.Status);
        Assert.False(r.Service.IsAvailable);
        Assert.Null(r.Service.CheckInterval);
        await Task.Delay(100);
        Assert.Equal(1, r.Process.Calls);                    // nicio verificare noua
        Assert.Equal(0, r.Launcher.Starts);                  // nu s-a pornit nimic
        await r.Manual();                                    // "Verifică acum" nu face nimic cat timp este dezactivat
        Assert.Equal(1, r.Process.Calls);

        r.Service.Reconfigure(true, TimeSpan.FromMinutes(5));
        Assert.True(r.Service.IsAvailable);
        Assert.Equal(OneDriveMonitorService.WaitingMessage, r.Snap.Message);
        Wait.Until(() => r.Clock.DelaysCopy().Count == 3);
        Assert.Equal(TimeSpan.FromMinutes(2), r.Clock.DelaysCopy()[2]);                // ciclu controlat: asteptare initiala
        r.Clock.ReleaseLongDelay();
        Wait.Until(() => r.Process.Calls == 2);
        Wait.Until(() => r.Snap.State == OneDriveState.Active);   // rezultatul se publica dupa ce proba a fost apelata (cursa corectata)
    }

    [Fact]
    public async Task Disabling_during_a_check_cancels_it_and_does_not_start_onedrive_or_overwrite_the_disabled_state()
    {
        using var r = new EngineRig(appears: n => false);
        r.Clock.GateAllDelays = true;                         // verificarea ramane in asteptarea procesului
        var check = r.Manual();
        Wait.Until(() => r.Launcher.Starts == 1 && r.Clock.DelaysCopy().Count >= 1);

        r.Service.Reconfigure(false, TimeSpan.FromMinutes(5));
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OneDriveState.Disabled, r.Snap.State);
        Assert.Equal(1, r.Launcher.Starts);                   // a doua incercare nu are loc
        Assert.Empty(r.Toast.Shown);
        Assert.Null(r.Snap.LastProblem);
    }

    [Fact]
    public void Changing_the_interval_reschedules_the_wait_without_a_restart_and_without_an_immediate_check()
    {
        using var r = new EngineRig(running: true);
        r.Clock.GateLongDelays = true;
        r.Service.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count == 1);
        r.Clock.ReleaseLongDelay();
        Wait.Until(() => r.Process.Calls == 1 && r.Clock.DelaysCopy().Count == 2);
        Assert.Equal(TimeSpan.FromMinutes(5), r.Clock.DelaysCopy()[1]);

        r.Service.Reconfigure(true, TimeSpan.FromMinutes(30));

        Wait.Until(() => r.Clock.DelaysCopy().Count == 3);
        Assert.Equal(TimeSpan.FromMinutes(30), r.Clock.DelaysCopy()[2]);   // termenul nou, calculat de la ultima verificare
        Assert.Equal(1, r.Process.Calls);                                  // fara verificare imediata
        Assert.Equal(TimeSpan.FromMinutes(30), r.Service.CheckInterval);
    }

    [Fact]
    public void Starting_with_monitoring_disabled_then_enabling_from_settings_starts_the_loop()
    {
        using var r = new EngineRig(running: true, options: new MonitorOptions { Enabled = false });
        r.Clock.GateLongDelays = true;
        r.Service.Start();
        Thread.Sleep(50);
        Assert.Empty(r.Clock.DelaysCopy());

        r.Service.Reconfigure(true, TimeSpan.FromMinutes(5));

        Wait.Until(() => r.Clock.DelaysCopy().Count == 1);
        Assert.Equal(TimeSpan.FromMinutes(2), r.Clock.DelaysCopy()[0]);
    }
}

public class SettingsFormTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static (SettingsService Service, FakeMonitorControl Control, ConfigService Config, TempDir Dir) Make(bool blocked = false)
    {
        var dir = new TempDir();
        string path;
        if (blocked)
        {
            var blocker = Path.Combine(dir.Path, "fisier");
            File.WriteAllText(blocker, "x");
            path = Path.Combine(blocker, "config.json");
        }
        else path = Path.Combine(dir.Path, "config.json");

        var config = new ConfigService(path, new ListLog());
        if (!blocked) config.Load();
        var control = new FakeMonitorControl();
        return (new SettingsService(config, control, control, null, new ListLog()), control, config, dir);
    }

    [Fact]
    public void Form_shows_current_values_and_the_startup_option_is_disabled_with_a_note()
    {
        Sta.Run(() =>
        {
            var (service, _, _, dir) = Make();
            using (dir)
            using (var form = new SettingsForm(service))
            {
                var checks = All(form).OfType<CheckBox>().ToDictionary(c => c.Text);
                Assert.True(checks["Activează monitorizarea OneDrive"].Checked);
                Assert.True(checks["Afișează notificări pentru probleme"].Checked);
                Assert.True(checks["Reamintește problemele nerezolvate (la 30 de minute)"].Checked);

                var startup = checks["Pornește Meridian OneDrive Monitor odată cu Windows"];   // MVP 4: textul cerut
                Assert.False(startup.Enabled);
                Assert.False(startup.Checked);
                Assert.Contains(All(form).OfType<Label>(), l => l.Text == "Indisponibil în această configurație.");   // MVP 4: fara serviciu de pornire, sectiunea ramane dezactivata

                var items = All(form).OfType<ComboBox>().Single().Items.Cast<object>().Select(i => i.ToString()).ToArray();
                Assert.Equal(new[] { "5 minute", "10 minute", "15 minute", "30 minute" }, items);
                Assert.Equal("5 minute", All(form).OfType<ComboBox>().Single().SelectedItem!.ToString());
            }
        });
    }

    [Fact]
    public void Saving_applies_the_chosen_values_and_reports_success()
    {
        Sta.Run(() =>
        {
            var (service, control, config, dir) = Make();
            using (dir)
            using (var form = new SettingsForm(service))
            {
                var checks = All(form).OfType<CheckBox>().ToDictionary(c => c.Text);
                checks["Afișează notificări pentru probleme"].Checked = false;
                All(form).OfType<ComboBox>().Single().SelectedIndex = 2;   // 15 minute

                Assert.True(form.TrySave());

                Assert.Contains(All(form).OfType<Label>(), l => l.Text == "Setările au fost salvate și aplicate.");
                Assert.Equal(15, config.Current.CheckIntervalMinutes);
                Assert.False(config.Current.NotificationsEnabled);
                Assert.Equal(TimeSpan.FromMinutes(15), control.Calls.Single().Interval);
                Assert.False(checks["Reamintește problemele nerezolvate (la 30 de minute)"].Enabled); // fara notificari, fara reamintiri
            }
        });
    }

    // 34 (UI): nu afisa „Salvat” daca scrierea a esuat
    [Fact]
    public void A_failed_save_never_shows_a_success_message()
    {
        Sta.Run(() =>
        {
            var (service, control, config, dir) = Make(blocked: true);
            using (dir)
            using (var form = new SettingsForm(service))
            {
                All(form).OfType<CheckBox>().First(c => c.Text.StartsWith("Activează")).Checked = false;

                Assert.False(form.TrySave());

                var texts = All(form).OfType<Label>().Select(l => l.Text).ToList();
                Assert.DoesNotContain(texts, t => t.Contains("salvate și aplicate"));
                Assert.Contains(texts, t => t.Contains("nu au putut fi salvate"));
                Assert.True(config.Current.MonitoringEnabled);
                Assert.Empty(control.Calls);
            }
        });
    }
}

public class IntegrationTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static AppServices Services(out TempDir dir, out FakeMonitorControl control)
    {
        dir = new TempDir();
        var config = new ConfigService(Path.Combine(dir.Path, "c.json"), new ListLog());
        config.Load();
        control = new FakeMonitorControl();
        return new AppServices(new MemoryHistoryStore(), new SettingsService(config, control, control, null, new ListLog()));
    }

    // 36
    [Fact]
    public void Main_window_buttons_open_history_and_settings_when_available()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            var actions = new RecordingActions();
            using var form = new MainForm(monitor, actions);
            form.ShowAndActivate();

            var buttons = All(form).OfType<Button>().ToDictionary(b => b.Text);
            Assert.True(buttons["Istoric"].Enabled);
            Assert.True(buttons["Setări"].Enabled);
            buttons["Istoric"].PerformClick();
            buttons["Setări"].PerformClick();

            Assert.Equal(1, actions.History);
            Assert.Equal(1, actions.Settings);
            Assert.DoesNotContain(All(form).OfType<Label>(), l => l.Visible && l.Text.Contains("nu sunt disponibile"));
        });
    }

    [Fact]
    public void Main_window_without_services_keeps_history_and_settings_disabled()
    {
        Sta.Run(() =>
        {
            using var form = new MainForm(new FakeMonitor());
            form.ShowAndActivate();
            var buttons = All(form).OfType<Button>().ToDictionary(b => b.Text);
            Assert.False(buttons["Istoric"].Enabled);
            Assert.False(buttons["Setări"].Enabled);
        });
    }

    // 37
    [Fact]
    public void Tray_menu_opens_history_and_settings_and_follows_a_disabled_monitor()
    {
        Sta.Run(() =>
        {
            var services = Services(out var dir, out _);
            using (dir)
            {
                var monitor = new FakeMonitor();
                using var ctx = new TrayApplicationContext(monitor, new ListLog(), services);
                var items = ctx.Menu.Items.OfType<ToolStripMenuItem>().ToDictionary(i => i.Text!);

                Assert.True(items["Istoric"].Enabled);
                Assert.True(items["Setări"].Enabled);

                ctx.ShowHistory();
                ctx.ShowSettings();
                Assert.NotNull(ctx.HistoryWindow);
                Assert.True(ctx.HistoryWindow!.Visible);
                Assert.True(ctx.SettingsWindow!.Visible);

                var historyBefore = ctx.HistoryWindow;
                ctx.ShowHistory();                                   // reutilizeaza fereastra existenta
                Assert.Same(historyBefore, ctx.HistoryWindow);

                var iconActive = ctx.Tray.Icon;
                monitor.Set(new MonitorSnapshot(MonitorStatus.Disabled, "dezactivat", Snapshots.T, OneDriveState.Disabled,
                    ProcessState.NotApplicable, ConfigState.NotApplicable));
                Assert.NotSame(iconActive, ctx.Tray.Icon);
                Assert.Contains("dezactivată", ctx.Tray.Text);
            }
        });
    }

    // 40
    [Fact]
    public void Confirmed_exit_closes_secondary_windows_and_the_application_stops_cleanly()
    {
        Sta.Run(() =>
        {
            var services = Services(out var dir, out _);
            using (dir)
            {
                using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog(), services);
                var exited = false;
                ctx.ThreadExit += (_, _) => exited = true;
                ctx.ShowMainWindow();
                ctx.ShowHistory();
                ctx.ShowSettings();
                var history = ctx.HistoryWindow!;
                var settings = ctx.SettingsWindow!;

                ctx.ConfirmExit = () => true;
                ctx.RequestExit();

                Assert.True(exited);
                Assert.True(history.IsDisposed);
                Assert.True(settings.IsDisposed);
                Assert.True(ctx.MainWindow!.IsDisposed);
            }
        });
    }

    [Fact]
    public void Cancelled_exit_keeps_every_window_and_service_alive()
    {
        Sta.Run(() =>
        {
            var services = Services(out var dir, out _);
            using (dir)
            {
                using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog(), services);
                ctx.ShowHistory();
                ctx.ConfirmExit = () => false;
                ctx.RequestExit();
                Assert.False(ctx.HistoryWindow!.IsDisposed);
            }
        });
    }

    [Fact]
    public void All_background_services_stop_promptly_on_shutdown()
    {
        var clock = new FakeClock { GateLongDelays = true };
        using var r = new EngineRig(running: true);
        r.Clock.GateLongDelays = true;
        var probe = new FakeProbe();
        var connectivity = new ConnectivityMonitor(probe, clock, new ListLog());
        var queue = new BackgroundQueue(r.Log);

        r.Service.Start();
        connectivity.Start();
        Wait.Until(() => r.Clock.DelaysCopy().Count == 1 && clock.DelaysCopy().Count == 1);
        queue.Enqueue(() => { });

        var sw = System.Diagnostics.Stopwatch.StartNew();
        connectivity.Stop();
        r.Service.Dispose();
        queue.Dispose();
        connectivity.Dispose();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
        Assert.Equal(0, probe.Calls);
        Assert.Equal(0, r.Process.Calls);
    }

    // 38
    [Fact]
    public async Task A_throwing_toast_service_never_stops_the_monitoring_engine()
    {
        using var r = new EngineRig(appears: n => false);
        r.Toast.Throw = new InvalidOperationException("Toast indisponibil (simulat)");

        await r.Manual();
        r.Toast.Throw = null;
        r.Process.Running = true;       // OneDrive porneste ulterior
        await r.Manual();

        Assert.Equal(OneDriveState.Active, r.Snap.State);          // motorul a continuat
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR") && l.Contains("notificării"));
    }

    [Fact]
    public async Task Full_scenario_problem_reminder_resolution_and_return()
    {
        using var r = new EngineRig(appears: n => false);

        await r.Manual();                                       // eroare confirmata -> notificare
        Assert.Single(r.Toast.Shown);

        r.Now.Advance(TimeSpan.FromMinutes(35));
        await r.Manual();                                       // persista -> reamintire
        Assert.Equal(2, r.Toast.Shown.Count);
        Assert.True(r.Toast.Shown[1].IsReminder);

        r.Process.Running = true;                               // utilizatorul a pornit OneDrive
        await r.Manual();
        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Equal(2, r.Toast.Shown.Count);                   // rezolvarea nu deranjeaza
        Assert.Contains(HistoryEventType.IssueResolved, r.Types);

        r.Process.Running = false;
        r.Now.Advance(TimeSpan.FromMinutes(1));
        await r.Manual();                                       // reapare dupa rezolvare -> problema noua
        Assert.Equal(3, r.Toast.Shown.Count);
        Assert.False(r.Toast.Shown[2].IsReminder);
    }

    private sealed class RecordingActions : IFormActions
    {
        public int History, Settings;
        public void ShowHistory() => History++;
        public void ShowSettings() => Settings++;
    }
}
