using System.Diagnostics;
using System.Reflection;
using System.Xml.Linq;
using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.Diagnostics;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.Startup;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

internal static class Repo
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MeridianOneDriveMonitor.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Rădăcina depozitului nu a fost găsită.");
    }

    public static string Path_(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public static IEnumerable<string> SourceFiles(string folder, string pattern = "*.cs") =>
        Directory.EnumerateFiles(Path_(folder), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
}

// ---------------------------------------------------------------- Diagnostic

public class DiagnosticsServiceTests
{
    private const string Profile = @"C:\Users\Maria.Popescu";

    private static DiagnosticsService Build(FakeMonitor monitor, AppConfig? config = null,
        StartupStatus? startup = null, WindowsNotificationState windows = WindowsNotificationState.Enabled,
        Func<StartupStatus>? startupFn = null, Func<WindowsNotificationState>? windowsFn = null)
    {
        config ??= new AppConfig();
        startup ??= new StartupStatus(StartupState.NotConfigured);
        return new DiagnosticsService(monitor, () => config, startupFn ?? (() => startup), windowsFn ?? (() => windows),
            () => Profile + @"\AppData\Local\Meridian-ITC\OneDriveMonitor\App\MeridianOneDriveMonitor.exe",
            Profile + @"\AppData\Local\Meridian-ITC\OneDriveMonitor\Logs", Profile);
    }

    // 8: versiunea afisata este cea din metadatele executabilului
    [Fact]
    public void Version_is_the_centralized_1_0_0_everywhere()
    {
        var csproj = XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "OneDriveMonitor.csproj"));
        var declared = csproj.Descendants("Version").Single().Value;

        Assert.Equal("1.0.0", declared);
        Assert.Equal(declared, AppInfo.Version);
        var assembly = typeof(AppInfo).Assembly;
        Assert.Equal(new Version(1, 0, 0, 0), assembly.GetName().Version);
        Assert.Equal("1.0.0.0", assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()!.Version);
        Assert.Equal(declared, Build(new FakeMonitor()).Collect()[DiagnosticsService.LabelVersion]);

        foreach (var doc in Directory.EnumerateFiles(Repo.Path_("docs"), "*.md"))
        {
            var text = File.ReadAllText(doc);
            Assert.DoesNotContain("0.1.0", text);
            Assert.Contains(declared, text);       // fiecare document poarta versiunea curenta
        }
    }

    // 9 + 10
    [Fact]
    public void Real_states_are_shown_for_an_active_onedrive()
    {
        var monitor = new FakeMonitor();
        monitor.Set(Snapshots.Active());

        var report = Build(monitor).Collect();

        Assert.Equal("Meridian OneDrive Monitor", report[DiagnosticsService.LabelApp]);
        Assert.Equal("Activată", report[DiagnosticsService.LabelMonitoring]);
        Assert.Equal("Activ", report[DiagnosticsService.LabelOneDrive]);
        Assert.Equal("Detectată", report[DiagnosticsService.LabelOneDriveConfig]);
        Assert.Equal("Neverificată", report[DiagnosticsService.LabelSync]);
        Assert.Equal(Snapshots.T.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss"), report[DiagnosticsService.LabelLastCheck]);
    }

    [Theory]
    [InlineData(MonitorIssue.StartFailed, "Problemă", "Necunoscută")]
    [InlineData(MonitorIssue.NotInstalled, "Problemă", "Necunoscută")]
    [InlineData(MonitorIssue.NeedsSetup, "Problemă", "Lipsă")]
    [InlineData(MonitorIssue.SecurityRejected, "Problemă", "Necunoscută")]
    public void Problems_are_shown_as_problems(MonitorIssue issue, string onedrive, string config)
    {
        var monitor = new FakeMonitor();
        monitor.Set(Snapshots.WithIssue(issue));

        var report = Build(monitor).Collect();

        Assert.Equal(onedrive, report[DiagnosticsService.LabelOneDrive]);
        Assert.Equal(config, report[DiagnosticsService.LabelOneDriveConfig]);
        Assert.Equal("Neverificată", report[DiagnosticsService.LabelSync]);   // niciodata „sincronizat”
    }

    [Fact]
    public void Unknown_state_and_no_check_yet_are_reported_honestly()
    {
        var monitor = new FakeMonitor(); // stare initiala: necunoscut, fara verificare

        var report = Build(monitor).Collect();

        Assert.Equal("Necunoscut", report[DiagnosticsService.LabelOneDrive]);
        Assert.Equal("Necunoscută", report[DiagnosticsService.LabelOneDriveConfig]);
        Assert.Equal("Niciodată", report[DiagnosticsService.LabelLastCheck]);
    }

    // 25: monitorizare dezactivata
    [Fact]
    public void Disabled_monitoring_reports_no_onedrive_state()
    {
        var monitor = new FakeMonitor { IsAvailable = false };
        monitor.Set(new MonitorSnapshot(MonitorStatus.Disabled, "x", null, OneDriveState.Disabled, ProcessState.NotApplicable, ConfigState.NotApplicable));

        var report = Build(monitor, new AppConfig { MonitoringEnabled = false }).Collect();

        Assert.Equal("Dezactivată", report[DiagnosticsService.LabelMonitoring]);
        Assert.StartsWith("Necunoscut", report[DiagnosticsService.LabelOneDrive]);
    }

    // 11 + 24: starea pornirii
    [Theory]
    [InlineData(StartupState.Enabled, true, "Activată", "Activă")]
    [InlineData(StartupState.Enabled, false, "Activată", "Inactivă")]
    [InlineData(StartupState.NotConfigured, false, "Dezactivată", "Inactivă")]
    [InlineData(StartupState.NeedsRepair, false, "Problemă", "Problemă")]
    [InlineData(StartupState.Conflict, false, "Problemă", "Problemă")]
    [InlineData(StartupState.Unavailable, false, "Problemă", "Problemă")]
    public void Startup_and_supervision_follow_the_effective_task_scheduler_state(StartupState state, bool supervision, string startup, string supervisionText)
    {
        var report = Build(new FakeMonitor(), startup: new StartupStatus(state, supervision)).Collect();

        Assert.Equal(startup, report[DiagnosticsService.LabelStartup]);
        Assert.Equal(supervisionText, report[DiagnosticsService.LabelSupervision]);
    }

    [Fact]
    public void A_failing_task_scheduler_read_never_breaks_the_diagnostic()
    {
        var report = Build(new FakeMonitor(), startupFn: () => throw new InvalidOperationException("simulat")).Collect();

        Assert.Equal("Problemă", report[DiagnosticsService.LabelStartup]);
        Assert.Equal("Problemă", report[DiagnosticsService.LabelSupervision]);
    }

    // 12 + 29/30/31
    [Fact]
    public void Notifications_are_enabled_disabled_or_blocked_by_windows()
    {
        Assert.Equal("Activate", Build(new FakeMonitor()).Collect()[DiagnosticsService.LabelNotifications]);
        Assert.Equal("Dezactivate", Build(new FakeMonitor(), new AppConfig { NotificationsEnabled = false }).Collect()[DiagnosticsService.LabelNotifications]);
        Assert.Equal("Blocate de Windows",
            Build(new FakeMonitor(), windows: WindowsNotificationState.Blocked).Collect()[DiagnosticsService.LabelNotifications]);
        Assert.Equal("Activate",
            Build(new FakeMonitor(), windowsFn: () => throw new InvalidOperationException()).Collect()[DiagnosticsService.LabelNotifications]);
    }

    // 14: anonimizare
    [Theory]
    [InlineData(@"C:\Users\Maria.Popescu\AppData\Local\x.exe", @"%USERPROFILE%\AppData\Local\x.exe")]
    [InlineData(@"c:\users\maria.popescu\Logs", @"%USERPROFILE%\Logs")]
    [InlineData(@"D:\Backup\Users\Altcineva\Desktop", @"D:\Backup\Users\<utilizator>\Desktop")]
    [InlineData(@"C:\Program Files\App\app.exe", @"C:\Program Files\App\app.exe")]
    public void Paths_never_reveal_the_user_name(string input, string expected) =>
        Assert.Equal(expected, DiagnosticsService.AnonymizePath(input, Profile));

    [Fact]
    public void Profile_outside_the_users_folder_is_also_anonymized()
    {
        Assert.Equal(@"%USERPROFILE%\Logs", DiagnosticsService.AnonymizePath(@"D:\Profiluri\ion.vasile\Logs", @"D:\Profiluri\ion.vasile"));
        Assert.Equal("fara cale", DiagnosticsService.AnonymizePath("fara cale", null));
    }

    // 13 + 35: rezumatul pentru suport
    [Fact]
    public void Support_summary_is_anonymized_and_contains_no_personal_or_account_data()
    {
        var monitor = new FakeMonitor();
        monitor.Set(Snapshots.Active());

        var text = Build(monitor).Collect().ToSupportText();

        Assert.Contains("1.0.0", text);
        Assert.Contains("Neverificată", text);
        Assert.Contains(@"%USERPROFILE%\AppData\Local\Meridian-ITC\OneDriveMonitor\Logs", text);
        Assert.DoesNotContain("Maria", text);
        Assert.DoesNotContain("Popescu", text);
        Assert.DoesNotContain("@", text);   // niciun e-mail
        foreach (var forbidden in new[] { "token", "parol", "password", "secret", "tenant", "account id" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);

        // Interfata arata caile reale ale utilizatorului curent; doar rezumatul copiat este anonimizat.
        var shown = Build(monitor).Collect().Rows.Single(r => r.Label == DiagnosticsService.LabelLogsLocation);
        Assert.Contains("Maria.Popescu", shown.Value);
        Assert.DoesNotContain("Maria", shown.CopyValue);
    }

    [Fact]
    public void The_report_has_exactly_the_twelve_specified_rows()
    {
        var labels = Build(new FakeMonitor()).Collect().Rows.Select(r => r.Label).ToArray();

        Assert.Equal(new[]
        {
            "Aplicație", "Versiune", "Monitorizare", "OneDrive", "Configurare OneDrive", "Sincronizare", "Ultima verificare",
            "Pornire cu Windows", "Supraveghere automată", "Notificări", "Locație aplicație", "Locație jurnale",
        }, labels);
    }

    // 35: tipurile care citesc registry-ul OneDrive nu pot transporta identitati
    [Fact]
    public void The_account_probe_result_can_only_carry_counts_never_identities()
    {
        var properties = typeof(AccountsRegistryInfo).GetProperties();

        Assert.All(properties, p => Assert.True(p.PropertyType == typeof(bool) || p.PropertyType == typeof(int), p.Name));
    }
}

public class DiagnosticsUiTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static DiagnosticsService Service(FakeMonitor monitor, string logs, string profile = @"C:\Users\Maria.Popescu") =>
        new(monitor, () => new AppConfig(), () => new StartupStatus(StartupState.Enabled, true, @"C:\x\app.exe"),
            () => WindowsNotificationState.Enabled, () => profile + @"\App\MeridianOneDriveMonitor.exe", logs, profile);

    // 15 + 13
    [Fact]
    public void Copy_open_logs_and_check_now_work_through_the_existing_services()
    {
        using var dir = new TempDir();
        var logs = Path.Combine(dir.Path, "Logs-inexistente");
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            monitor.Set(Snapshots.Active());
            string? clip = null;
            var opened = new List<string>();
            var checks = 0;
            using var form = new DiagnosticsForm(Service(monitor, logs), () => { checks++; return Task.CompletedTask; },
                () => monitor.IsAvailable, new ListLog(), opened.Add, text => clip = text);

            form.CopyDiagnostics();
            Assert.NotNull(clip);
            Assert.Contains("1.0.0", clip);
            Assert.DoesNotContain("Maria", clip);
            Assert.Equal("1.0.0", form.DisplayedValue("Versiune"));
            Assert.Equal("Activ", form.DisplayedValue("OneDrive"));
            Assert.Equal("Neverificată", form.DisplayedValue("Sincronizare"));

            form.OpenLogs();
            Assert.Equal(new[] { logs }, opened);
            Assert.True(Directory.Exists(logs));               // folderul lipsa este creat, nu apare o eroare

            var task = form.CheckNowClickedAsync();
            Pump.Until(() => task.IsCompleted);
            Assert.Equal(1, checks);
            Assert.True(form.CheckNowEnabled);

            var buttons = All(form).OfType<Button>().Select(b => b.Text).ToArray();
            Assert.Contains("Verifică acum", buttons);
            Assert.Contains("Deschide jurnalele", buttons);
            Assert.Contains("Copiază diagnosticul", buttons);
        });
    }

    [Fact]
    public void Check_now_does_nothing_when_monitoring_is_disabled()
    {
        using var dir = new TempDir();
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor { IsAvailable = false };
            var checks = 0;
            using var form = new DiagnosticsForm(Service(monitor, dir.Path), () => { checks++; return Task.CompletedTask; },
                () => monitor.IsAvailable, new ListLog(), _ => { }, _ => { });

            var task = form.CheckNowClickedAsync();
            Pump.Until(() => task.IsCompleted);

            Assert.Equal(0, checks);
            Assert.False(form.CheckNowEnabled);
        });
    }

    [Fact]
    public void Failures_opening_logs_or_the_clipboard_are_contained()
    {
        using var dir = new TempDir();
        Sta.Run(() =>
        {
            var log = new ListLog();
            using var form = new DiagnosticsForm(Service(new FakeMonitor(), dir.Path), () => Task.CompletedTask, () => true, log,
                _ => throw new InvalidOperationException("simulat"), _ => throw new System.Runtime.InteropServices.ExternalException("clipboard ocupat"));

            form.OpenLogs();
            form.CopyDiagnostics();

            Assert.Contains(log.Lines, l => l.Contains("jurnale nu a putut"));
            Assert.Contains(log.Lines, l => l.Contains("nu a putut fi copiat"));
        });
    }

    [Fact]
    public void Tray_menu_and_main_window_offer_the_diagnostic_only_when_available()
    {
        using var dir = new TempDir();
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            var config = new ConfigService(Path.Combine(dir.Path, "c.json"), new ListLog());
            config.Load();
            var control = new FakeMonitorControl();
            var settings = new SettingsService(config, control, control, null, new ListLog());
            var diagnostics = Service(monitor, dir.Path);

            using (var without = new TrayApplicationContext(monitor, new ListLog(), new AppServices(new MemoryHistoryStore(), settings)))
            {
                var item = without.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text!.StartsWith("Diagnostic aplicație"));
                Assert.False(item.Enabled);
                without.ShowDiagnostics();
                Assert.Null(without.DiagnosticsWindow);
            }

            using var ctx = new TrayApplicationContext(monitor, new ListLog(), new AppServices(new MemoryHistoryStore(), settings, null, diagnostics));
            var enabled = ctx.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Diagnostic aplicație");
            Assert.True(enabled.Enabled);
            enabled.PerformClick();
            Assert.NotNull(ctx.DiagnosticsWindow);
            Assert.True(ctx.DiagnosticsWindow!.Visible);

            var actions = new RecordingDiagnosticsActions();
            using var main = new MainForm(monitor, actions);
            var link = All(main).OfType<LinkLabel>().Single(l => l.Text == "Diagnostic aplicație");
            Assert.True(link.Enabled);
            typeof(LinkLabel).GetMethod("OnLinkClicked", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(link, new object[] { new LinkLabelLinkClickedEventArgs(new LinkLabel.Link(0, 5)) });
            Assert.Equal(1, actions.Diagnostics);
        });
    }

    private sealed class RecordingDiagnosticsActions : IFormActions
    {
        public int Diagnostics;
        public void ShowHistory() { }
        public void ShowSettings() { }
        public void ShowDiagnostics() => Diagnostics++;
    }
}

