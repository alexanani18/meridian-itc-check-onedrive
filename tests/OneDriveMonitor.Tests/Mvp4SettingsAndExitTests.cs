using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.Startup;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

public class StartupSettingsServiceTests
{
    private sealed class Rig : IDisposable
    {
        public TempDir Dir = new();
        public string Path;
        public ConfigService Config;
        public FakeMonitorControl Control = new();
        public FakeStartup Startup = new();
        public MemoryHistoryStore Store = new();
        public ListLog Log = new();
        public SettingsService Service;

        public Rig()
        {
            Path = System.IO.Path.Combine(Dir.Path, "config.json");
            Config = new ConfigService(Path, Log);
            Config.Load();
            Service = new SettingsService(Config, Control, Control, new HistoryRecorder(Store, Log), Log, Startup);
        }

        public SettingsChange Same() => new(Config.Current.MonitoringEnabled, Config.Current.CheckIntervalMinutes,
            Config.Current.NotificationsEnabled, Config.Current.RemindersEnabled);

        public void Dispose() => Dir.Dispose();
    }

    // 1: activare - config salvata doar dupa confirmare
    [Fact]
    public void Enabling_startup_configures_task_scheduler_first_then_saves_the_preference()
    {
        using var r = new Rig();

        var result = r.Service.Apply(r.Same() with { StartWithWindows = true, CopyToStableLocation = true });

        Assert.True(result.Success);
        Assert.Equal(new[] { "Enable(copy=True,monitoring=True)" }, r.Startup.Calls);
        Assert.True(r.Config.Current.StartWithWindows);
        Assert.True(new ConfigService(r.Path, new ListLog()).Load().StartWithWindows);       // si pe disc
        Assert.Contains(r.Store.Events, e => e.Type == HistoryEventType.StartupEnabled);
    }

    [Fact]
    public void A_refused_task_leaves_the_configuration_untouched_and_reports_the_reason()
    {
        using var r = new Rig();
        r.Startup.EnableResult = StartupResult.Fail("Windows nu a permis ca sarcina să fie creată.");

        var result = r.Service.Apply(r.Same() with { StartWithWindows = true, IntervalMinutes = 30, NotificationsEnabled = false });

        Assert.False(result.Success);
        Assert.Equal("Windows nu a permis ca sarcina să fie creată.", result.Error);
        Assert.False(r.Config.Current.StartWithWindows);
        Assert.Equal(5, r.Config.Current.CheckIntervalMinutes);               // nimic din aceasta salvare nu s-a aplicat
        Assert.True(r.Config.Current.NotificationsEnabled);
        Assert.Empty(r.Control.Calls);
        Assert.DoesNotContain(r.Store.Events, e => e.Type == HistoryEventType.StartupEnabled);
    }

    // 2: dezactivare
    [Fact]
    public void Disabling_startup_removes_the_task_then_saves_the_preference()
    {
        using var r = new Rig();
        r.Service.Apply(r.Same() with { StartWithWindows = true });
        r.Startup.Calls.Clear();

        var result = r.Service.Apply(r.Same() with { StartWithWindows = false });

        Assert.True(result.Success);
        Assert.Equal(new[] { "Disable" }, r.Startup.Calls);
        Assert.False(r.Config.Current.StartWithWindows);
        Assert.Contains(r.Store.Events, e => e.Type == HistoryEventType.StartupDisabled);
    }

    [Fact]
    public void A_failed_removal_keeps_the_preference_enabled()
    {
        using var r = new Rig();
        r.Service.Apply(r.Same() with { StartWithWindows = true });
        r.Startup.DisableResult = StartupResult.Fail("Sarcina nu a putut fi eliminată.");

        var result = r.Service.Apply(r.Same() with { StartWithWindows = false });

        Assert.False(result.Success);
        Assert.True(r.Config.Current.StartWithWindows);
    }

