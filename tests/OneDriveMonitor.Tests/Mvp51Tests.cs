using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;
using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Migration;
using Meridian.OneDriveMonitor.Notifications;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Tests;

// MVP 5.1 – rebranding Meridian-ITC, migrare identitate. Numerotarea comentariilor urmeaza lista din cerinte (sectiunea 13).

// ---------------------------------------------------------------- Identitate (1-10, 35, 36)

public class IdentityTests
{
    // Singurele fisiere din sursa care pot contine identitatea veche (identificatori de migrare).
    private static readonly string[] LegacyAllowed = { "LegacyIdentity.cs", "AppPaths.cs" };

    // 1
    [Fact]
    public void Product_name_and_brand_are_meridian()
    {
        Assert.Equal("Meridian OneDrive Monitor", AppInfo.Name);
        Assert.Equal("Meridian-ITC", AppInfo.Brand);
    }

    // 2 + 3 + 5 + 9
    [Fact]
    public void Assembly_metadata_and_version_use_the_new_identity()
    {
        var csproj = XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "OneDriveMonitor.csproj"));
        string Prop(string n) => csproj.Descendants(n).Single().Value;

        Assert.Equal("MeridianOneDriveMonitor", Prop("AssemblyName"));
        Assert.Equal("Meridian.OneDriveMonitor", Prop("RootNamespace"));
        Assert.Equal("Meridian-ITC", Prop("Company"));
        Assert.Equal("Meridian OneDrive Monitor", Prop("Product"));
        Assert.Equal("Meridian OneDrive Monitor", Prop("AssemblyTitle"));
        Assert.Equal("© Meridian-ITC", Prop("Copyright"));
        Assert.Equal("1.0.0", Prop("Version"));
        Assert.Equal("1.0.0", AppInfo.Version);
        Assert.Equal("MeridianOneDriveMonitor", typeof(AppInfo).Assembly.GetName().Name);
    }

    // 2
    [Fact]
    public void Executable_name_is_meridian()
    {
        Assert.Equal("MeridianOneDriveMonitor.exe", StableLocation.ExecutableName);
        Assert.True(File.Exists(Repo.Path_("MeridianOneDriveMonitor.sln")));
        Assert.False(File.Exists(Repo.Path_("RocktransOneDriveMonitor.sln")));
    }

    // 4
    [Fact]
    public void All_namespaces_are_meridian()
    {
        foreach (var file in Repo.SourceFiles("src").Concat(Repo.SourceFiles("tests")))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Rock" + "trans.", text);
            foreach (var line in text.Split('\n').Where(l => l.StartsWith("namespace ", StringComparison.Ordinal)))
                Assert.StartsWith("namespace Meridian.OneDriveMonitor", line);
        }
    }

    // 6 + 35: nicio aparitie a identitatii vechi in sursa produsului, in afara identificatorilor de migrare
    [Fact]
    public void Product_sources_have_no_legacy_identity_outside_migration_identifiers()
    {
        var offenders = Repo.SourceFiles("src")
            .Where(f => !LegacyAllowed.Contains(Path.GetFileName(f)))
            .Where(f => File.ReadAllText(f).Contains("rocktrans", StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offenders);
        Assert.Empty(Repo.SourceFiles("src", "*.csproj").Where(f => File.ReadAllText(f).Contains("rocktrans", StringComparison.OrdinalIgnoreCase)));
        Assert.DoesNotContain("rocktrans", File.ReadAllText(Repo.Path_("src", "OneDriveMonitor", "Properties", "PublishProfiles", "win-x64-selfcontained.pubxml")),
            StringComparison.OrdinalIgnoreCase);
    }

    // 7
    [Fact]
    public void Notification_titles_use_meridian()
    {
        foreach (var key in new[] { IssueKeys.StartFailed, IssueKeys.NotInstalled, IssueKeys.NeedsSetup, IssueKeys.SecurityRejected, IssueKeys.NoConnection })
            Assert.StartsWith("Meridian – ", ToastContents.For(key, false).Title);
    }

    // 8
    [Fact]
    public void Diagnostics_and_dialogs_use_the_product_name()
    {
        Assert.Contains("Meridian OneDrive Monitor", Meridian.OneDriveMonitor.UI.ConfirmExitDialog.Question);
    }

    // 10
    [Fact]
    public void Icon_exists_and_is_not_branded_with_the_legacy_name()
    {
        var ico = Repo.Path_("src", "OneDriveMonitor", "Assets", "app.ico");
        Assert.True(File.Exists(ico));
        Assert.True(new FileInfo(ico).Length > 1000);
        Assert.DoesNotContain("rocktrans", File.ReadAllText(Repo.Path_("tools", "make-icon.ps1")), StringComparison.OrdinalIgnoreCase);
    }

    // 36
    [Fact]
    public void User_documentation_has_no_legacy_identity_and_legacy_doc_is_separate()
    {
        foreach (var md in Directory.EnumerateFiles(Repo.Path_("docs"), "*.md"))
        {
            var text = File.ReadAllText(md);
            if (Path.GetFileName(md) == "MIGRARE-IDENTITATE-LEGACY.md") continue;
            Assert.False(text.Contains("rocktrans", StringComparison.OrdinalIgnoreCase), Path.GetFileName(md));
        }

        Assert.True(File.Exists(Repo.Path_("docs", "MIGRARE-IDENTITATE-LEGACY.md")));
    }
}