// ---------------------------------------------------------------- Audit: defecte corectate

public class AuditFixTests
{
    private static NotificationCoordinator CoordinatorFor(MemoryStateStore state, FakeToast toast, ListLog log, TestNow now) =>
        new(new NotificationPolicy(state, now.Get, log), toast, new HistoryRecorder(new MemoryHistoryStore(), log, now.Get),
            () => new AppConfig(), log);

    private static readonly ConnectivityChange Confirmed = new(ConnectivityTransition.Confirmed, ConnectionState.Offline);

    // Defect D1: NoConnection ramasa „activa” in starea persistata dupa o repornire facea ca o cadere ulterioara sa fie
    // tratata ca reamintire, nu ca problema noua.
    [Fact]
    public void A_stale_connection_problem_from_a_previous_session_is_closed_silently_and_the_next_outage_is_new()
    {
        var state = new MemoryStateStore();
        var now = new TestNow();
        var log = new ListLog();
        var first = new FakeToast();
        CoordinatorFor(state, first, log, now).OnConnectivity(Confirmed);
        Assert.Single(first.Shown);

        now.Advance(TimeSpan.FromHours(5));            // aplicatia a fost repornita dupa ce conexiunea revenise
        var second = new FakeToast();
        var restarted = CoordinatorFor(state, second, log, now);
        restarted.OnConnectivityVerified();
        Assert.Empty(second.Shown);                    // inchiderea este silentioasa

        restarted.OnConnectivity(Confirmed);           // o noua cadere reala
        Assert.Single(second.Shown);
        Assert.False(second.Shown[0].IsReminder);
    }

