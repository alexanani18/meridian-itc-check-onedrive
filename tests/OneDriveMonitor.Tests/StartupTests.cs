using System.Security.Principal;
using System.Xml.Linq;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Tests;

public class TaskDefinitionTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private const string User = @"PC-BIROU\operator";
    private static readonly string[] Users = { User, FakeTaskScheduler.Sid };

    private static TaskSpec Spec(bool supervise = true, string exe = @"C:\Aplicatii\Meridian-ITC\MeridianOneDriveMonitor.exe") =>
        new(User, exe, supervise, new DateTime(2026, 10, 22, 12, 5, 0));

    // 3 + 10: sarcina pentru utilizatorul curent, fara administrator, fara parola, in sesiunea interactiva
    [Fact]
    public void Task_is_for_the_current_user_interactive_and_not_elevated()
    {
        var root = XDocument.Parse(TaskDefinition.Build(Spec())).Root!;
        var principal = root.Element(Ns + "Principals")!.Element(Ns + "Principal")!;

        Assert.Equal(User, (string?)principal.Element(Ns + "UserId"));
        Assert.Equal("InteractiveToken", (string?)principal.Element(Ns + "LogonType"));      // sesiunea utilizatorului, fara parola
        Assert.Equal("LeastPrivilege", (string?)principal.Element(Ns + "RunLevel"));          // fara elevare
        Assert.DoesNotContain("Password", root.ToString());
        Assert.DoesNotContain("SYSTEM", root.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("S4U", root.ToString());
    }

    // 11: pornire la logon, fara intarzieri suplimentare
    [Fact]
    public void Logon_trigger_is_limited_to_the_user_and_adds_no_extra_delay()
    {
        var root = XDocument.Parse(TaskDefinition.Build(Spec())).Root!;
        var logon = root.Element(Ns + "Triggers")!.Element(Ns + "LogonTrigger")!;

        Assert.Equal(User, (string?)logon.Element(Ns + "UserId"));
        Assert.Null(logon.Element(Ns + "Delay"));                    // prima verificare ramane la ~2 min, fara intarziere cumulata
        Assert.Equal("true", (string?)logon.Element(Ns + "Enabled"));
    }

    // 13 / 14: repornire la ~5 minute si recuperare dupa crash, instanta unica
    [Fact]
    public void Periodic_trigger_repeats_every_five_minutes_and_only_one_instance_is_allowed()
    {
        var root = XDocument.Parse(TaskDefinition.Build(Spec())).Root!;
        var time = root.Element(Ns + "Triggers")!.Element(Ns + "TimeTrigger")!;

        Assert.Equal("PT5M", (string?)time.Element(Ns + "Repetition")!.Element(Ns + "Interval"));
        Assert.Equal("2026-10-22T12:05:00", (string?)time.Element(Ns + "StartBoundary"));
        Assert.Equal("IgnoreNew", (string?)root.Element(Ns + "Settings")!.Element(Ns + "MultipleInstancesPolicy"));
        Assert.Equal("PT0S", (string?)root.Element(Ns + "Settings")!.Element(Ns + "ExecutionTimeLimit"));   // fara limita: este un proces permanent
        Assert.Null(root.Element(Ns + "Settings")!.Element(Ns + "RestartOnFailure"));
    }

    [Fact]
    public void Single_action_runs_the_executable_without_arguments_and_the_path_is_safely_escaped()
    {
        const string exe = @"C:\A & B <x>\Meridian-ITC ""app""\MeridianOneDriveMonitor.exe";
        var xml = TaskDefinition.Build(Spec(exe: exe));
        var root = XDocument.Parse(xml).Root!;
        var exec = root.Element(Ns + "Actions")!.Elements().Single();

        Assert.Equal(exe, (string?)exec.Element(Ns + "Command"));         // calea cu spatii/caractere speciale ramane intacta
        Assert.Equal("--scheduled", (string?)exec.Element(Ns + "Arguments"));   // un singur argument fix, fara interpretare prin shell
        Assert.Equal(Path.GetDirectoryName(exe), (string?)exec.Element(Ns + "WorkingDirectory"));
        Assert.DoesNotContain("cmd.exe", xml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("powershell", xml, StringComparison.OrdinalIgnoreCase);

        var inspection = TaskDefinition.Inspect(xml, Users);
        Assert.Equal(exe, inspection.ExecutablePath);
    }

    [Fact]
    public void Built_task_is_recognized_as_ours_and_valid()
    {
        var i = TaskDefinition.Inspect(TaskDefinition.Build(Spec()), Users);
        Assert.True(i.IsOurs);
        Assert.True(i.IsValid);
        Assert.True(i.SupervisionActive);
    }

    [Fact]
    public void Disabled_supervision_keeps_the_task_valid_but_inactive()
    {
        var i = TaskDefinition.Inspect(TaskDefinition.Build(Spec(supervise: false)), Users);
        Assert.True(i.IsValid);
        Assert.False(i.SupervisionActive);
    }

    // XML-ul REAL citit inapoi de Windows (utilizator anonimizat): valori implicite omise, utilizator ca SID
    private const string RealWindowsReadback = """
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Author>Meridian OneDrive Monitor</Author>
            <Description>Pornește Meridian OneDrive Monitor la autentificare și îl repornește după închidere. ManagedBy=Meridian.OneDriveMonitor</Description>
            <URI>\Meridian.OneDriveMonitor</URI>
          </RegistrationInfo>
          <Principals>
            <Principal id="Author">
              <UserId>S-1-5-21-111-222-333-1001</UserId>
              <LogonType>InteractiveToken</LogonType>
            </Principal>
          </Principals>
          <Settings>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <IdleSettings>
              <StopOnIdleEnd>true</StopOnIdleEnd>
              <RestartOnIdle>false</RestartOnIdle>
            </IdleSettings>
          </Settings>
          <Triggers>
            <LogonTrigger>
              <UserId>PC-BIROU\operator</UserId>
            </LogonTrigger>
            <TimeTrigger>
              <StartBoundary>2026-10-22T19:26:13</StartBoundary>
              <Repetition>
                <Interval>PT5M</Interval>
              </Repetition>
            </TimeTrigger>
          </Triggers>
          <Actions Context="Author">
            <Exec>
              <Command>C:\Aplicatii\app.exe</Command>
              <WorkingDirectory>C:\Aplicatii</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    [Fact]
    public void Real_windows_normalized_xml_is_accepted_as_valid()
    {
        var i = TaskDefinition.Inspect(RealWindowsReadback, Users);

        Assert.True(i.IsOurs);
        Assert.Empty(i.Problems);
        Assert.True(i.SupervisionActive);
        Assert.Equal(@"C:\Aplicatii\app.exe", i.ExecutablePath);
    }

    // 5: sarcina invalida
    [Theory]
    [InlineData("<MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>", "<MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>", "instanțe multiple")]
    [InlineData("<LogonType>InteractiveToken</LogonType>", "<LogonType>Password</LogonType>", "sesiunea interactivă")]
    [InlineData("<Interval>PT5M</Interval>", "<Interval>PT1H</Interval>", "periodic")]
    [InlineData("<LogonTrigger>", "<LogonTrigger><Enabled>false</Enabled>", "autentificare")]
    [InlineData("<UserId>S-1-5-21-111-222-333-1001</UserId>", "<UserId>S-1-5-18</UserId>", "altui utilizator")]
    [InlineData("<LogonType>InteractiveToken</LogonType>", "<LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel>", "privilegii ridicate")]
    [InlineData("<Settings>", "<Settings><Enabled>false</Enabled>", "dezactivată")]
    public void Tampered_task_is_reported_with_a_clear_problem(string find, string replace, string expectedFragment)
    {
        var xml = RealWindowsReadback.Replace(find, replace);
        Assert.NotEqual(RealWindowsReadback, xml);

        var i = TaskDefinition.Inspect(xml, Users);

        Assert.True(i.IsOurs);
        Assert.False(i.IsValid);
        Assert.Contains(i.Problems, p => p.Contains(expectedFragment));
    }

    [Fact]
    public void Task_without_the_ownership_marker_is_not_ours_whatever_its_name()
    {
        var foreign = RealWindowsReadback.Replace(TaskDefinition.OwnershipMarker, "sarcina altcuiva");
        var i = TaskDefinition.Inspect(foreign, Users);
        Assert.False(i.IsOurs);
        Assert.False(i.IsValid);
    }

    [Fact]
    public void Unreadable_definition_is_not_ours_and_never_throws()
    {
        Assert.False(TaskDefinition.Inspect("nu este xml <<<", Users).IsOurs);
        Assert.False(TaskDefinition.Inspect("", Users).IsOurs);
    }
}

public class StartupServiceTests
{
    private sealed class Rig : IDisposable
    {
        public TestExeDir Dir = new();
        public FakeTaskScheduler Scheduler = new();
        public ListLog Log = new();
        public DateTime Now = new(2026, 10, 22, 12, 0, 0);
        public string User = @"PC-BIROU\operator";
        public string Exe;
        public StableLocation Stable;
        public StartupService Service;

        public Rig(string taskName = TaskDefinition.DefaultTaskName)
        {
            Exe = Dir.CreateExe("portabil");
            Stable = new StableLocation(Path.Combine(Dir.Path, "stabil", "App"));
            Service = new StartupService(Scheduler, Stable, () => Exe, () => User, Log, () => Now, taskName, () => FakeTaskScheduler.Sid);
        }

        public void Dispose() => Dir.Dispose();
    }

    // 1 + 3 + 4
    [Fact]
    public void Enabling_creates_a_valid_task_for_the_current_user_and_verifies_it()
    {
        using var r = new Rig();

        var result = r.Service.Enable(copyToStableLocation: false, monitoringEnabled: true);

        Assert.True(result.Success);
        Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, r.Scheduler.Names);
        var status = r.Service.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);
        Assert.True(status.SupervisionActive);
        Assert.Equal(r.Exe, status.ExecutablePath);
        Assert.Contains(r.Log.Lines, l => l.Contains("creată și verificată"));
    }

    [Fact]
    public void The_first_periodic_run_is_five_minutes_away_so_a_running_app_is_not_duplicated()
    {
        using var r = new Rig();
        r.Service.Enable(false, true);

        Assert.Contains("2026-10-22T12:05:00", r.Scheduler.Xml(TaskDefinition.DefaultTaskName));
    }

    // 2
    [Fact]
    public void Disabling_removes_only_our_task_and_is_idempotent()
    {
        using var r = new Rig();
        r.Scheduler.Seed("Alta.Sarcina", "<Task/>");
        r.Service.Enable(false, true);

        Assert.True(r.Service.Disable().Success);
        Assert.Equal(new[] { "Alta.Sarcina" }, r.Scheduler.Names);
        Assert.Equal(StartupState.NotConfigured, r.Service.GetStatus().State);

        Assert.True(r.Service.Disable().Success);          // a doua oara: nimic de facut
        Assert.DoesNotContain(r.Scheduler.Calls, c => c == "Delete:Alta.Sarcina");
    }

    // 6
    [Fact]
    public void Missing_task_means_not_configured()
    {
        using var r = new Rig();
        Assert.Equal(StartupState.NotConfigured, r.Service.GetStatus().State);
    }

    // 7 + 9: conflict de nume / sarcina straina
    [Fact]
    public void A_foreign_task_with_our_name_is_a_conflict_and_is_never_modified_or_deleted()
    {
        using var r = new Rig();
        const string foreign = "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>Sarcina altcuiva</Description></RegistrationInfo></Task>";
        r.Scheduler.Seed(TaskDefinition.DefaultTaskName, foreign);

        var status = r.Service.GetStatus();
        var enable = r.Service.Enable(false, true);
        var disable = r.Service.Disable();
        var sync = r.Service.SyncSupervision(false);
        var restart = r.Service.ScheduleRestart(true);

        Assert.Equal(StartupState.Conflict, status.State);
        Assert.Contains("nu aparține aplicației", status.Problem);
        Assert.False(enable.Success);
        Assert.Contains("nu aparține aplicației", enable.Error);
        Assert.True(disable.Success);                         // nu avem ce elimina
        Assert.True(sync.Success);
        Assert.False(restart);
        Assert.Equal(foreign, r.Scheduler.Xml(TaskDefinition.DefaultTaskName));     // neatinsa
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register") || c.StartsWith("Delete"));
    }

    // 5 + 8: sarcina invalida detectata si reparata (doar a noastra)
    [Fact]
    public void A_modified_task_needs_repair_and_repair_touches_only_our_task()
    {
        using var r = new Rig();
        r.Scheduler.Seed("Alta.Sarcina", "<Task/>");
        r.Service.Enable(false, true);
        var tampered = r.Scheduler.Xml(TaskDefinition.DefaultTaskName).Replace("<Interval>PT5M</Interval>", "<Interval>PT1H</Interval>");
        r.Scheduler.Seed(TaskDefinition.DefaultTaskName, tampered);

        var before = r.Service.GetStatus();
        Assert.Equal(StartupState.NeedsRepair, before.State);
        Assert.StartsWith("Configurația de pornire automată necesită reparare.", before.Problem);

        var repair = r.Service.Enable(false, true);

        Assert.True(repair.Success);
        Assert.Equal(StartupState.Enabled, r.Service.GetStatus().State);
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.EndsWith("Alta.Sarcina") && c.StartsWith("Register"));
        Assert.Equal("<Task/>", r.Scheduler.Xml("Alta.Sarcina"));
    }

    [Fact]
    public void A_task_disabled_in_task_scheduler_is_reported_as_a_problem()
    {
        using var r = new Rig();
        r.Service.Enable(false, true);
        var xml = r.Scheduler.Xml(TaskDefinition.DefaultTaskName);
        r.Scheduler.Seed(TaskDefinition.DefaultTaskName, xml, enabled: false);

        var status = r.Service.GetStatus();

        Assert.Equal(StartupState.NeedsRepair, status.State);
        Assert.Contains("dezactivată în Task Scheduler", status.Problem);
        Assert.False(status.SupervisionActive);
    }

    // 18 + 19: executabil mutat / lipsa
    [Fact]
    public void A_moved_or_deleted_executable_is_detected_and_repair_points_to_the_current_one()
    {
        using var r = new Rig();
        r.Service.Enable(false, true);
        File.Delete(r.Exe);                                       // executabilul a fost mutat/sters

        var broken = r.Service.GetStatus();
        Assert.Equal(StartupState.NeedsRepair, broken.State);
        Assert.Contains("nu mai există", broken.Problem);
        Assert.False(r.Service.GetExitInfo(true).WillRestart);    // nu se promite o repornire care nu poate reusi

        r.Exe = r.Dir.CreateExe("mutat");                         // aplicatia ruleaza acum din alta locatie
        Assert.True(r.Service.Enable(false, true).Success);

        var status = r.Service.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);
        Assert.Equal(r.Exe, status.ExecutablePath);
    }

    [Fact]
    public void Enabling_with_a_missing_or_unsafe_executable_fails_without_touching_task_scheduler()
    {
        using var r = new Rig();
        File.Delete(r.Exe);

        var missing = r.Service.Enable(false, true);
        Assert.False(missing.Success);
        Assert.Contains("nu există", missing.Error);
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register"));

        r.Exe = @"\\server\share\MeridianOneDriveMonitor.exe";
        var unc = r.Service.Enable(false, true);
        Assert.False(unc.Success);
        Assert.Contains("rețea", unc.Error);
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register"));
    }

    // 12 + 13: inchidere temporara => repornire la ~5 minute
    [Fact]
    public void Scheduling_a_restart_moves_the_next_run_five_minutes_from_now_and_keeps_supervision_active()
    {
        using var r = new Rig();
        r.Service.Enable(false, true);
        r.Now = new DateTime(2026, 10, 22, 14, 30, 0);

        Assert.True(r.Service.ScheduleRestart(monitoringEnabled: true));

        Assert.Contains("2026-10-22T14:35:00", r.Scheduler.Xml(TaskDefinition.DefaultTaskName));
        var status = r.Service.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);
        Assert.True(status.SupervisionActive);
    }

    // 15: monitorizare dezactivata => nu se repornește
    [Fact]
    public void With_monitoring_disabled_no_restart_is_scheduled_and_supervision_is_inactive()
    {
        using var r = new Rig();
        r.Service.Enable(false, true);
        r.Scheduler.Calls.Clear();

        Assert.False(r.Service.ScheduleRestart(monitoringEnabled: false));
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register"));

        Assert.True(r.Service.SyncSupervision(false).Success);
        var status = r.Service.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);       // pornirea la logon ramane
        Assert.False(status.SupervisionActive);                  // dar repornirea periodica este oprita

        var exit = r.Service.GetExitInfo(monitoringEnabled: false);
        Assert.False(exit.WillRestart);
        Assert.Contains("dezactivată", exit.Message);
        Assert.Contains("pornirea manuală", exit.Message);

        Assert.True(r.Service.SyncSupervision(true).Success);   // reactivare
        Assert.True(r.Service.GetStatus().SupervisionActive);
    }

    [Fact]
    public void Enabling_startup_while_monitoring_is_disabled_leaves_supervision_inactive()
    {
        using var r = new Rig();
        Assert.True(r.Service.Enable(false, monitoringEnabled: false).Success);
        var status = r.Service.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);
        Assert.False(status.SupervisionActive);
    }

    // 16 + mesajele reale de inchidere
    [Fact]
    public void Exit_message_reflects_the_real_state_of_the_supervision()
    {
        using var r = new Rig();

        var none = r.Service.GetExitInfo(true);
        Assert.False(none.WillRestart);
        Assert.Contains("Repornirea automată nu este activă", none.Message);
        Assert.DoesNotContain("va fi repornită", none.Message);
        Assert.Contains("Monitorizarea va fi oprită temporar.", none.Message);

        r.Service.Enable(false, true);
        var active = r.Service.GetExitInfo(true);
        Assert.True(active.WillRestart);
        Assert.Contains("va fi repornită automat în aproximativ 5 minute", active.Message);

        r.Scheduler.ThrowOnGet = new OsSchedulerException("indisponibil");
        var unavailable = r.Service.GetExitInfo(true);
        Assert.False(unavailable.WillRestart);
        Assert.Contains("nu este disponibilă acum", unavailable.Message);
    }

    // 10: erori (inclusiv lipsa drepturilor) tratate clar
    [Fact]
    public void Access_denied_is_reported_in_plain_language_and_nothing_is_left_half_done()
    {
        using var r = new Rig();
        r.Scheduler.ThrowOnRegister = new OsSchedulerException("detalii tehnice", new UnauthorizedAccessException()) { AccessDenied = true };

        var result = r.Service.Enable(false, true);

        Assert.False(result.Success);
        Assert.Contains("nu a permis", result.Error);
        Assert.Contains("administratorul", result.Error);
        Assert.Empty(r.Scheduler.Names);
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR"));
        Assert.Equal(StartupState.NotConfigured, r.Service.GetStatus().State);
    }

    [Fact]
    public void Task_scheduler_unavailable_is_reported_as_unavailable_not_as_enabled()
    {
        using var r = new Rig();
        r.Scheduler.ThrowOnGet = new OsSchedulerException("serviciu oprit");

        var status = r.Service.GetStatus();

        Assert.Equal(StartupState.Unavailable, status.State);
        Assert.False(status.IsEnabled);
        Assert.False(r.Service.Enable(false, true).Success);
        Assert.False(r.Service.Disable().Success);       // nu pretinde ca a eliminat ceva ce nu a putut citi
    }

    [Fact]
    public void A_registration_that_windows_does_not_confirm_is_rolled_back()
    {
        using var r = new Rig();
        r.Scheduler.Normalize = false;
        var ignoring = new IgnoringScheduler(r.Scheduler);
        var service = new StartupService(ignoring, r.Stable, () => r.Exe, () => r.User, r.Log, () => r.Now, taskName: "Test", userSid: () => FakeTaskScheduler.Sid);

        var result = service.Enable(false, true);

        Assert.False(result.Success);
        Assert.Contains("nu a confirmat", result.Error);
        Assert.Empty(r.Scheduler.Names);                   // nu ramane o sarcina pe jumatate valida
    }

    private sealed class IgnoringScheduler : ITaskSchedulerClient
    {
        private readonly FakeTaskScheduler _inner;
        public IgnoringScheduler(FakeTaskScheduler inner) => _inner = inner;
        public TaskSnapshot? Get(string taskName) => _inner.Get(taskName);
        public void Register(string taskName, string xml) =>
            _inner.Register(taskName, xml.Replace("<MultipleInstancesPolicy>IgnoreNew", "<MultipleInstancesPolicy>Parallel"));
        public void Delete(string taskName) => _inner.Delete(taskName);
    }

    // 20 + 21: copiere in locatia stabila
    [Fact]
    public void Enabling_with_copy_places_the_executable_in_the_stable_location_and_points_the_task_there()
    {
        using var r = new Rig();

        var result = r.Service.Enable(copyToStableLocation: true, monitoringEnabled: true);

        Assert.True(result.Success);
        Assert.Contains("copiat", result.Info);
        Assert.True(File.Exists(r.Stable.ExecutablePath));
        Assert.Equal(File.ReadAllBytes(r.Exe), File.ReadAllBytes(r.Stable.ExecutablePath));
        Assert.True(File.Exists(r.Exe));                       // originalul nu se sterge
        Assert.Equal(r.Stable.ExecutablePath, r.Service.GetStatus().ExecutablePath);
        Assert.True(r.Service.NeedsLocationChoice);            // instanta curenta inca ruleaza de pe vechea cale
    }

    [Fact]
    public void A_failed_copy_aborts_enabling_and_does_not_create_a_task_pointing_to_a_missing_executable()
    {
        using var r = new Rig();
        Directory.CreateDirectory(Path.GetDirectoryName(r.Stable.Directory)!);
        File.WriteAllText(r.Stable.Directory, "fisier in locul folderului");     // destinatia este blocata

        var result = r.Service.Enable(true, true);

        Assert.False(result.Success);
        Assert.Contains("Copierea", result.Error);
        Assert.Empty(r.Scheduler.Names);
        Assert.True(File.Exists(r.Exe));
    }

    [Fact]
    public void No_location_choice_is_needed_when_already_running_from_the_stable_location()
    {
        using var r = new Rig();
        Directory.CreateDirectory(r.Stable.Directory);
        File.WriteAllText(r.Stable.ExecutablePath, "x");
        r.Exe = r.Stable.ExecutablePath;

        Assert.False(r.Service.NeedsLocationChoice);
        Assert.True(r.Service.Enable(true, true).Success);     // nu se copiaza peste sine
        Assert.Equal(r.Stable.ExecutablePath, r.Service.GetStatus().ExecutablePath);
    }
}

public class StableLocationTests
{
    [Fact]
    public void Copy_is_verified_and_leaves_the_original_untouched()
    {
        using var dir = new TestExeDir();
        var source = dir.CreateExe("src", content: "continut original");
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));

        var result = stable.CopyFrom(source);

        Assert.True(result.Success);
        Assert.False(result.AlreadyUpToDate);
        Assert.Equal("continut original", File.ReadAllText(stable.ExecutablePath));
        Assert.True(File.Exists(source));
        Assert.Empty(Directory.GetFiles(stable.Directory, "*.copy-*"));      // fara fisiere temporare ramase
    }

    [Fact]
    public void An_identical_existing_copy_is_reused_and_a_different_one_is_replaced_safely()
    {
        using var dir = new TestExeDir();
        var source = dir.CreateExe("src", content: "versiunea 2");
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));
        Directory.CreateDirectory(stable.Directory);

        File.WriteAllText(stable.ExecutablePath, "versiunea 2");
        Assert.True(stable.CopyFrom(source).AlreadyUpToDate);

        File.WriteAllText(stable.ExecutablePath, "versiunea 1");
        var replaced = stable.CopyFrom(source);
        Assert.True(replaced.Success);
        Assert.False(replaced.AlreadyUpToDate);
        Assert.Equal("versiunea 2", File.ReadAllText(stable.ExecutablePath));
    }

    [Fact]
    public void An_executable_in_use_at_the_destination_is_not_overwritten()
    {
        using var dir = new TestExeDir();
        var source = dir.CreateExe("src", content: "nou");
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));
        Directory.CreateDirectory(stable.Directory);
        File.WriteAllText(stable.ExecutablePath, "vechi, in uz");

        using (new FileStream(stable.ExecutablePath, FileMode.Open, FileAccess.Read, FileShare.Read))   // "ruleaza"
        {
            var result = stable.CopyFrom(source);
            Assert.False(result.Success);
            Assert.Contains("în uz", result.Error);
        }

        Assert.Equal("vechi, in uz", File.ReadAllText(stable.ExecutablePath));
        Assert.Empty(Directory.GetFiles(stable.Directory, "*.copy-*"));
    }

    [Fact]
    public void Unsafe_sources_are_refused()
    {
        using var dir = new TestExeDir();
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));

        Assert.False(stable.CopyFrom(Path.Combine(dir.Path, "lipsa.exe")).Success);
        Assert.False(stable.CopyFrom(@"\\server\share\app.exe").Success);
        Assert.False(stable.CopyFrom("relativ.exe").Success);
        var notExe = dir.CreateExe("src", "date.txt");
        Assert.False(stable.CopyFrom(notExe).Success);

        var temp = Path.Combine(Path.GetTempPath(), "rtodm-start-" + Guid.NewGuid().ToString("N") + ".exe");
        File.WriteAllText(temp, "x");
        try { Assert.Contains("temporar", StableLocation.CheckLaunchable(temp)); }
        finally { File.Delete(temp); }

        Assert.False(Directory.Exists(stable.Directory));                  // nimic creat daca sursa este respinsa
    }

    [Fact]
    public void Only_the_copy_is_removed_and_never_the_running_executable()
    {
        using var dir = new TestExeDir();
        var source = dir.CreateExe("src");
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));
        stable.CopyFrom(source);

        Assert.False(stable.TryRemoveCopy(stable.ExecutablePath));        // ruleaza chiar ea
        Assert.True(File.Exists(stable.ExecutablePath));
        Assert.True(stable.TryRemoveCopy(source));
        Assert.False(File.Exists(stable.ExecutablePath));
        Assert.True(File.Exists(source));
    }
}

public class ToastCoordinationTests
{
    private const string Own = ToastRegistrationMaintenance.OwnDisplayName;
    private static readonly string Gone = @"C:\Descarcari\MeridianOneDriveMonitor.exe";

    private static (ToastRegistrationMaintenance M, FakeToastRegistry R, ListLog Log) Make(Func<string, bool> exists)
    {
        var registry = new FakeToastRegistry();
        var log = new ListLog();
        return (new ToastRegistrationMaintenance(registry, log, exists), registry, log);
    }

    // 22
    [Fact]
    public void Only_own_orphaned_registrations_are_removed()
    {
        var (m, r, log) = Make(path => path == @"C:\Aplicatie\Exista.exe" || path == @"C:\Curent\MeridianOneDriveMonitor.exe");
        r.Items.Add(new ToastRegistration("A", Own, "{a}", Gone));                                              // orfana (exe disparut)
        r.Items.Add(new ToastRegistration("B", Own, "{b}", @"C:\Curent\MeridianOneDriveMonitor.exe"));         // executabilul curent
        r.Items.Add(new ToastRegistration("C", Own, "{c}", @"C:\Alta\MeridianOneDriveMonitor.exe"));           // alta orfana
        r.Items.Add(new ToastRegistration("D", "Alta Aplicatie", "{d}", Gone));                                 // alta aplicatie: nu se atinge
        r.Items.Add(new ToastRegistration("E", Own, "{e}", @"C:\Aplicatie\Exista.exe"));                        // nume de fisier diferit
        r.Items.Add(new ToastRegistration("F", Own, null, null));                                               // fara server COM

        var removed = m.CleanOrphans(@"C:\Curent\MeridianOneDriveMonitor.exe");

        Assert.Equal(2, removed);
        Assert.Equal(new[] { "B", "D", "E", "F" }, r.Items.Select(i => i.AumidKey).OrderBy(x => x));
        Assert.Contains(log.Lines, l => l.Contains("orfane"));
    }

    [Fact]
    public void An_existing_executable_registration_is_never_removed_even_if_it_is_not_the_current_one()
    {
        var (m, r, _) = Make(_ => true);
        r.Items.Add(new ToastRegistration("A", Own, "{a}", @"C:\Alta\MeridianOneDriveMonitor.exe"));
        Assert.Equal(0, m.CleanOrphans(@"C:\Curent\MeridianOneDriveMonitor.exe"));
        Assert.Single(r.Items);
    }

    [Fact]
    public void Registry_errors_while_removing_are_contained()
    {
        var (m, r, log) = Make(_ => false);
        r.Items.Add(new ToastRegistration("A", Own, "{a}", Gone));
        r.Failing.Add("A");

        Assert.Equal(0, m.CleanOrphans(@"C:\Curent\MeridianOneDriveMonitor.exe"));
        Assert.Contains(log.Lines, l => l.StartsWith("WARN"));
    }

    [Fact]
    public void Registration_for_the_current_path_is_detected()
    {
        var (m, r, _) = Make(_ => true);
        r.Items.Add(new ToastRegistration("A", Own, "{a}", @"C:\Curent\MeridianOneDriveMonitor.exe"));
        Assert.True(m.HasRegistrationFor(@"C:\CURENT\meridianonedrivemonitor.exe"));
        Assert.False(m.HasRegistrationFor(@"C:\Alta\MeridianOneDriveMonitor.exe"));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\app.exe\" -ToastActivated", "C:\\Program Files\\app.exe")]
    [InlineData("C:\\app\\x.exe -ToastActivated", "C:\\app\\x.exe")]
    [InlineData("", null)]
    public void Server_command_is_parsed(string command, string? expected) =>
        Assert.Equal(expected, ToastCommand.ExtractExecutable(command));

    // 25: curatarea nu atinge configuratia, istoricul si jurnalele
    [Fact]
    public void Cleanup_removes_only_owned_startup_resources_and_keeps_user_data()
    {
        using var dir = new TestExeDir();
        var data = Path.Combine(dir.Path, "date");
        Directory.CreateDirectory(Path.Combine(data, "Logs"));
        File.WriteAllText(Path.Combine(data, "config.json"), "{}");
        File.WriteAllText(Path.Combine(data, "history.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(data, "Logs", "monitor-20261022.log"), "log");

        var source = dir.CreateExe("portabil");
        var stable = new StableLocation(Path.Combine(data, "App"));
        stable.CopyFrom(source);
        var scheduler = new FakeTaskScheduler();
        var log = new ListLog();
        var startup = new StartupService(scheduler, stable, () => source, () => @"PC\u", log, userSid: () => FakeTaskScheduler.Sid);
        startup.Enable(true, true);
        scheduler.Seed("Alta.Sarcina", "<Task/>");

        var registry = new FakeToastRegistry();
        registry.Items.Add(new ToastRegistration("A", ToastRegistrationMaintenance.OwnDisplayName, "{a}", stable.ExecutablePath));
        registry.Items.Add(new ToastRegistration("B", "Alta", "{b}", @"C:\x\alta.exe"));
        var cleaner = new OwnedResourcesCleaner(startup, new ToastRegistrationMaintenance(registry, log), stable, log);

        var summary = cleaner.Run(currentExecutable: source, removeStableCopy: true);

        Assert.True(summary.TaskRemoved);
        Assert.Equal(1, summary.ToastRegistrationsRemoved);
        Assert.True(summary.StableCopyRemoved);
        Assert.Equal(new[] { "Alta.Sarcina" }, scheduler.Names);
        Assert.Equal(new[] { "B" }, registry.Items.Select(i => i.AumidKey));
        Assert.True(File.Exists(Path.Combine(data, "config.json")));
        Assert.True(File.Exists(Path.Combine(data, "history.jsonl")));
        Assert.True(File.Exists(Path.Combine(data, "Logs", "monitor-20261022.log")));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public void Cleanup_keeps_the_stable_copy_unless_asked()
    {
        using var dir = new TestExeDir();
        var source = dir.CreateExe("portabil");
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));
        stable.CopyFrom(source);
        var log = new ListLog();
        var startup = new StartupService(new FakeTaskScheduler(), stable, () => source, () => @"PC\u", log, userSid: () => FakeTaskScheduler.Sid);
        var cleaner = new OwnedResourcesCleaner(startup, new ToastRegistrationMaintenance(new FakeToastRegistry(), log), stable, log);

        Assert.False(cleaner.Run(source, removeStableCopy: false).StableCopyRemoved);
        Assert.True(File.Exists(stable.ExecutablePath));
    }
}

/// <summary>Verificari reale pe Windows (Task Scheduler). Sarcina de test are nume unic si este stearsa; se ruleaza cu MERIDIAN_INTEGRATION=1.</summary>
public class StartupIntegrationTests
{
    [IntegrationFact]
    public void Real_task_scheduler_roundtrip_without_elevation()
    {
        using var dir = new TestExeDir();
        var exe = dir.CreateExe("portabil");
        var name = "Meridian.OneDriveMonitor.TEST-" + Guid.NewGuid().ToString("N")[..8];
        var client = new ComTaskSchedulerClient();
        var user = WindowsIdentity.GetCurrent().Name;
        var service = new StartupService(client, new StableLocation(Path.Combine(dir.Path, "App")), () => exe, () => user, new ListLog(), taskName: name);

        Assert.False(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator));
        try
        {
            Assert.Equal(StartupState.NotConfigured, service.GetStatus().State);
            Assert.True(service.Enable(false, true).Success);
            var status = service.GetStatus();
            Assert.Equal(StartupState.Enabled, status.State);
            Assert.True(status.SupervisionActive);

            Assert.True(service.SyncSupervision(false).Success);
            Assert.False(service.GetStatus().SupervisionActive);
            Assert.True(service.ScheduleRestart(true));               // inchidere ceruta cu monitorizarea activa: supravegherea revine si prima repornire este peste ~5 minute
            Assert.True(service.GetStatus().SupervisionActive);
        }
        finally
        {
            client.Delete(name);
        }

        Assert.Null(client.Get(name));
    }
}