    [Fact]
    public void Nothing_is_done_when_the_effective_state_already_matches()
    {
        using var r = new Rig();
        r.Startup.Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\app.exe");

        Assert.True(r.Service.Apply(r.Same() with { StartWithWindows = true }).Success);
        Assert.Empty(r.Startup.Calls);

        r.Startup.Status = new StartupStatus(StartupState.NotConfigured);
        Assert.True(r.Service.Apply(r.Same() with { StartWithWindows = false }).Success);
        Assert.Empty(r.Startup.Calls);
    }

    // 8: reparare
    [Fact]
    public void A_broken_task_is_repaired_by_enabling_again_and_the_event_says_so()
    {
        using var r = new Rig();
        r.Startup.Status = new StartupStatus(StartupState.NeedsRepair, false, @"C:\lipsa\app.exe", "necesită reparare");

        var result = r.Service.Apply(r.Same() with { StartWithWindows = true });

        Assert.True(result.Success);
        Assert.Single(r.Startup.Calls);
        Assert.Contains(r.Store.Events, e => e.Type == HistoryEventType.StartupEnabled && e.Title.Contains("reparată"));
    }

    // 15: supravegherea urmareste monitorizarea
    [Fact]
    public void Toggling_monitoring_updates_the_supervision_and_a_failure_is_surfaced_not_hidden()
    {
        using var r = new Rig();
        r.Startup.Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\app.exe");

        Assert.True(r.Service.Apply(r.Same() with { MonitoringEnabled = false }).Success);
        Assert.Equal(new[] { "Sync(False)" }, r.Startup.Calls);

        r.Startup.Calls.Clear();
        r.Startup.SyncResult = StartupResult.Fail("Windows a refuzat.");
        var result = r.Service.Apply(r.Same() with { MonitoringEnabled = true });

        Assert.True(result.Success);                                      // monitorizarea a fost activata
        Assert.Contains("supravegherea automată nu a putut fi actualizată", result.Info);
        Assert.True(r.Config.Current.MonitoringEnabled);
    }

    [Fact]
    public void Unchanged_monitoring_does_not_touch_task_scheduler()
    {
        using var r = new Rig();
        r.Startup.Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\app.exe");
        r.Service.Apply(r.Same() with { IntervalMinutes = 10 });
        Assert.Empty(r.Startup.Calls);
    }

    [Fact]
    public void If_the_preference_cannot_be_saved_after_enabling_the_new_task_is_rolled_back()
    {
        using var dir = new TempDir();
        var blocker = Path.Combine(dir.Path, "fisier");
        File.WriteAllText(blocker, "x");
        var config = new ConfigService(Path.Combine(blocker, "config.json"), new ListLog());   // salvarea va esua
        var startup = new FakeStartup();
        var control = new FakeMonitorControl();
        var service = new SettingsService(config, control, control, null, new ListLog(), startup);

        var result = service.Apply(new SettingsChange(true, 5, true, true, StartWithWindows: true));

        Assert.False(result.Success);
        Assert.Contains("nu au putut fi salvate", result.Error);
        Assert.Contains("Disable", startup.Calls);                     // nu ramane o sarcina activa fara preferinta salvata
        Assert.False(config.Current.StartWithWindows);
    }

    [Fact]
    public void Without_a_startup_service_the_startup_preference_is_ignored()
    {
        using var dir = new TempDir();
        var config = new ConfigService(Path.Combine(dir.Path, "c.json"), new ListLog());
        config.Load();
        var control = new FakeMonitorControl();

        var result = new SettingsService(config, control, control, null, new ListLog()).Apply(
            new SettingsChange(true, 5, true, true, StartWithWindows: true));

        Assert.True(result.Success);
        Assert.False(config.Current.StartWithWindows);
    }
}

public class StartupReconcileTests
{
    private static (ConfigService Config, TempDir Dir, MemoryHistoryStore Store, HistoryRecorder History, ListLog Log) Make(string? json = null)
    {
        var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        if (json is not null) File.WriteAllText(path, json);
        var log = new ListLog();
        var config = new ConfigService(path, log);
        config.Load();
        var store = new MemoryHistoryStore();
        return (config, dir, store, new HistoryRecorder(store, log), log);
    }