    [Fact]
    public void A_persistent_outage_is_not_announced_again_after_a_restart()
    {
        var state = new MemoryStateStore();
        var now = new TestNow();
        var log = new ListLog();
        var first = new FakeToast();
        CoordinatorFor(state, first, log, now).OnConnectivity(Confirmed);

        now.Advance(TimeSpan.FromMinutes(3));
        var second = new FakeToast();
        CoordinatorFor(state, second, log, now).OnConnectivity(Confirmed);   // acelasi incident, monitor repornit

        Assert.Empty(second.Shown);
    }

    [Fact]
    public async Task First_online_observation_raises_FirstOnline_once_and_never_after_an_offline_start()
    {
        var fired = 0;
        var online = new ConnectivityMonitor(new FakeProbe(), new FakeClock(), new ListLog());
        online.FirstOnline += (_, _) => fired++;
        await online.CheckOnceAsync(CancellationToken.None);
        await online.CheckOnceAsync(CancellationToken.None);
        Assert.Equal(1, fired);

        var offlineFired = 0;
        var offline = new ConnectivityMonitor(new FakeProbe(ConnectivityResult.Offline, ConnectivityResult.Online), new FakeClock(), new ListLog());
        offline.FirstOnline += (_, _) => offlineFired++;
        await offline.CheckOnceAsync(CancellationToken.None);     // suspect
        await offline.CheckOnceAsync(CancellationToken.None);     // revenit: tranzitia „Cleared” o acopera deja
        Assert.Equal(0, offlineFired);
    }