// ---------------------------------------------------------------- Windows: mutex, instanta veche, Task Scheduler, Toast (11-20, 40)

public class WindowsIdentityTests
{
    private static string Unique() => @"Local\Meridian.Tests.M51." + Guid.NewGuid().ToString("N");

    // 11
    [Fact]
    public void Mutex_name_is_meridian_per_user()
    {
        Assert.StartsWith(@"Local\Meridian.OneDriveMonitor.S-", SingleInstanceGuard.DefaultName());
        Assert.DoesNotContain("ROCKTRANS", SingleInstanceGuard.DefaultName());
        Assert.NotEqual(SingleInstanceGuard.DefaultName(), SingleInstanceGuard.LegacyName());
        Assert.StartsWith(@"Local\ROCKTRANS.OneDriveMonitor.S-", SingleInstanceGuard.LegacyName());
    }

    // 12
    [Fact]
    public void Running_legacy_instance_is_detected_without_acquiring_or_stopping_it()
    {
        var name = Unique();
        Assert.False(SingleInstanceGuard.IsHeldElsewhere(name));

        Assert.True(SingleInstanceGuard.TryAcquire(name, out var legacyHolder));
        using (legacyHolder)
        {
            Assert.True(SingleInstanceGuard.IsHeldElsewhere(name));
            Assert.True(SingleInstanceGuard.IsHeldElsewhere(name));      // detectarea nu consuma si nu elibereaza mutex-ul
            Assert.False(SingleInstanceGuard.TryAcquire(name, out _));   // detinatorul ramane unic
        }

        Assert.False(SingleInstanceGuard.IsHeldElsewhere(name));
    }

    // 40
    [Fact]
    public void Second_instance_is_refused()
    {
        var name = Unique();
        Assert.True(SingleInstanceGuard.TryAcquire(name, out var first));
        using (first) Assert.False(SingleInstanceGuard.TryAcquire(name, out _));
    }