    [Fact]
    public void Task_scheduler_is_the_source_of_truth_when_the_preference_disagrees()
    {
        var (config, dir, store, history, log) = Make();
        using (dir)
        {
            Program.ReconcileStartup(new FakeStartup { Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\a.exe") }, config, history, log);
            Assert.True(config.Current.StartWithWindows);

            Program.ReconcileStartup(new FakeStartup { Status = new StartupStatus(StartupState.NotConfigured) }, config, history, log);
            Assert.False(config.Current.StartWithWindows);
        }
    }

    // 17: configuratie coruptă
    [Fact]
    public void A_corrupt_config_does_not_hide_a_working_startup_task()
    {
        var (config, dir, _, history, log) = Make("{ stricat");
        using (dir)
        {
            Assert.False(config.Current.StartWithWindows);                         // implicit dupa recuperare
            Assert.Single(Directory.GetFiles(dir.Path, "config.corrupt-*.json"));

            Program.ReconcileStartup(new FakeStartup { Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\a.exe") }, config, history, log);

            Assert.True(config.Current.StartWithWindows);                          // realitatea din Task Scheduler
            Assert.True(new ConfigService(Path.Combine(dir.Path, "config.json"), new ListLog()).Load().StartWithWindows);
        }
    }

    [Fact]
    public void A_problem_is_logged_and_recorded_but_never_silently_repaired()
    {
        var (config, dir, store, history, log) = Make("{\"StartWithWindows\": true}");
        using (dir)
        {
            var startup = new FakeStartup { Status = new StartupStatus(StartupState.NeedsRepair, false, @"C:\lipsa.exe", "Executabilul nu mai există.") };

            Program.ReconcileStartup(startup, config, history, log);

            Assert.True(config.Current.StartWithWindows);                          // preferinta ramane
            Assert.Empty(startup.Calls);                                           // nu se modifica nimic automat
            Assert.Contains(store.Events, e => e.Type == HistoryEventType.StartupProblem);
            Assert.Contains(log.Lines, l => l.StartsWith("WARN") && l.Contains("necesită atenție"));
        }
    }

    [Fact]
    public void Unavailable_task_scheduler_changes_nothing_and_does_not_throw()
    {
        var (config, dir, _, history, log) = Make("{\"StartWithWindows\": true}");
        using (dir)
        {
            var ex = Record.Exception(() => Program.ReconcileStartup(
                new FakeStartup { Status = new StartupStatus(StartupState.Unavailable, Problem: "indisponibil") }, config, history, log));
            Assert.Null(ex);
            Assert.True(config.Current.StartWithWindows);
        }
    }
}

public class StartupSettingsFormTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static (SettingsService Service, FakeStartup Startup, TempDir Dir) Make(bool withStartup = true)
    {
        var dir = new TempDir();
        var config = new ConfigService(Path.Combine(dir.Path, "c.json"), new ListLog());
        config.Load();
        var control = new FakeMonitorControl();
        var startup = withStartup ? new FakeStartup() : null;
        return (new SettingsService(config, control, control, null, new ListLog(), startup), startup!, dir);
    }

    private static List<string> Texts(Control form)
    {
        if (form is Form f && !f.Visible) f.ShowQuietly();      // etichetele ascunse (Visible=false) nu se numara
        return All(form).OfType<Label>().Where(l => l.Visible).Select(l => l.Text).ToList();
    }

    private const string StartupText = "Pornește Meridian OneDrive Monitor odată cu Windows";

    [Fact]
    public void Startup_switch_is_available_and_shows_the_effective_state()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt()))
            {
                var box = All(form).OfType<CheckBox>().Single(c => c.Text == StartupText);
                Assert.True(box.Enabled);

                startup.Status = new StartupStatus(StartupState.NotConfigured);
                form.RefreshStartup();
                Assert.False(box.Checked);
                Assert.Contains("Pornire automată: Dezactivată", Texts(form));
                Assert.Contains("Supraveghere automată: Inactivă", Texts(form));

                startup.Status = new StartupStatus(StartupState.Enabled, true, @"C:\Stabil\MeridianOneDriveMonitor.exe");
                form.RefreshStartup();
                Assert.True(box.Checked);
                Assert.Contains("Pornire automată: Activată", Texts(form));
                Assert.Contains(Texts(form), t => t.StartsWith("Supraveghere automată: Activă"));
                Assert.Contains(@"Executabil: C:\Stabil\MeridianOneDriveMonitor.exe", Texts(form));
                Assert.False(All(form).OfType<Button>().Single(b => b.Text == "Repară pornirea automată").Visible);

                startup.Status = new StartupStatus(StartupState.Enabled, false, @"C:\x\a.exe");
                form.RefreshStartup();
                Assert.Contains(Texts(form), t => t.Contains("Inactivă (monitorizarea OneDrive este dezactivată)"));
            }
        });
    }

    [Fact]
    public void Broken_startup_shows_the_repair_message_and_button()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt()))
            {
                startup.Status = new StartupStatus(StartupState.NeedsRepair, false, @"C:\lipsa\a.exe",
                    "Configurația de pornire automată necesită reparare. Executabilul configurat nu mai există (a fost mutat sau șters).");
                form.RefreshStartup();

                Assert.Contains("Pornire automată: Problemă", Texts(form));
                Assert.Contains(Texts(form), t => t.StartsWith("Configurația de pornire automată necesită reparare."));
                Assert.True(All(form).OfType<Button>().Single(b => b.Text == "Repară pornirea automată").Visible);
            }
        });
    }

    [Fact]
    public void Conflict_and_unavailable_states_are_explained_and_never_shown_as_active()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt()))
            {
                startup.Status = new StartupStatus(StartupState.Conflict, Problem: "Există deja o sarcină numită „X” care nu aparține aplicației.");
                form.RefreshStartup();
                Assert.Contains("Pornire automată: Problemă", Texts(form));
                Assert.Contains(Texts(form), t => t.Contains("nu aparține aplicației"));
                Assert.False(All(form).OfType<CheckBox>().Single(c => c.Text == StartupText).Checked);
                Assert.False(All(form).OfType<Button>().Single(b => b.Text == "Repară pornirea automată").Visible);   // nu se ofera repararea unei sarcini straine

                startup.Status = new StartupStatus(StartupState.Unavailable, Problem: "Task Scheduler nu a putut fi interogat.");
                form.RefreshStartup();
                Assert.DoesNotContain("Pornire automată: Activată", Texts(form));
            }
        });
    }

    // 1 (UI): activare cu intrebare despre locatie
    [Fact]
    public void Enabling_asks_where_to_keep_the_executable_and_passes_the_choice_on()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.NeedsLocationChoice = true;
            var prompt = new FakePrompt { Choice = LocationChoice.CopyToStable };
            using (dir)
            using (var form = new SettingsForm(service, prompt))
            {
                form.RefreshStartup();
                All(form).OfType<CheckBox>().Single(c => c.Text == StartupText).Checked = true;

                Assert.True(form.TrySave());

                Assert.Equal(1, prompt.Asked);
                Assert.Equal(new[] { true }, startup.CopyArgs);
                Assert.Contains("Setările au fost salvate și aplicate.", Texts(form));
                Assert.True(service.Current.StartWithWindows);
            }
        });
    }

    [Fact]
    public void Using_the_current_location_does_not_copy_anything()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.NeedsLocationChoice = true;
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt { Choice = LocationChoice.UseCurrent }))
            {
                form.RefreshStartup();
                All(form).OfType<CheckBox>().Single(c => c.Text == StartupText).Checked = true;
                Assert.True(form.TrySave());
                Assert.Equal(new[] { false }, startup.CopyArgs);
            }
        });
    }

    [Fact]
    public void Cancelling_the_location_question_cancels_enabling_without_any_change()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.NeedsLocationChoice = true;
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt { Choice = LocationChoice.Cancel }))
            {
                form.RefreshStartup();
                var box = All(form).OfType<CheckBox>().Single(c => c.Text == StartupText);
                box.Checked = true;

                Assert.False(form.TrySave());

                Assert.Empty(startup.Calls);
                Assert.False(box.Checked);                                             // nu arata fals "activ"
                Assert.False(service.Current.StartWithWindows);
                Assert.Contains("Activarea pornirii automate a fost anulată.", Texts(form));
            }
        });
    }

    [Fact]
    public void No_question_is_asked_when_already_running_from_the_stable_location()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.NeedsLocationChoice = false;
            var prompt = new FakePrompt();
            using (dir)
            using (var form = new SettingsForm(service, prompt))
            {
                form.RefreshStartup();
                All(form).OfType<CheckBox>().Single(c => c.Text == StartupText).Checked = true;
                Assert.True(form.TrySave());
                Assert.Equal(0, prompt.Asked);
            }
        });
    }

    // erori
    [Fact]
    public void A_refused_task_shows_the_reason_and_the_switch_does_not_stay_on()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.EnableResult = StartupResult.Fail("Windows nu a permis ca sarcina să fie creată (politici de securitate sau drepturi insuficiente). Contactează administratorul.");
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt()))
            {
                form.RefreshStartup();
                var box = All(form).OfType<CheckBox>().Single(c => c.Text == StartupText);
                box.Checked = true;

                Assert.False(form.TrySave());

                var texts = Texts(form);
                Assert.Contains(texts, t => t.Contains("Windows nu a permis"));
                Assert.DoesNotContain(texts, t => t.Contains("salvate și aplicate"));
                Assert.False(box.Checked);                                             // starea efectiva (neconfigurat) este reafisata
                Assert.Contains("Pornire automată: Dezactivată", texts);
                Assert.False(service.Current.StartWithWindows);
            }
        });
    }

    [Fact]
    public void Repair_button_re_enables_the_task_and_reports_success()
    {
        Sta.Run(() =>
        {
            var (service, startup, dir) = Make();
            startup.Status = new StartupStatus(StartupState.NeedsRepair, false, @"C:\lipsa\a.exe", "necesită reparare");
            startup.NeedsLocationChoice = true;
            var prompt = new FakePrompt { Choice = LocationChoice.CopyToStable };
            using (dir)
            using (var form = new SettingsForm(service, prompt))
            {
                form.RefreshStartup();

                Assert.True(form.TryRepair());

                Assert.Equal(1, prompt.Asked);                                         // executabilul s-a mutat: se alege din nou locatia
                Assert.Single(startup.Calls);
                Assert.Contains("Pornire automată: Activată", Texts(form));
                Assert.False(All(form).OfType<Button>().Single(b => b.Text == "Repară pornirea automată").Visible);
            }
        });
    }

    [Fact]
    public void Without_a_startup_service_the_section_is_disabled_and_says_so()
    {
        Sta.Run(() =>
        {
            var (service, _, dir) = Make(withStartup: false);
            using (dir)
            using (var form = new SettingsForm(service, new FakePrompt()))
            {
                Assert.False(All(form).OfType<CheckBox>().Single(c => c.Text == StartupText).Enabled);
                Assert.Contains("Indisponibil în această configurație.", Texts(form));
            }
        });
    }
}