    // Defect D2: supravegherea ramanea activa cand monitorizarea era dezactivata (config recreata / editata)
    private static (ConfigService Config, HistoryRecorder History, ListLog Log, TempDir Dir) Config(bool monitoring)
    {
        var dir = new TempDir();
        var log = new ListLog();
        var config = new ConfigService(Path.Combine(dir.Path, "config.json"), log);
        config.Load();
        var c = config.Current.Clone();
        c.MonitoringEnabled = monitoring;
        config.Save(c);
        return (config, new HistoryRecorder(new MemoryHistoryStore(), log), log, dir);
    }

    [Fact]
    public void Startup_enabled_with_monitoring_disabled_turns_the_supervision_off_at_launch()
    {
        var (config, history, log, dir) = Config(monitoring: false);
        using (dir)
        {
            var startup = new FakeStartup { Status = new StartupStatus(StartupState.Enabled, true, @"C:\x\app.exe") };
            config.Save(config.Current.Clone().With(c => c.StartWithWindows = true));

            Program.ReconcileStartup(startup, config, history, log);

            Assert.Contains("Sync(False)", startup.Calls);
            Assert.False(config.Current.MonitoringEnabled);                     // monitorizarea nu este reactivata
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Consistent_supervision_is_left_alone(bool monitoring, bool supervision)
    {
        var (config, history, log, dir) = Config(monitoring);
        using (dir)
        {
            var startup = new FakeStartup { Status = new StartupStatus(StartupState.Enabled, supervision, @"C:\x\app.exe") };
            config.Save(config.Current.Clone().With(c => c.StartWithWindows = true));

            Program.ReconcileStartup(startup, config, history, log);

            Assert.DoesNotContain(startup.Calls, c => c.StartsWith("Sync"));
        }
    }

    // 3: erori neasteptate
    [Fact]
    public async Task An_unexpected_error_during_a_check_becomes_an_unknown_state_and_the_next_check_recovers()
    {
        using var r = new EngineRig();
        r.Process.OnProbe = () => throw new InvalidOperationException("simulat");

        await r.Manual();
        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Equal(OneDriveMonitorService.TechnicalErrorMessage, r.Snap.Message);
        Assert.Empty(r.Toast.Shown);                               // stare necunoscuta: fara notificari
        Assert.Equal(0, r.Launcher.Starts);

        r.Process.OnProbe = null;
        r.Process.Running = true;
        await r.Manual();
        Assert.Equal(OneDriveState.Active, r.Snap.State);
    }

    // 1 + 2 + 7: initializare completa, oprire completa, anulare
    [Fact]
    public async Task Full_start_and_stop_leaves_nothing_running()
    {
        var clock = new FakeClock { GateAllDelays = true };
        var process = new FakeProcess { Running = true };
        var service = new OneDriveMonitorService(new FakeLocator(), process, new FakeLauncher(process), new FakeConfigProbe(),
            new MonitorOptions(), new ListLog(), clock);

        service.Start();
        Wait.Until(() => clock.DelaysCopy().Count > 0);            // bucla asteapta prima verificare
        service.Dispose();
        await Task.Delay(100);

        Assert.Equal(0, process.Calls);                            // nicio verificare dupa oprire
        Assert.False(service.IsAvailable);
        await service.CheckNowAsync(CancellationToken.None);       // dupa oprire nu face nimic
        Assert.Equal(0, process.Calls);
    }

    [Fact]
    public void Unhandled_background_task_errors_are_logged_not_lost()
    {
        var source = File.ReadAllText(Repo.Path_("src", "OneDriveMonitor", "Program.cs"));

        Assert.Contains("TaskScheduler.UnobservedTaskException", source);
        Assert.Contains("Application.ThreadException", source);
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException", source);
    }

    [Fact]
    public void A_scheduled_launch_never_shows_a_fatal_error_dialog()
    {
        var source = File.ReadAllText(Repo.Path_("src", "OneDriveMonitor", "Program.cs"));
        var fatal = source.IndexOf("Eroare fatală la pornire", StringComparison.Ordinal);

        Assert.True(fatal > 0);
        Assert.Contains("if (!IsScheduledLaunch(args))", source[fatal..]);
        Assert.True(Program.IsScheduledLaunch(new[] { "--scheduled" }));
        Assert.False(Program.IsScheduledLaunch(Array.Empty<string>()));
    }

    // 5: persistenta istoricului
    [Fact]
    public void History_persists_and_tolerates_unknown_fields_from_other_versions()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "history.jsonl");
        var store = new JsonLinesHistoryStore(path);
        store.Append(new HistoryEvent(DateTimeOffset.Now.AddMinutes(-2), HistorySeverity.Info, HistoryEventType.MonitorStarted, "Monitor pornit", "x"));
        File.AppendAllText(path, "{\"Timestamp\":\"2026-10-22T10:00:00+00:00\",\"Severity\":\"Info\",\"Type\":\"MonitorStopped\",\"Title\":\"Oprit\",\"CampViitor\":42}\n");

        var read = new JsonLinesHistoryStore(path).ReadRecent(10);

        Assert.Equal(2, read.Events.Count);
        Assert.Equal(0, read.SkippedCorruptLines);
    }
}