    // 13
    [Fact]
    public void New_task_uses_meridian_identity_and_least_privilege()
    {
        Assert.Equal("Meridian.OneDriveMonitor", TaskDefinition.DefaultTaskName);
        Assert.Equal("ManagedBy=Meridian.OneDriveMonitor", TaskDefinition.OwnershipMarker);

        var xml = TaskDefinition.Build(new TaskSpec(@"PC\u", @"C:\x\MeridianOneDriveMonitor.exe", true, new DateTime(2026, 10, 22, 12, 0, 0)));
        Assert.DoesNotContain("ROCKTRANS", xml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LeastPrivilege", xml);
        Assert.Contains("InteractiveToken", xml);
        Assert.DoesNotContain("HighestAvailable", xml);
        Assert.True(TaskDefinition.Inspect(xml, new[] { @"PC\u" }).IsValid);
    }

    // 14: o sarcina cu marcajul vechi nu este "a noastra" pentru identitatea noua (si invers)
    [Fact]
    public void Task_ownership_is_not_shared_between_old_and_new_identity()
    {
        var newXml = TaskDefinition.Build(new TaskSpec(@"PC\u", @"C:\x\MeridianOneDriveMonitor.exe", true, DateTime.Now));
        var legacyXml = newXml.Replace(TaskDefinition.OwnershipMarker, LegacyIdentity.TaskOwnershipMarker);

        Assert.False(TaskDefinition.Inspect(legacyXml, new[] { @"PC\u" }).IsOurs);
        Assert.True(TaskDefinition.Inspect(legacyXml, new[] { @"PC\u" }, LegacyIdentity.TaskOwnershipMarker).IsOurs);
        Assert.False(TaskDefinition.Inspect(newXml, new[] { @"PC\u" }, LegacyIdentity.TaskOwnershipMarker).IsOurs);
    }

    // 17 + 19 (parte din 20): inregistrarile Toast
    private const string NewName = ToastRegistrationMaintenance.OwnDisplayName;
    private static readonly string OldName = LegacyIdentity.ToastDisplayNames[0];
    private const string OldExe = @"C:\Vechi\App\RocktransOneDriveMonitor.exe";
    private const string CurrentExe = @"C:\Nou\App\MeridianOneDriveMonitor.exe";

    private static (ToastRegistrationMaintenance M, FakeToastRegistry R, ListLog Log) Make(Func<string, bool> exists)
    {
        var registry = new FakeToastRegistry();
        var log = new ListLog();
        return (new ToastRegistrationMaintenance(registry, log, exists), registry, log);
    }

    // 17
    [Fact]
    public void New_toast_registration_name_is_meridian()
    {
        Assert.Equal(AppInfo.Name, NewName);
        var (m, r, _) = Make(_ => true);
        r.Items.Add(new ToastRegistration("N", NewName, "{n}", CurrentExe));
        Assert.True(m.HasRegistrationFor(CurrentExe));
        Assert.Empty(m.FindLegacy());
    }

    // 19
    [Fact]
    public void Legacy_orphan_registrations_are_removed_only_after_the_new_one_exists()
    {
        var (m, r, log) = Make(path => path == CurrentExe);
        r.Items.Add(new ToastRegistration("OLD", OldName, "{old}", OldExe));

        Assert.Equal(0, m.CleanLegacyOrphans(CurrentExe));                 // inregistrarea noua lipseste: nimic sters
        Assert.Single(r.Items);
        Assert.Contains(log.Lines, l => l.Contains("după crearea înregistrării noi"));

        r.Items.Add(new ToastRegistration("NEW", NewName, "{new}", CurrentExe));
        Assert.Equal(1, m.CleanLegacyOrphans(CurrentExe));
        Assert.Equal(new[] { "NEW" }, r.Items.Select(i => i.AumidKey));
        Assert.Equal(0, m.CleanLegacyOrphans(CurrentExe));                 // idempotent
    }

    [Fact]
    public void Legacy_registration_with_existing_executable_or_foreign_name_is_left_intact()
    {
        var (m, r, _) = Make(path => path is OldExe or CurrentExe);
        r.Items.Add(new ToastRegistration("NEW", NewName, "{new}", CurrentExe));
        r.Items.Add(new ToastRegistration("OLD-LIVE", OldName, "{a}", OldExe));                                  // executabilul vechi inca exista
        r.Items.Add(new ToastRegistration("LOOKALIKE", OldName, "{b}", @"C:\Altceva\Altul.exe"));              // nume asemanator, alt executabil
        r.Items.Add(new ToastRegistration("OTHER", "Alta Aplicatie", "{c}", @"C:\Vechi\RocktransOneDriveMonitor.exe"));
        r.Items.Add(new ToastRegistration("NOCOM", OldName, null, null));

        Assert.Equal(0, m.CleanLegacyOrphans(CurrentExe));
        Assert.Equal(5, r.Items.Count);
        Assert.Equal(new[] { "OLD-LIVE" }, m.FindLegacy().Select(x => x.AumidKey));
    }

    [Fact]
    public void Failed_legacy_registration_removal_is_reported_not_thrown()
    {
        var (m, r, log) = Make(path => path == CurrentExe);
        r.Items.Add(new ToastRegistration("NEW", NewName, "{new}", CurrentExe));
        r.Items.Add(new ToastRegistration("OLD", OldName, "{old}", OldExe));
        r.Failing.Add("OLD");

        Assert.Equal(0, m.CleanLegacyOrphans(CurrentExe));
        Assert.Contains(r.Items, i => i.AumidKey == "OLD");
        Assert.Contains(log.Lines, l => l.StartsWith("WARN") && l.Contains("anterioară"));
    }

    [Theory]
    [InlineData("ROCKTRANS OneDrive Monitor")]
    [InlineData("RocktransOneDriveMonitor")]
    public void Both_legacy_display_names_are_recognised(string displayName)
    {
        var (m, r, _) = Make(path => path == CurrentExe);
        r.Items.Add(new ToastRegistration("NEW", NewName, "{new}", CurrentExe));
        r.Items.Add(new ToastRegistration("OLD", displayName, "{old}", OldExe));

        Assert.Single(m.FindLegacy());
        Assert.Equal(1, m.CleanLegacyOrphans(CurrentExe));
    }

    // 39: dezinstalarea elimina resursele proprii noi si nu atinge pe cele anterioare
    [Fact]
    public void Uninstall_removes_own_new_registrations_only()
    {
        var (m, r, _) = Make(_ => true);
        r.Items.Add(new ToastRegistration("NEW", NewName, "{new}", CurrentExe));
        r.Items.Add(new ToastRegistration("OLD", OldName, "{old}", OldExe));
        r.Items.Add(new ToastRegistration("X", "Alta Aplicatie", "{x}", @"C:\x\MeridianOneDriveMonitor.exe"));

        Assert.Equal(1, m.RemoveAllOwn());
        Assert.Equal(new[] { "OLD", "X" }, r.Items.Select(i => i.AumidKey).Order());
    }

    // 20: nicio componenta noua nu cere administrator (HKCU, sarcina cu LeastPrivilege, fara serviciu)
    [Fact]
    public void Migration_code_needs_no_administrator()
    {
        var text = string.Concat(Directory.EnumerateFiles(Repo.Path_("src", "OneDriveMonitor", "Migration"), "*.cs").Select(File.ReadAllText));
        Assert.DoesNotContain("HKEY_LOCAL_MACHINE", text);
        Assert.DoesNotContain("LocalMachine", text);
        Assert.DoesNotContain("runas", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("HighestAvailable", text);
    }
}

// ---------------------------------------------------------------- Migrarea sarcinii Task Scheduler (14-16)

public class LegacyTaskMigrationTests
{
    private sealed class Rig : IDisposable
    {
        public TestExeDir Dir = new();
        public FakeTaskScheduler Scheduler = new();
        public ListLog Log = new();
        public string User = @"PC-BIROU\operator";
        public StableLocation Stable;
        public string Exe;
        public StartupService Startup;
        public LegacyTaskMigrator Migrator;

        public Rig(bool runningFromStable = true)
        {
            Stable = new StableLocation(Path.Combine(Dir.Path, "Meridian-ITC", "App"));
            if (runningFromStable)
            {
                Directory.CreateDirectory(Stable.Directory);
                Exe = Stable.ExecutablePath;
                File.WriteAllText(Exe, "exe-nou");
            }
            else Exe = Dir.CreateExe("portabil");

            Startup = new StartupService(Scheduler, Stable, () => Exe, () => User, Log,
                () => new DateTime(2026, 10, 22, 12, 0, 0), TaskDefinition.DefaultTaskName, () => FakeTaskScheduler.Sid);
            Migrator = new LegacyTaskMigrator(Scheduler, Startup, () => User, () => FakeTaskScheduler.Sid, Log);
        }

        public string LegacyXml(bool supervise = true, string? exe = null) =>
            TaskDefinition.Build(new TaskSpec(User, exe ?? @"C:\Vechi\App\RocktransOneDriveMonitor.exe", supervise, new DateTime(2026, 10, 22, 12, 5, 0)))
                .Replace(TaskDefinition.OwnershipMarker, LegacyIdentity.TaskOwnershipMarker);

        public void SeedLegacy(bool supervise = true, bool enabled = true, string? exe = null) =>
            Scheduler.Seed(LegacyIdentity.TaskName, LegacyXml(supervise, exe), enabled);

        public void Dispose() => Dir.Dispose();
    }

    private static string[] NamesOf(Rig r) => r.Scheduler.Names.Order().ToArray();

    // 14
    [Fact]
    public void No_legacy_task_means_nothing_happens_and_no_task_is_created()
    {
        using var r = new Rig();
        Assert.Equal(LegacyTaskOutcome.NotPresent, r.Migrator.Run().Outcome);
        Assert.Empty(r.Scheduler.Names);
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register") || c.StartsWith("Delete"));
    }

    // 15
    [Fact]
    public void Own_legacy_task_is_migrated_create_verify_then_remove()
    {
        using var r = new Rig();
        r.SeedLegacy(supervise: true);

        var result = r.Migrator.Run();

        Assert.Equal(LegacyTaskOutcome.Migrated, result.Outcome);
        Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, NamesOf(r));      // niciodata doua sarcini active la final
        var status = r.Startup.GetStatus();
        Assert.Equal(StartupState.Enabled, status.State);
        Assert.True(status.SupervisionActive);
        Assert.Equal(r.Exe, status.ExecutablePath);

        // ordinea: noua sarcina este inregistrata INAINTE de stergerea celei vechi
        var calls = r.Scheduler.Calls;
        Assert.True(calls.IndexOf("Register:" + TaskDefinition.DefaultTaskName) < calls.IndexOf("Delete:" + LegacyIdentity.TaskName));
    }

    [Fact]
    public void Supervision_state_of_the_legacy_task_is_preserved()
    {
        using var r = new Rig();
        r.SeedLegacy(supervise: false);

        Assert.Equal(LegacyTaskOutcome.Migrated, r.Migrator.Run().Outcome);
        Assert.False(r.Startup.GetStatus().SupervisionActive);
    }

    [Fact]
    public void Migration_is_idempotent()
    {
        using var r = new Rig();
        r.SeedLegacy();
        Assert.Equal(LegacyTaskOutcome.Migrated, r.Migrator.Run().Outcome);
        var xml = r.Scheduler.Xml(TaskDefinition.DefaultTaskName);

        Assert.Equal(LegacyTaskOutcome.NotPresent, r.Migrator.Run().Outcome);
        Assert.Equal(xml, r.Scheduler.Xml(TaskDefinition.DefaultTaskName));
    }

    // 16
    [Fact]
    public void Foreign_task_with_the_legacy_name_is_never_modified()
    {
        using var r = new Rig();
        const string foreign = "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><RegistrationInfo><Description>Altceva</Description></RegistrationInfo></Task>";
        r.Scheduler.Seed(LegacyIdentity.TaskName, foreign);

        Assert.Equal(LegacyTaskOutcome.ForeignLeftUntouched, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
        Assert.Equal(foreign, r.Scheduler.Xml(LegacyIdentity.TaskName));
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register") || c.StartsWith("Delete"));
    }

    [Fact]
    public void Task_with_the_marker_but_a_different_executable_is_not_proven_ours()
    {
        using var r = new Rig();
        r.SeedLegacy(exe: @"C:\Programe\AltProgram.exe");

        Assert.Equal(LegacyTaskOutcome.ForeignLeftUntouched, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
    }

    [Fact]
    public void Disabled_legacy_task_is_not_turned_into_an_active_one()
    {
        using var r = new Rig();
        r.SeedLegacy(enabled: false);

        Assert.Equal(LegacyTaskOutcome.NotMigratable, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
    }

    [Fact]
    public void Outside_the_stable_location_nothing_is_copied_or_created_without_user_consent()
    {
        using var r = new Rig(runningFromStable: false);
        r.SeedLegacy();

        Assert.Equal(LegacyTaskOutcome.DeferredNeedsStableLocation, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
        Assert.False(File.Exists(r.Stable.ExecutablePath));
    }

    [Fact]
    public void Already_active_new_task_makes_the_legacy_one_a_removable_duplicate()
    {
        using var r = new Rig();
        Assert.True(r.Startup.Enable(copyToStableLocation: false, monitoringEnabled: true).Success);
        r.SeedLegacy();

        Assert.Equal(LegacyTaskOutcome.LegacyRemovedNewAlreadyActive, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, NamesOf(r));
    }

    [Fact]
    public void Failed_creation_leaves_only_the_legacy_task()
    {
        using var r = new Rig();
        r.SeedLegacy();
        r.Scheduler.ThrowOnRegister = new OsSchedulerException("simulat", null) { AccessDenied = true };

        Assert.Equal(LegacyTaskOutcome.Failed, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
    }

    [Fact]
    public void Failed_legacy_removal_rolls_back_the_new_task_so_two_are_never_active()
    {
        using var r = new Rig();
        r.SeedLegacy();
        var original = r.Scheduler.Xml(LegacyIdentity.TaskName);
        // stergerea esueaza doar pentru sarcina veche: o sarcina noua inregistrata trebuie anulata
        var guarded = new GuardedScheduler(r.Scheduler, LegacyIdentity.TaskName);
        var startup = new StartupService(guarded, r.Stable, () => r.Exe, () => r.User, r.Log, taskName: TaskDefinition.DefaultTaskName, userSid: () => FakeTaskScheduler.Sid);
        var migrator = new LegacyTaskMigrator(guarded, startup, () => r.User, () => FakeTaskScheduler.Sid, r.Log);

        Assert.Equal(LegacyTaskOutcome.Failed, migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, NamesOf(r));
        Assert.Equal(original, r.Scheduler.Xml(LegacyIdentity.TaskName));
    }

    [Fact]
    public void Unavailable_scheduler_is_reported_and_does_not_throw()
    {
        using var r = new Rig();
        r.Scheduler.ThrowOnGet = new OsSchedulerException("indisponibil");
        Assert.Equal(LegacyTaskOutcome.Failed, r.Migrator.Run().Outcome);
    }

    private sealed class GuardedScheduler : ITaskSchedulerClient
    {
        private readonly FakeTaskScheduler _inner;
        private readonly string _undeletable;
        public GuardedScheduler(FakeTaskScheduler inner, string undeletable) { _inner = inner; _undeletable = undeletable; }
        public TaskSnapshot? Get(string taskName) => _inner.Get(taskName);
        public void Register(string taskName, string xml) => _inner.Register(taskName, xml);
        public void Delete(string taskName)
        {
            if (taskName == _undeletable) throw new OsSchedulerException("simulat", null) { AccessDenied = true };
            _inner.Delete(taskName);
        }
    }

    // Verificare reala Windows: sarcini temporare, cu nume unice, deținute de test și sterse la final.
    [IntegrationFact]
    public void Real_task_scheduler_migrates_a_temporary_owned_legacy_task()
    {
        using var dir = new TestExeDir();
        var stable = new StableLocation(Path.Combine(dir.Path, "Meridian-ITC", "App"));
        Directory.CreateDirectory(stable.Directory);
        File.WriteAllText(stable.ExecutablePath, "exe-de-test");

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var legacyName = LegacyIdentity.TaskName + ".TEST-" + suffix;
        var newName = TaskDefinition.DefaultTaskName + ".TEST-" + suffix;
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().Name;
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
        var client = new ComTaskSchedulerClient();
        var log = new ListLog();

        try
        {
            var legacyXml = TaskDefinition.Build(new TaskSpec(user, Path.Combine(dir.Path, "vechi", LegacyIdentity.ExecutableName), true, DateTime.Now.AddMinutes(5)))
                .Replace(TaskDefinition.OwnershipMarker, LegacyIdentity.TaskOwnershipMarker);
            client.Register(legacyName, legacyXml);

            var startup = new StartupService(client, stable, () => stable.ExecutablePath, () => user, log, taskName: newName, userSid: () => sid);
            var result = new LegacyTaskMigrator(client, startup, () => user, () => sid, log, legacyName).Run();

            Assert.Equal(LegacyTaskOutcome.Migrated, result.Outcome);
            Assert.Null(client.Get(legacyName));
            Assert.Equal(StartupState.Enabled, startup.GetStatus().State);
        }
        finally
        {
            try { client.Delete(legacyName); } catch (OsSchedulerException) { }
            try { client.Delete(newName); } catch (OsSchedulerException) { }
        }
    }
}

// ---------------------------------------------------------------- Migrarea datelor (21-30, 38)

public class LegacyDataMigrationTests
{
    private sealed class Rig : IDisposable
    {
        public TestExeDir Dir = new();
        public ListLog Log = new();
        public string Legacy => Path.Combine(Dir.Path, "ROCKTRANS", "OneDriveMonitor");
        public string New => Path.Combine(Dir.Path, "Meridian-ITC", "OneDriveMonitor");
        public DataMigrationResult Run() => new LegacyDataMigrator(Log).Run(Legacy, New);
        public void Dispose() => Dir.Dispose();
    }

    private static readonly DateTimeOffset T0 = new(2026, 10, 20, 8, 0, 0, TimeSpan.Zero);

    private static string Line(HistoryEventType type, string title, int minutes) =>
        JsonSerializer.Serialize(new { Timestamp = T0.AddMinutes(minutes), Severity = "Info", Type = type.ToString(), Title = title });

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void WriteLegacyFiles(Rig r, string? config = null, string? history = null, string? state = null)
    {
        Directory.CreateDirectory(r.Legacy);
        File.WriteAllText(Path.Combine(r.Legacy, "config.json"), config ?? JsonSerializer.Serialize(new AppConfig { MonitoringEnabled = false, CheckIntervalMinutes = 15, StartWithWindows = true }));
        File.WriteAllText(Path.Combine(r.Legacy, "history.jsonl"),
            history ?? string.Join('\n', Line(HistoryEventType.MonitorStarted, "Monitor pornit", 0), Line(HistoryEventType.ConnectionLost, "Conexiune pierdută", 5)) + "\n");
        File.WriteAllText(Path.Combine(r.Legacy, "notification-state.json"),
            state ?? "{\"Issues\":{\"NoConnection\":{\"Active\":true,\"FirstSeen\":\"2026-10-20T08:05:00+00:00\",\"LastNotified\":\"2026-10-20T08:05:00+00:00\"}}}");
    }

    // 21
    [Fact]
    public void New_location_is_under_meridian_itc()
    {
        var dir = AppPaths.DataDirectory;
        Assert.EndsWith(Path.Combine("Meridian-ITC", "OneDriveMonitor"), dir);
        Assert.Equal(Path.Combine(dir, "config.json"), AppPaths.ConfigFile);
        Assert.Equal(Path.Combine(dir, "App"), AppPaths.AppDirectory);
        Assert.Equal(Path.Combine(dir, "Logs"), AppPaths.LogsDirectory);
        Assert.Equal(Path.Combine(dir, "history.jsonl"), AppPaths.HistoryFile);
        Assert.Equal(Path.Combine(dir, "notification-state.json"), AppPaths.NotificationStateFile);
    }

    // 22
    [Fact]
    public void Legacy_location_is_the_previous_rocktrans_folder_and_is_only_read()
    {
        Assert.EndsWith(Path.Combine("ROCKTRANS", "OneDriveMonitor"), AppPaths.LegacyDataDirectory);
        Assert.NotEqual(AppPaths.DataDirectory, AppPaths.LegacyDataDirectory);
    }

    [Fact]
    public void No_legacy_data_means_a_normal_clean_start()
    {
        using var r = new Rig();
        var result = r.Run();

        Assert.False(result.LegacyFound);
        Assert.Empty(result.Items);
        Assert.False(Directory.Exists(r.New));                 // nimic creat
    }

    // 23 + 38 + 27 + 28
    [Fact]
    public void Legacy_data_is_migrated_and_preferences_history_and_antispam_survive()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        var before = new[] { "config.json", "history.jsonl", "notification-state.json" }.ToDictionary(n => n, n => Sha(Path.Combine(r.Legacy, n)));

        var result = r.Run();

        Assert.True(result.LegacyFound);
        Assert.All(result.Items, i => Assert.Equal(MigrationOutcome.Migrated, i.Outcome));
        Assert.False(result.HasFailures);

        var config = new ConfigService(Path.Combine(r.New, "config.json"), r.Log).Load();
        Assert.False(config.MonitoringEnabled);
        Assert.Equal(15, config.CheckIntervalMinutes);
        Assert.True(config.StartWithWindows);

        var history = new JsonLinesHistoryStore(Path.Combine(r.New, "history.jsonl")).ReadRecent(100);
        Assert.Equal(new[] { "Conexiune pierdută", "Monitor pornit" }, history.Events.Select(e => e.Title));
        Assert.Equal(0, history.SkippedCorruptLines);

        var state = new JsonNotificationStateStore(Path.Combine(r.New, "notification-state.json"), r.Log).Load();
        Assert.True(state.Issues["NoConnection"].Active);
        Assert.NotNull(state.Issues["NoConnection"].LastNotified);

        // originalele raman neatinse
        foreach (var (name, hash) in before) Assert.Equal(hash, Sha(Path.Combine(r.Legacy, name)));
    }

    // 29 + 21: doar date noi
    [Fact]
    public void Only_new_data_is_left_untouched()
    {
        using var r = new Rig();
        Directory.CreateDirectory(r.Legacy);                      // locatia veche exista, dar fara fisiere
        Directory.CreateDirectory(r.New);
        File.WriteAllText(Path.Combine(r.New, "config.json"), "{\"CheckIntervalMinutes\":30}");

        var result = r.Run();

        Assert.All(result.Items, i => Assert.Equal(MigrationOutcome.NothingToMigrate, i.Outcome));
        Assert.Equal("{\"CheckIntervalMinutes\":30}", File.ReadAllText(Path.Combine(r.New, "config.json")));
    }

    // 29: date noi si vechi valide: politica deterministica – cele noi raman, nu se combina
    [Fact]
    public void Both_present_keeps_new_files_and_does_not_merge()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        Directory.CreateDirectory(r.New);
        var newConfig = JsonSerializer.Serialize(new AppConfig { CheckIntervalMinutes = 30 });
        File.WriteAllText(Path.Combine(r.New, "config.json"), newConfig);
        File.WriteAllText(Path.Combine(r.New, "history.jsonl"), Line(HistoryEventType.MonitorStarted, "Eveniment nou", 50) + "\n");

        var result = r.Run();

        Assert.Equal(MigrationOutcome.KeptExisting, result.Item(LegacyDataMigrator.ConfigName)!.Outcome);
        Assert.Equal(MigrationOutcome.KeptExisting, result.Item(LegacyDataMigrator.HistoryName)!.Outcome);
        Assert.Equal(MigrationOutcome.Migrated, result.Item(LegacyDataMigrator.StateName)!.Outcome);   // element lipsa: importat
        Assert.Equal(newConfig, File.ReadAllText(Path.Combine(r.New, "config.json")));
        var events = new JsonLinesHistoryStore(Path.Combine(r.New, "history.jsonl")).ReadRecent(100).Events;
        Assert.Equal(new[] { "Eveniment nou" }, events.Select(e => e.Title));
    }

    // 25 + 26: configuratie veche corupta
    [Fact]
    public void Corrupt_legacy_config_is_not_imported_and_is_reported()
    {
        using var r = new Rig();
        WriteLegacyFiles(r, config: "{ asta nu este json ");

        var result = r.Run();

        Assert.Equal(MigrationOutcome.SourceInvalid, result.Item(LegacyDataMigrator.ConfigName)!.Outcome);
        Assert.True(result.HasFailures);
        Assert.False(File.Exists(Path.Combine(r.New, "config.json")));
        Assert.Equal("{ asta nu este json ", File.ReadAllText(Path.Combine(r.Legacy, "config.json")));   // original pastrat
        Assert.Equal(MigrationOutcome.Migrated, result.Item(LegacyDataMigrator.HistoryName)!.Outcome);   // restul nu este blocat
        Assert.Contains(r.Log.Lines, l => l.StartsWith("WARN") && l.Contains("nu a fost completă"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[1,2,3]")]
    [InlineData("")]
    public void Legacy_config_with_unusable_content_is_rejected(string content)
    {
        using var r = new Rig();
        WriteLegacyFiles(r, config: content);
        Assert.Equal(MigrationOutcome.SourceInvalid, r.Run().Item(LegacyDataMigrator.ConfigName)!.Outcome);
        Assert.False(File.Exists(Path.Combine(r.New, "config.json")));
    }

    [Fact]
    public void Oversized_legacy_config_is_rejected()
    {
        using var r = new Rig();
        WriteLegacyFiles(r, config: "{\"x\":\"" + new string('a', 1024 * 1024 + 10) + "\"}");
        Assert.Equal(MigrationOutcome.SourceInvalid, r.Run().Item(LegacyDataMigrator.ConfigName)!.Outcome);
    }

    // 27: istoric cu linii invalide
    [Fact]
    public void History_with_invalid_lines_imports_only_valid_events_without_duplicates()
    {
        using var r = new Rig();
        var history = string.Join('\n',
            Line(HistoryEventType.MonitorStarted, "A", 0),
            "linie stricata {{{",
            Line(HistoryEventType.ConnectionLost, "B", 1),
            "{\"Timestamp\":\"2026-10-20T08:02:00Z\",\"Severity\":\"Info\",\"Type\":\"NuExista\",\"Title\":\"C\"}",
            Line(HistoryEventType.ConnectionRestored, "D", 3)) + "\n";
        WriteLegacyFiles(r, history: history);

        var item = r.Run().Item(LegacyDataMigrator.HistoryName)!;

        Assert.Equal(MigrationOutcome.MigratedSkippingInvalidLines, item.Outcome);
        var imported = new JsonLinesHistoryStore(Path.Combine(r.New, "history.jsonl")).ReadRecent(100);
        Assert.Equal(new[] { "D", "B", "A" }, imported.Events.Select(e => e.Title));
        Assert.Equal(0, imported.SkippedCorruptLines);                              // linia invalida nu a fost copiata
        Assert.Equal(history, File.ReadAllText(Path.Combine(r.Legacy, "history.jsonl")));
    }

    [Fact]
    public void History_without_any_valid_line_is_rejected()
    {
        using var r = new Rig();
        WriteLegacyFiles(r, history: "gunoi\nmai mult gunoi\n");
        Assert.Equal(MigrationOutcome.SourceInvalid, r.Run().Item(LegacyDataMigrator.HistoryName)!.Outcome);
        Assert.False(File.Exists(Path.Combine(r.New, "history.jsonl")));
    }

    // 24: migrare intrerupta – fisierele temporare ramase nu devin date si sunt curatate; migrarea se reia complet
    [Fact]
    public void Interrupted_copy_leaves_no_partial_final_file_and_resumes_cleanly()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        Directory.CreateDirectory(r.New);
        var staleConfig = Path.Combine(r.New, "config.json.migrating-abc123");
        var staleHistory = Path.Combine(r.New, "history.jsonl.migrating-def456");
        File.WriteAllText(staleConfig, "{ partial");
        File.WriteAllText(staleHistory, "jumatate de lin");

        var result = r.Run();

        Assert.False(File.Exists(staleConfig));
        Assert.False(File.Exists(staleHistory));
        Assert.All(result.Items, i => Assert.Equal(MigrationOutcome.Migrated, i.Outcome));
        Assert.Empty(Directory.EnumerateFiles(r.New, "*.migrating-*"));
        Assert.True(new ConfigService(Path.Combine(r.New, "config.json"), r.Log).Load().StartWithWindows);
    }

    // 25: reluare/repetare
    [Fact]
    public void Repeating_the_migration_is_idempotent_and_does_not_duplicate_history()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        r.Run();
        var snapshot = new[] { "config.json", "history.jsonl", "notification-state.json" }.ToDictionary(n => n, n => Sha(Path.Combine(r.New, n)));

        var second = r.Run();
        var third = r.Run();

        Assert.All(second.Items.Concat(third.Items), i => Assert.Equal(MigrationOutcome.KeptExisting, i.Outcome));
        foreach (var (name, hash) in snapshot) Assert.Equal(hash, Sha(Path.Combine(r.New, name)));
        Assert.Equal(2, new JsonLinesHistoryStore(Path.Combine(r.New, "history.jsonl")).ReadRecent(100).Events.Count);
    }

    // 30: lipsa permisiunilor de scriere in locatia noua
    [Fact]
    public void Unwritable_destination_fails_safely_without_throwing_and_without_touching_the_originals()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        Directory.CreateDirectory(Path.GetDirectoryName(r.New)!);
        File.WriteAllText(r.New, "sunt un fisier, nu un folder");        // CreateDirectory(destinatie) nu poate reusi
        var before = Sha(Path.Combine(r.Legacy, "config.json"));

        var result = r.Run();

        Assert.True(result.LegacyFound);
        Assert.All(result.Items, i => Assert.Equal(MigrationOutcome.Failed, i.Outcome));
        Assert.True(result.HasFailures);
        Assert.Equal(before, Sha(Path.Combine(r.Legacy, "config.json")));
        Assert.Contains(r.Log.Lines, l => l.Contains("nu a fost completă"));
    }

    [Fact]
    public void Logs_stay_in_the_legacy_location()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        Directory.CreateDirectory(Path.Combine(r.Legacy, "Logs"));
        var log = Path.Combine(r.Legacy, "Logs", "monitor-20261022.log");
        File.WriteAllText(log, "jurnal vechi");

        r.Run();

        Assert.True(File.Exists(log));
        Assert.False(Directory.Exists(Path.Combine(r.New, "Logs")));
    }

    [Fact]
    public void Same_source_and_destination_is_a_no_op()
    {
        using var r = new Rig();
        WriteLegacyFiles(r);
        var result = new LegacyDataMigrator(r.Log).Run(r.Legacy, r.Legacy);
        Assert.False(result.LegacyFound);
    }
}

// ---------------------------------------------------------------- Distribuire (31-34, 37)

public class DistributionIdentityTests
{
    private static XDocument Profile() =>
        XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "Properties", "PublishProfiles", "win-x64-selfcontained.pubxml"));

    private static string P(string name) => Profile().Descendants(name).Single().Value;

    // 31 + 32
    [Fact]
    public void Publish_profile_is_single_file_self_contained_x64()
    {
        Assert.Equal("win-x64", P("RuntimeIdentifier"));
        Assert.Equal("true", P("SelfContained"));
        Assert.Equal("true", P("PublishSingleFile"));
        Assert.Equal("false", P("EnableCompressionInSingleFile"));
        Assert.Equal("none", P("DebugType"));
    }

    // 33
    [Fact]
    public void Stable_location_is_meridian_itc_app_folder()
    {
        var stable = new StableLocation(AppPaths.AppDirectory);
        Assert.EndsWith(Path.Combine("Meridian-ITC", "OneDriveMonitor", "App", "MeridianOneDriveMonitor.exe"), stable.ExecutablePath);
        Assert.True(stable.IsStable(stable.ExecutablePath));
    }

    // 37
    [Fact]
    public void Target_is_windows_10_2004_or_newer_on_dotnet_10()
    {
        var csproj = XDocument.Load(Repo.Path_("src", "OneDriveMonitor", "OneDriveMonitor.csproj"));
        Assert.Equal("net10.0-windows10.0.19041.0", csproj.Descendants("TargetFramework").Single().Value);
    }

    // 34 (executabilul real: se ruleaza cu MERIDIAN_INTEGRATION=1 si MERIDIAN_PUBLISHED_DIR, vezi Mvp5Tests)
    [IntegrationFact]
    public void Published_executable_carries_meridian_metadata()
    {
        var dir = Environment.GetEnvironmentVariable("MERIDIAN_PUBLISHED_DIR");
        Assert.False(string.IsNullOrEmpty(dir), "Setează MERIDIAN_PUBLISHED_DIR.");
        var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(dir!, "MeridianOneDriveMonitor.exe"));
        Assert.Equal("Meridian OneDrive Monitor", info.ProductName);
        Assert.Equal("Meridian-ITC", info.CompanyName);
        Assert.Equal("1.0.0", info.ProductVersion);
        Assert.DoesNotContain("rocktrans", (info.FileDescription + info.LegalCopyright + info.OriginalFilename + info.InternalName), StringComparison.OrdinalIgnoreCase);
    }
}