public class ExitBehaviorTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    // 12: dialogul de inchidere
    [Fact]
    public void Exit_dialog_has_the_required_title_buttons_and_never_promises_a_restart_by_default()
    {
        Sta.Run(() =>
        {
            using var dialog = new ConfirmExitDialog();
            var texts = All(dialog).Select(c => c.Text).ToList();

            Assert.Contains("Închide Meridian OneDrive Monitor?", texts);
            Assert.Contains(texts, t => t.StartsWith("Monitorizarea va fi oprită temporar."));
            Assert.DoesNotContain(texts, t => t.Contains("va fi repornită"));
            Assert.Contains("Da, închide", texts);
            Assert.Contains("Anulează", texts);
            Assert.Equal("Anulează", ((Button)dialog.AcceptButton!).Text);
        });
    }

    [Fact]
    public void Exit_dialog_shows_the_message_computed_from_the_real_supervision_state()
    {
        Sta.Run(() =>
        {
            const string message = "Monitorizarea va fi oprită temporar.\n\nPornirea automată este activată: aplicația va fi repornită automat în aproximativ 5 minute.";
            using var dialog = new ConfirmExitDialog(message);
            Assert.Contains(All(dialog).OfType<Label>(), l => l.Text == message);
        });
    }

    [Fact]
    public void User_confirmed_exit_is_marked_as_user_requested_so_a_restart_is_scheduled()
    {
        Sta.Run(() =>
        {
            using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog());
            Assert.Equal(ExitReason.None, ctx.ExitReason);

            ctx.ConfirmExit = () => false;
            ctx.RequestExit();
            Assert.Equal(ExitReason.None, ctx.ExitReason);                         // anulat: nimic de programat

            ctx.ConfirmExit = () => true;
            ctx.RequestExit();
            Assert.Equal(ExitReason.UserRequested, ctx.ExitReason);
        });
    }

    // 24: oprirea Windows
    [Fact]
    public void Windows_logoff_or_shutdown_closes_without_confirmation_and_without_scheduling_a_restart()
    {
        Sta.Run(() =>
        {
            var log = new ListLog();
            using var ctx = new TrayApplicationContext(new FakeMonitor(), log);
            var confirmAsked = false;
            ctx.ConfirmExit = () => { confirmAsked = true; return true; };
            var exited = false;
            ctx.ThreadExit += (_, _) => exited = true;
            ctx.ShowMainWindow();
            var main = ctx.MainWindow!;

            ctx.SimulateSessionEnding();

            Assert.False(confirmAsked);                                            // fara dialog
            Assert.True(exited);
            Assert.Equal(ExitReason.SessionEnding, ctx.ExitReason);                // Program nu programeaza repornirea
            Assert.True(main.IsDisposed || !main.Visible);
            Assert.Contains(log.Lines, l => l.Contains("logoff/shutdown") && !l.StartsWith("ERROR"));    // nu este o problema
        });
    }

    [Fact]
    public void A_session_ending_after_a_user_confirmed_exit_does_not_change_the_reason()
    {
        Sta.Run(() =>
        {
            using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog());
            ctx.ConfirmExit = () => true;
            ctx.RequestExit();
            ctx.SimulateSessionEnding();
            Assert.Equal(ExitReason.UserRequested, ctx.ExitReason);
        });
    }

    // 23: instanta unica + sarcina
    [Fact]
    public void A_second_launch_by_the_scheduler_cannot_start_a_second_monitor()
    {
        var name = @"Local\Meridian.Tests.Task." + Guid.NewGuid().ToString("N");
        Assert.True(SingleInstanceGuard.TryAcquire(name, out var first));
        try
        {
            Assert.False(SingleInstanceGuard.TryAcquire(name, out var second));      // declansatorul periodic lanseaza exe: iese imediat
            Assert.Null(second);
        }
        finally { first!.Dispose(); }

        var xml = TaskDefinition.Build(new TaskSpec(@"PC\u", @"C:\a\app.exe", true, DateTime.Now));
        Assert.Contains("<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>", xml);    // si programatorul evita instantele paralele
        Assert.StartsWith(@"Local\Meridian.OneDriveMonitor.S-", SingleInstanceGuard.DefaultName());
    }
}

public class ScheduledLaunchTests
{
    [Theory]
    [InlineData(new[] { "--scheduled" }, true)]
    [InlineData(new[] { "-ToastActivated", "--SCHEDULED" }, true)]
    [InlineData(new string[0], false)]
    [InlineData(new[] { "-ToastActivated" }, false)]
    public void The_scheduler_argument_is_recognized(string[] args, bool expected) =>
        Assert.Equal(expected, Program.IsScheduledLaunch(args));

    [Fact]
    public void The_task_passes_exactly_the_argument_the_application_recognizes()
    {
        var xml = TaskDefinition.Build(new TaskSpec(@"PC\u", @"C:\a\app.exe", true, DateTime.Now));
        Assert.Contains($"<Arguments>{TaskDefinition.ScheduledArgument}</Arguments>", xml);
        Assert.True(Program.IsScheduledLaunch(new[] { TaskDefinition.ScheduledArgument }));
    }
}