internal static class ConfigExtensions
{
    public static AppConfig With(this AppConfig config, Action<AppConfig> change)
    {
        change(config);
        return config;
    }
}

// ---------------------------------------------------------------- Compatibilitate si actualizare/dezinstalare

public class CompatibilityAndLifecycleTests
{
    // 19 + 20: configuratia scrisa de MVP 1-4 se citeste neschimbat
    [Fact]
    public void A_config_file_from_earlier_versions_loads_with_its_values_preserved()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, """
            {
              "SchemaVersion": 1,
              "MonitoringEnabled": false,
              "StartWithWindows": true,
              "CheckIntervalMinutes": 15,
              "NotificationsEnabled": false,
              "LogRetentionDays": 14
            }
            """);

        var config = new ConfigService(path, new ListLog()).Load();

        Assert.False(config.MonitoringEnabled);
        Assert.True(config.StartWithWindows);
        Assert.Equal(15, config.CheckIntervalMinutes);
        Assert.False(config.NotificationsEnabled);
        Assert.True(config.RemindersEnabled);              // camp adaugat ulterior: valoare implicita
        Assert.Equal(14, config.LogRetentionDays);
        Assert.Equal(120, config.InitialCheckDelaySeconds);
    }

    [Fact]
    public void Unknown_future_fields_are_ignored_and_the_known_ones_survive_a_save()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, "{ \"SchemaVersion\": 1, \"CheckIntervalMinutes\": 30, \"OpțiuneViitoare\": { \"x\": 1 } }");
        var service = new ConfigService(path, new ListLog());

        var loaded = service.Load();
        service.Save(loaded);

        Assert.Equal(30, new ConfigService(path, new ListLog()).Load().CheckIntervalMinutes);
    }

    // 39 + 40 + 34: actualizare fara pierderea datelor, fara sarcini duplicate, fara inregistrari orfane
    [Fact]
    public void Manual_update_replaces_the_stable_copy_keeps_data_and_never_duplicates_the_task()
    {
        using var dir = new TestExeDir();
        var data = Path.Combine(dir.Path, "date");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "config.json"), "{ \"MonitoringEnabled\": true }");
        File.WriteAllText(Path.Combine(data, "history.jsonl"), "{}\n");
        var stable = new StableLocation(Path.Combine(data, "App"));
        var scheduler = new FakeTaskScheduler();
        var log = new ListLog();
        var v1 = dir.CreateExe("v1", content: "versiunea-1");
        var v2 = dir.CreateExe("v2", content: "versiunea-2-actualizata");

        var first = new StartupService(scheduler, stable, () => v1, () => @"PC\u", log, userSid: () => FakeTaskScheduler.Sid);
        Assert.True(first.Enable(copyToStableLocation: true, monitoringEnabled: true).Success);
        var configBefore = File.ReadAllBytes(Path.Combine(data, "config.json"));

        var update = new StartupService(scheduler, stable, () => v2, () => @"PC\u", log, userSid: () => FakeTaskScheduler.Sid);
        Assert.True(update.Enable(copyToStableLocation: true, monitoringEnabled: true).Success);

        Assert.Equal("versiunea-2-actualizata", File.ReadAllText(stable.ExecutablePath));
        Assert.Single(scheduler.Names);                                              // aceeasi sarcina, nu una noua
        Assert.Equal(configBefore, File.ReadAllBytes(Path.Combine(data, "config.json")));
        Assert.Equal("{}\n", File.ReadAllText(Path.Combine(data, "history.jsonl")));
        Assert.Equal(StartupState.Enabled, update.GetStatus().State);

        // Inregistrari Toast: se elimina doar cea orfana a unei cai disparute, nu cea curenta si nu a altor aplicatii.
        var registry = new FakeToastRegistry();
        registry.Items.Add(new ToastRegistration("veche", ToastRegistrationMaintenance.OwnDisplayName, "{a}", Path.Combine(dir.Path, "disparut", StableLocation.ExecutableName)));
        registry.Items.Add(new ToastRegistration("curenta", ToastRegistrationMaintenance.OwnDisplayName, "{b}", stable.ExecutablePath));
        registry.Items.Add(new ToastRegistration("alta", "Alta aplicatie", "{c}", Path.Combine(dir.Path, "disparut2", "alta.exe")));
        new ToastRegistrationMaintenance(registry, log).CleanOrphans(stable.ExecutablePath);
        Assert.Equal(new[] { "curenta", "alta" }, registry.Items.Select(i => i.AumidKey));
    }

    [Fact]
    public void An_executable_in_use_is_never_overwritten_by_an_update()
    {
        using var dir = new TestExeDir();
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));
        var scheduler = new FakeTaskScheduler();
        var v1 = dir.CreateExe("v1", content: "versiunea-1");
        var v2 = dir.CreateExe("v2", content: "versiunea-2");
        var service = new StartupService(scheduler, stable, () => v1, () => @"PC\u", new ListLog(), userSid: () => FakeTaskScheduler.Sid);
        Assert.True(service.Enable(true, true).Success);

        using (new FileStream(stable.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read))   // „ruleaza”
        {
            var update = new StartupService(scheduler, stable, () => v2, () => @"PC\u", new ListLog(), userSid: () => FakeTaskScheduler.Sid);
            var result = update.Enable(true, true);

            Assert.False(result.Success);
            Assert.Contains("în uz", result.Error);
        }

        Assert.Equal("versiunea-1", File.ReadAllText(stable.ExecutablePath));
        Assert.Single(scheduler.Names);
    }

    // 39: dezinstalare
    private sealed class UninstallRig : IDisposable
    {
        public TestExeDir Dir = new();
        public string Data;
        public StableLocation Stable;
        public FakeTaskScheduler Scheduler = new();
        public FakeToastRegistry Registry = new();
        public ListLog Log = new();
        public string Portable;
        public StartupService Startup;

        public UninstallRig()
        {
            Data = System.IO.Path.Combine(Dir.Path, "date");
            Directory.CreateDirectory(System.IO.Path.Combine(Data, "Logs"));
            File.WriteAllText(System.IO.Path.Combine(Data, "config.json"), "{}");
            File.WriteAllText(System.IO.Path.Combine(Data, "history.jsonl"), "{}\n");
            File.WriteAllText(System.IO.Path.Combine(Data, "Logs", "monitor-20261022.log"), "log");
            Portable = Dir.CreateExe("portabil");
            Stable = new StableLocation(System.IO.Path.Combine(Data, "App"));
            Startup = new StartupService(Scheduler, Stable, () => Portable, () => @"PC\u", Log, userSid: () => FakeTaskScheduler.Sid);
            Startup.Enable(true, true);
            Scheduler.Seed("Alta.Sarcina", "<Task/>");
            Registry.Items.Add(new ToastRegistration("A", ToastRegistrationMaintenance.OwnDisplayName, "{a}", Stable.ExecutablePath));
            Registry.Items.Add(new ToastRegistration("B", "Alta", "{b}", @"C:\x\alta.exe"));
        }

        public UninstallCommand Command(string current, Func<string, bool> confirm) =>
            new(new OwnedResourcesCleaner(Startup, new ToastRegistrationMaintenance(Registry, Log), Stable, Log), Stable, current, confirm);

        public void Dispose() => Dir.Dispose();
    }

    [Fact]
    public void Uninstall_removes_only_owned_resources_and_keeps_configuration_history_and_logs()
    {
        using var r = new UninstallRig();
        string? asked = null;

        var command = r.Command(r.Portable, q => { asked = q; return true; });
        Assert.Equal(UninstallOutcome.Done, command.Run());

        Assert.Contains("păstrează", asked);
        Assert.Equal(new[] { "Alta.Sarcina" }, r.Scheduler.Names);                 // sarcina straina ramane
        Assert.Equal(new[] { "B" }, r.Registry.Items.Select(i => i.AumidKey));      // inregistrarea altei aplicatii ramane
        Assert.False(File.Exists(r.Stable.ExecutablePath));
        Assert.True(File.Exists(r.Portable));                                       // executabilul curent nu se sterge singur
        Assert.True(File.Exists(Path.Combine(r.Data, "config.json")));
        Assert.True(File.Exists(Path.Combine(r.Data, "history.jsonl")));
        Assert.True(File.Exists(Path.Combine(r.Data, "Logs", "monitor-20261022.log")));
        Assert.Contains("păstrate", command.Message);
    }

    [Fact]
    public void Declining_the_confirmation_changes_nothing()
    {
        using var r = new UninstallRig();

        Assert.Equal(UninstallOutcome.Cancelled, r.Command(r.Portable, _ => false).Run());

        Assert.Contains(TaskDefinition.DefaultTaskName, r.Scheduler.Names);
        Assert.True(File.Exists(r.Stable.ExecutablePath));
        Assert.Equal(2, r.Registry.Items.Count);
    }

    [Fact]
    public void Running_from_the_stable_location_refuses_without_asking_or_deleting_itself()
    {
        using var r = new UninstallRig();
        var asked = false;

        var outcome = r.Command(r.Stable.ExecutablePath, _ => { asked = true; return true; }).Run();

        Assert.Equal(UninstallOutcome.RunningFromStableLocation, outcome);
        Assert.False(asked);
        Assert.True(File.Exists(r.Stable.ExecutablePath));
        Assert.Contains(TaskDefinition.DefaultTaskName, r.Scheduler.Names);
    }

    [Fact]
    public void The_uninstall_switch_is_recognized_and_documented()
    {
        Assert.True(Program.IsUninstallRequest(new[] { "--UNINSTALL" }));
        Assert.False(Program.IsUninstallRequest(new[] { "--scheduled" }));
        Assert.Contains("--uninstall", File.ReadAllText(Repo.Path_("docs", "GHID-DEZINSTALARE.md")));
    }

    // 36 + 37 + 38: invarianti de siguranta ale codului de monitorizare
    [Fact]
    public void Monitoring_code_never_deletes_files_kills_processes_or_edits_the_registry()
    {
        var forbidden = new[] { "File.Delete", "Directory.Delete", ".Kill(", "SetValue(", "DeleteValue", "DeleteSubKey", "CreateSubKey", "File.WriteAll", "File.Move", "File.Copy" };

        foreach (var file in Repo.SourceFiles(Path.Combine("src", "OneDriveMonitor", "Monitoring")))
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbidden)
                Assert.False(text.Contains(token, StringComparison.Ordinal), $"{Path.GetFileName(file)} contine {token}");
        }
    }

    [Fact]
    public void Only_the_applications_own_scheduler_task_name_is_ever_deleted()
    {
        var scheduler = new FakeTaskScheduler();
        scheduler.Seed("Alta.Sarcina", "<Task/>");
        scheduler.Seed(TaskDefinition.DefaultTaskName, "<Task/>");     // aceeasi denumire, dar fara marcajul nostru
        using var dir = new TestExeDir();
        var service = new StartupService(scheduler, new StableLocation(Path.Combine(dir.Path, "App")), () => dir.CreateExe(), () => @"PC\u", new ListLog(),
            userSid: () => FakeTaskScheduler.Sid);

        Assert.True(service.Disable().Success);                         // conflict: nu exista nimic al nostru de eliminat
        Assert.Equal(2, scheduler.Names.Count);
        Assert.DoesNotContain(scheduler.Calls, c => c.StartsWith("Delete:"));
    }
}

// ---------------------------------------------------------------- Distribuire

public class DistributionTests
{
    private static XElement Profile() => XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "Properties", "PublishProfiles", "win-x64-selfcontained.pubxml")).Root!;

    private static string Prop(XElement root, string name) => root.Descendants(name).Single().Value;

    // 16
    [Fact]
    public void Release_profile_is_self_contained_single_file_x64_without_risky_optimizations()
    {
        var p = Profile();

        Assert.Equal("Release", Prop(p, "Configuration"));
        Assert.Equal("win-x64", Prop(p, "RuntimeIdentifier"));
        Assert.Equal("true", Prop(p, "SelfContained"));
        Assert.Equal("true", Prop(p, "PublishSingleFile"));
        Assert.Equal("false", Prop(p, "EnableCompressionInSingleFile"));   // decizia masurata: pornire de ~4x mai lenta cu compresie
        Assert.Equal("false", Prop(p, "PublishTrimmed"));
        Assert.Equal("false", Prop(p, "PublishAot"));
        Assert.Equal("false", Prop(p, "PublishReadyToRun"));
        Assert.Equal("none", Prop(p, "DebugType"));
        Assert.StartsWith("net10.0-windows", Prop(p, "TargetFramework"));
    }

    // 17
    [Fact]
    public void Assembly_metadata_and_icon_are_declared_in_the_project()
    {
        var csproj = XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "OneDriveMonitor.csproj")).Root!;

        Assert.Equal("MeridianOneDriveMonitor", Prop(csproj, "AssemblyName"));
        Assert.Equal("Meridian-ITC", Prop(csproj, "Company"));
        Assert.Equal("Meridian OneDrive Monitor", Prop(csproj, "Product"));
        Assert.Equal("1.0.0.0", Prop(csproj, "FileVersion"));
        Assert.Equal(@"Assets\app.ico", Prop(csproj, "ApplicationIcon"));
        Assert.False(string.IsNullOrWhiteSpace(Prop(csproj, "Description")));
        Assert.Equal(StableLocation.ExecutableName, Prop(csproj, "AssemblyName") + ".exe");
    }

    [Fact]
    public void The_icon_is_a_valid_multi_size_ico_with_png_frames()
    {
        var bytes = File.ReadAllBytes(Repo.Path_("src", "OneDriveMonitor", "Assets", "app.ico"));

        Assert.Equal(0, BitConverter.ToUInt16(bytes, 0));
        Assert.Equal(1, BitConverter.ToUInt16(bytes, 2));
        var count = BitConverter.ToUInt16(bytes, 4);
        Assert.True(count >= 6);
        var widths = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var entry = 6 + i * 16;
            widths.Add(bytes[entry] == 0 ? 256 : bytes[entry]);
            var size = (int)BitConverter.ToUInt32(bytes, entry + 8);
            var offset = (int)BitConverter.ToUInt32(bytes, entry + 12);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[offset..(offset + 4)]);
            Assert.True(offset + size <= bytes.Length);
        }

        Assert.Contains(16, widths);
        Assert.Contains(32, widths);
        Assert.Contains(256, widths);
    }

    // 18 + 17: executabilul publicat real (MERIDIAN_INTEGRATION=1 si MERIDIAN_PUBLISHED_DIR)
    [IntegrationFact]
    public void The_published_output_is_a_single_executable_with_the_right_metadata()
    {
        var dir = Environment.GetEnvironmentVariable("MERIDIAN_PUBLISHED_DIR");
        Assert.False(string.IsNullOrEmpty(dir), "Setează MERIDIAN_PUBLISHED_DIR la folderul rezultat din dotnet publish.");

        var files = Directory.GetFiles(dir!);
        Assert.Equal(new[] { "MeridianOneDriveMonitor.exe" }, files.Select(Path.GetFileName));   // fara .pdb si fara fisiere auxiliare
        Assert.Empty(Directory.GetDirectories(dir!));

        var info = FileVersionInfo.GetVersionInfo(files[0]);
        Assert.Equal("1.0.0", info.ProductVersion);
        Assert.Equal("1.0.0.0", info.FileVersion);
        Assert.Equal("Meridian OneDrive Monitor", info.ProductName);
        Assert.Equal("Meridian-ITC", info.CompanyName);
        Assert.True(new FileInfo(files[0]).Length > 50_000_000, "Self-contained: runtime-ul este inclus.");
    }

    // Fara secrete si fara configuratii ale calculatorului de dezvoltare
    [Fact]
    public void Sources_contain_no_secrets_dev_machine_paths_or_machine_specific_files()
    {
        var roots = new[] { "src", "docs", "tools" };
        foreach (var root in roots)
        {
            foreach (var file in Directory.EnumerateFiles(Repo.Path_(root), "*", SearchOption.AllDirectories)
                         .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                                     && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                                     && !f.EndsWith(".ico")))
            {
                var text = File.ReadAllText(file);
                Assert.False(text.Contains(@"\Users\sCr", StringComparison.OrdinalIgnoreCase), $"{file}: cale a calculatorului de dezvoltare");
                Assert.False(text.Contains("alexanani", StringComparison.OrdinalIgnoreCase), $"{file}: adresa personala");
                Assert.False(text.Contains("-----BEGIN", StringComparison.Ordinal), $"{file}: material criptografic");
            }
        }

        var forbidden = new[] { "config.json", "history.jsonl", "notification-state.json", "*.pfx", "*.snk", "*.pdb", "*.user" };
        foreach (var pattern in forbidden)
            Assert.Empty(Repo.SourceFiles("src", pattern));
    }

    [Fact]
    public void Documentation_set_exists_in_romanian_and_covers_the_required_guides()
    {
        var expected = new[]
        {
            "README.md", "GHID-INSTALARE.md", "GHID-UTILIZARE.md", "GHID-ACTUALIZARE.md", "GHID-DEZINSTALARE.md",
            "PROBLEME-FRECVENTE.md", "DECIZII-DISTRIBUIRE.md", "VALIDARE-INAINTE-DE-DISTRIBUIRE.md",
        };
        foreach (var name in expected)
            Assert.True(File.Exists(Repo.Path_("docs", name)), name);

        var problems = File.ReadAllText(Repo.Path_("docs", "PROBLEME-FRECVENTE.md"));
        foreach (var topic in new[] { "nu este instalat", "nu pornește", "nu este configurat", "odată cu Windows", "Notificările nu apar", "necunoscută", "necesită reparare" })
            Assert.Contains(topic, problems, StringComparison.OrdinalIgnoreCase);

        Assert.Contains("nesemnat", File.ReadAllText(Repo.Path_("docs", "DECIZII-DISTRIBUIRE.md")), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OneDrive rulează – sincronizare neverificată.", File.ReadAllText(Repo.Path_("docs", "GHID-UTILIZARE.md")));
    }
}
