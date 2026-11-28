using System.Diagnostics;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Tests;

public class ExecutableValidatorTests
{
    private const string MsSubject = "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US";
    private const string MsIssuer = "CN=Microsoft Code Signing PCA 2011, O=Microsoft Corporation, L=Redmond, S=Washington, C=US";

    private static SignatureInfo MsSigned(string? product = "Microsoft OneDrive", string? original = "OneDrive.exe") =>
        new(SignatureStatus.Trusted, MsSubject, MsIssuer, null, product, original);

    /// <summary>Fisier OneDrive.exe fals pe disc local (continut irelevant; verificatorul este simulat).</summary>
    private static (TempDir Dir, string Path) FakeExe()
    {
        var dir = new TempDir();
        var path = Path.Combine(dir.Path, "OneDrive.exe");
        File.WriteAllText(path, "continut");
        return (dir, path);
    }

    private static ExecutableValidation Validate(string path, SignatureInfo? info = null, Exception? throws = null) =>
        new OneDriveExecutableValidator(new FakeVerifier { Info = info ?? new(SignatureStatus.Unsigned), Throw = throws }).Validate(path);

    // 1
    [Fact]
    public void Valid_microsoft_signature_is_trusted()
    {
        var (dir, path) = FakeExe();
        using (dir) Assert.Equal(ExecutableValidation.Trusted, Validate(path, MsSigned()));
    }

    // 2
    [Fact]
    public void Unsigned_executable_is_rejected()
    {
        var (dir, path) = FakeExe();
        using (dir) Assert.Equal(ExecutableValidation.Unsigned, Validate(path, new SignatureInfo(SignatureStatus.Unsigned)));
    }

    // 3
    [Fact]
    public void Invalid_signature_is_rejected()
    {
        var (dir, path) = FakeExe();
        using (dir) Assert.Equal(ExecutableValidation.InvalidSignature, Validate(path, new SignatureInfo(SignatureStatus.Invalid)));
    }

    // 4
    [Theory]
    [InlineData("CN=Contoso Ltd, O=Contoso Ltd, C=US", "CN=Contoso CA, O=Contoso Ltd")]
    [InlineData("CN=Microsoft Corporation, O=Microsoft Corporation", "CN=Evil CA, O=Evil Corp")]   // nume copiat, emitent strain
    [InlineData("CN=Microsoft Corporation Fake, O=Evil", MsIssuer)]
    [InlineData("CN=Microsoft Windows, O=Microsoft Corporation", MsIssuer)]                         // alt tip de semnatar: neacceptat
    public void Valid_signature_from_another_publisher_is_rejected(string subject, string issuer)
    {
        var (dir, path) = FakeExe();
        using (dir)
            Assert.Equal(ExecutableValidation.UntrustedPublisher,
                Validate(path, new SignatureInfo(SignatureStatus.Trusted, subject, issuer, null, "Microsoft OneDrive", "OneDrive.exe")));
    }

    // 5
    [Fact]
    public void Signature_that_cannot_be_verified_is_unverifiable_and_never_trusted()
    {
        var (dir, path) = FakeExe();
        using (dir)
        {
            Assert.Equal(ExecutableValidation.Unverifiable, Validate(path, new SignatureInfo(SignatureStatus.Unverifiable)));
            Assert.Equal(ExecutableValidation.Unverifiable, Validate(path, throws: new InvalidOperationException("simulat")));
        }
    }

    [Fact]
    public void Microsoft_signed_binary_that_is_not_onedrive_is_rejected_even_when_renamed()
    {
        var (dir, path) = FakeExe();
        using (dir)
            Assert.Equal(ExecutableValidation.IdentityMismatch,
                Validate(path, MsSigned(product: "Microsoft Visual Studio", original: "dotnet.exe")));
    }

    [Fact]
    public void Metadata_alone_never_makes_an_unsigned_file_trusted()
    {
        var (dir, path) = FakeExe();
        using (dir)
            Assert.Equal(ExecutableValidation.Unsigned,
                Validate(path, new SignatureInfo(SignatureStatus.Unsigned, null, null, null, "Microsoft OneDrive", "OneDrive.exe")));
    }

    [Fact]
    public void Unsafe_locations_and_wrong_names_are_rejected_before_any_signature_check()
    {
        var verifier = new FakeVerifier { Info = MsSigned() };
        var validator = new OneDriveExecutableValidator(verifier);

        Assert.Equal(ExecutableValidation.UnsafeLocation, validator.Validate(@"\\server\share\OneDrive.exe"));
        Assert.Equal(ExecutableValidation.UnsafeLocation, validator.Validate(@"OneDrive.exe"));
        Assert.Equal(ExecutableValidation.UnsafeLocation, validator.Validate(@"..\OneDrive.exe"));
        Assert.Equal(ExecutableValidation.NotOneDrive, validator.Validate(@"C:\Windows\System32\cmd.exe"));
        Assert.Equal(ExecutableValidation.NotOneDrive, validator.Validate(""));
        Assert.Equal(ExecutableValidation.NotFound, validator.Validate(@"C:\nu\exista\OneDrive.exe"));
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public void Caching_validator_remembers_only_trusted_and_revalidates_after_file_change()
    {
        var (dir, path) = FakeExe();
        using (dir)
        {
            var verifier = new FakeVerifier { Info = MsSigned() };
            var cached = new CachingExecutableValidator(new OneDriveExecutableValidator(verifier));

            Assert.Equal(ExecutableValidation.Trusted, cached.Validate(path));
            Assert.Equal(ExecutableValidation.Trusted, cached.Validate(path));
            Assert.Equal(1, verifier.Calls);

            File.WriteAllText(path, "modificat si mai lung");     // fisier schimbat -> reverificare
            verifier.Info = new SignatureInfo(SignatureStatus.Invalid);
            Assert.Equal(ExecutableValidation.InvalidSignature, cached.Validate(path));
            Assert.Equal(2, verifier.Calls);
        }
    }

    [Theory]
    [InlineData(MsSubject, MsIssuer, true)]
    [InlineData("O=Microsoft Corporation, CN=Microsoft Corporation", "O=Microsoft Corporation", true)]
    [InlineData("CN=\"Microsoft Corporation\", O=\"Microsoft Corporation\"", MsIssuer, true)]
    [InlineData("CN=microsoft corporation, O=Microsoft Corporation", MsIssuer, false)]  // comparatie exacta
    [InlineData(null, MsIssuer, false)]
    [InlineData(MsSubject, null, false)]
    [InlineData("CN=Evil, O=Microsoft Corporation, OU=CN=Microsoft Corporation", MsIssuer, false)]
    public void Microsoft_signer_rule(string? subject, string? issuer, bool expected) =>
        Assert.Equal(expected, OneDriveExecutableValidator.IsMicrosoftSigner(subject, issuer));
}

public class WinTrustTests
{
    [Theory]
    [InlineData(0u, SignatureStatus.Trusted)]
    [InlineData(0x800B0100u, SignatureStatus.Unsigned)]       // TRUST_E_NOSIGNATURE
    [InlineData(0x800B0003u, SignatureStatus.Unsigned)]       // subject form unknown (nu este fisier semnabil)
    [InlineData(0x80096010u, SignatureStatus.Invalid)]        // TRUST_E_BAD_DIGEST (modificat)
    [InlineData(0x800B0109u, SignatureStatus.Invalid)]        // radacina neincredere
    [InlineData(0x800B0111u, SignatureStatus.Invalid)]        // respins explicit
    [InlineData(0x80092013u, SignatureStatus.Unverifiable)]   // CRYPT_E_REVOCATION_OFFLINE
    [InlineData(0x80070005u, SignatureStatus.Unverifiable)]   // acces refuzat
    [InlineData(0x80004005u, SignatureStatus.Unverifiable)]   // eroare necunoscuta
    public void WinVerifyTrust_codes_are_classified_conservatively(uint code, SignatureStatus expected) =>
        Assert.Equal(expected, WinTrustAuthenticodeVerifier.Classify(code));

    /// <summary>Un binar real semnat Microsoft: procesul de test (dotnet.exe/testhost.exe din SDK-ul Microsoft).</summary>
    private static string SignedMicrosoftBinary()
    {
        var dotnet = Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "..", "..", "..", "dotnet.exe");
        return File.Exists(dotnet) ? Path.GetFullPath(dotnet) : Environment.ProcessPath!;
    }

    [Fact]
    public void Real_microsoft_signed_binary_is_verified_by_windows()
    {
        var info = new WinTrustAuthenticodeVerifier().Verify(SignedMicrosoftBinary());

        Assert.Equal(SignatureStatus.Trusted, info.Status);
        Assert.Contains("O=Microsoft Corporation", info.SignerSubject); // dotnet.exe: CN=.NET (alta identitate Microsoft)
        Assert.False(OneDriveExecutableValidator.IsMicrosoftSigner(info.SignerSubject, info.IssuerSubject)); // regula este stricta: CN trebuie sa fie "Microsoft Corporation"
    }

    [Fact]
    public void Real_unsigned_file_is_reported_unsigned()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "OneDrive.exe");
        File.WriteAllText(file, "nu este un executabil");

        Assert.Equal(SignatureStatus.Unsigned, new WinTrustAuthenticodeVerifier().Verify(file).Status);
    }

    [Fact]
    public void Real_tampered_signed_binary_is_invalid()
    {
        using var dir = new TempDir();
        var copy = Path.Combine(dir.Path, "tampered.exe");
        File.Copy(SignedMicrosoftBinary(), copy);
        var bytes = File.ReadAllBytes(copy);
        bytes[bytes.Length / 3] ^= 0xFF; // modificare in zona hash-uita
        File.WriteAllBytes(copy, bytes);

        var status = new WinTrustAuthenticodeVerifier().Verify(copy).Status;

        Assert.Equal(SignatureStatus.Invalid, status);
    }

    [Fact]
    public void Real_validator_rejects_a_genuine_microsoft_corporation_binary_renamed_to_onedrive()
    {
        // Edge este semnat cu CN="Microsoft Corporation" (acelasi semnatar ca OneDrive) dar nu este OneDrive.
        var edge = new[]
        {
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
        }.FirstOrDefault(File.Exists);
        if (edge is null) return; // acoperirea depinde de prezenta Edge pe masina de test

        using var dir = new TempDir();
        var renamed = Path.Combine(dir.Path, "OneDrive.exe");
        File.Copy(edge, renamed);

        var result = new OneDriveExecutableValidator(new WinTrustAuthenticodeVerifier()).Validate(renamed);

        Assert.Equal(ExecutableValidation.IdentityMismatch, result);
    }

    [Fact]
    public void Real_validator_rejects_a_binary_signed_with_a_different_microsoft_identity()
    {
        using var dir = new TempDir();
        var renamed = Path.Combine(dir.Path, "OneDrive.exe");
        File.Copy(SignedMicrosoftBinary(), renamed);   // dotnet.exe: CN=.NET

        var result = new OneDriveExecutableValidator(new WinTrustAuthenticodeVerifier()).Validate(renamed);

        Assert.Equal(ExecutableValidation.UntrustedPublisher, result);
    }

    [Fact]
    public void Real_validator_rejects_tampered_and_unsigned_files_named_onedrive()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "OneDrive.exe");
        var validator = new OneDriveExecutableValidator(new WinTrustAuthenticodeVerifier());

        File.WriteAllText(path, "fals");
        Assert.Equal(ExecutableValidation.Unsigned, validator.Validate(path));

        File.Copy(SignedMicrosoftBinary(), path, overwrite: true);
        var bytes = File.ReadAllBytes(path);
        bytes[bytes.Length / 3] ^= 0xFF;
        File.WriteAllBytes(path, bytes);
        Assert.Equal(ExecutableValidation.InvalidSignature, validator.Validate(path));
    }
}

public class ProcessProbeTests
{
    private const string Me = "S-1-5-21-1-1-1-1001";
    private const string Other = "S-1-5-21-1-1-1-1002";
    private const string Good = @"C:\Fake\OneDrive.exe";

    private static (OneDriveProcessProbe Probe, FakeEnumerator Procs, FakeValidator Validator) Make()
    {
        var procs = new FakeEnumerator { CurrentSessionId = 1, CurrentUserSid = Me };
        var validator = new FakeValidator();
        validator.Results[Good] = ExecutableValidation.Trusted;
        return (new OneDriveProcessProbe(procs, validator), procs, validator);
    }

    // 6
    [Fact]
    public void Legitimate_process_of_current_user_is_running()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, 1, Me, Good));

        Assert.Equal(ProcessEvidence.Running, probe.Check().Evidence);
    }

    // 7
    [Theory]
    [InlineData(@"C:\Users\x\Downloads\OneDrive.exe", ExecutableValidation.Unsigned)]
    [InlineData(@"C:\Temp\OneDrive.exe", ExecutableValidation.InvalidSignature)]
    [InlineData(@"\\srv\share\OneDrive.exe", ExecutableValidation.UnsafeLocation)]
    [InlineData(@"C:\Temp\OneDrive.exe", ExecutableValidation.UntrustedPublisher)]
    [InlineData(@"C:\Temp\OneDrive.exe", ExecutableValidation.IdentityMismatch)]
    public void Same_name_from_untrusted_location_is_not_onedrive(string path, ExecutableValidation result)
    {
        var (probe, procs, validator) = Make();
        validator.Results[path] = result;
        procs.Processes.Add(new ProcessInfo(10, 1, Me, path));

        var check = probe.Check();

        Assert.Equal(ProcessEvidence.NotRunning, check.Evidence);
        Assert.Contains(result.ToString(), check.Detail);
    }

    // 8
    [Fact]
    public void Process_in_another_session_is_ignored()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, 2, Me, Good));

        Assert.Equal(ProcessEvidence.NotRunning, probe.Check().Evidence);
    }

    // 9
    [Fact]
    public void Process_owned_by_another_user_is_ignored()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, 1, Other, Good));

        Assert.Equal(ProcessEvidence.NotRunning, probe.Check().Evidence);
    }

    // 10
    [Fact]
    public void Restricted_owner_information_is_inconclusive_not_stopped()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, 1, null, Good));

        var check = probe.Check();

        Assert.Equal(ProcessEvidence.Inconclusive, check.Evidence);
        Assert.Contains("proprietarul", check.Detail);
    }

    // 11
    [Fact]
    public void Unreadable_image_path_is_inconclusive()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, 1, Me, null));

        var check = probe.Check();

        Assert.Equal(ProcessEvidence.Inconclusive, check.Evidence);
        Assert.Contains("calea", check.Detail);
    }

    // 12
    [Fact]
    public void No_process_means_not_running()
    {
        var (probe, _, _) = Make();
        var check = probe.Check();
        Assert.Equal(ProcessEvidence.NotRunning, check.Evidence);
        Assert.Null(check.Detail);
    }

    // 13
    [Theory]
    [InlineData(ExecutableValidation.Unverifiable)]
    [InlineData(ExecutableValidation.NotFound)]
    public void Image_that_cannot_be_verified_is_inconclusive(ExecutableValidation result)
    {
        var (probe, procs, validator) = Make();
        validator.Results[@"C:\Elsewhere\OneDrive.exe"] = result;
        procs.Processes.Add(new ProcessInfo(10, 1, Me, @"C:\Elsewhere\OneDrive.exe"));

        Assert.Equal(ProcessEvidence.Inconclusive, probe.Check().Evidence);
    }

    [Fact]
    public void Unknown_session_is_inconclusive()
    {
        var (probe, procs, _) = Make();
        procs.Processes.Add(new ProcessInfo(10, null, Me, Good));
        Assert.Equal(ProcessEvidence.Inconclusive, probe.Check().Evidence);
    }

    [Fact]
    public void Unknown_current_user_is_inconclusive()
    {
        var (probe, procs, _) = Make();
        procs.CurrentUserSid = null;
        procs.Processes.Add(new ProcessInfo(10, 1, Me, Good));
        Assert.Equal(ProcessEvidence.Inconclusive, probe.Check().Evidence);
    }

    [Fact]
    public void One_verified_process_wins_over_inconclusive_and_foreign_ones()
    {
        var (probe, procs, validator) = Make();
        validator.Results[@"C:\Bad\OneDrive.exe"] = ExecutableValidation.Unsigned;
        procs.Processes.Add(new ProcessInfo(1, 1, null, null));                     // restrictionat
        procs.Processes.Add(new ProcessInfo(2, 1, Me, @"C:\Bad\OneDrive.exe"));     // fals
        procs.Processes.Add(new ProcessInfo(3, 2, Me, Good));                       // alta sesiune
        procs.Processes.Add(new ProcessInfo(4, 1, Me, Good));                       // legitim

        Assert.Equal(ProcessEvidence.Running, probe.Check().Evidence);
    }

    [Fact]
    public void Inconclusive_wins_over_impostors_when_nothing_is_verified()
    {
        var (probe, procs, validator) = Make();
        validator.Results[@"C:\Bad\OneDrive.exe"] = ExecutableValidation.Unsigned;
        procs.Processes.Add(new ProcessInfo(1, 1, Me, @"C:\Bad\OneDrive.exe"));
        procs.Processes.Add(new ProcessInfo(2, 1, null, null));

        Assert.Equal(ProcessEvidence.Inconclusive, probe.Check().Evidence);
    }

    [Fact]
    public void Real_enumerator_reads_session_owner_and_path_of_a_current_user_process()
    {
        // Citire reala, fara a modifica nimic: explorer.exe ruleaza ca utilizatorul curent.
        var enumerator = new WindowsProcessEnumerator();
        var explorer = enumerator.FindByName("explorer");
        if (explorer.Count == 0) return; // sesiune fara shell (CI); nu exista ce verifica

        Assert.Contains(explorer, p => p.SessionId == enumerator.CurrentSessionId
                                       && p.OwnerSid == enumerator.CurrentUserSid
                                       && p.ImagePath is not null
                                       && p.ImagePath.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Real_enumerator_returns_nothing_for_a_nonexistent_process()
    {
        Assert.Empty(new WindowsProcessEnumerator().FindByName("MeridianProcesInexistent"));
    }
}

public class SecureMonitoringTests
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

        public Rig(Func<int, bool>? appears = null)
        {
            Launcher = new FakeLauncher(Process, appears);
            Service = new OneDriveMonitorService(Locator, Process, Launcher, Config, new MonitorOptions(), Log, Clock);
        }

        public Task Manual() => Service.CheckNowAsync(CancellationToken.None);
        public MonitorSnapshot Snap => Service.Current;
        public void Dispose() => Service.Dispose();
    }

    // 14
    [Theory]
    [InlineData(ExecutableValidation.Unsigned)]
    [InlineData(ExecutableValidation.InvalidSignature)]
    [InlineData(ExecutableValidation.UntrustedPublisher)]
    [InlineData(ExecutableValidation.IdentityMismatch)]
    [InlineData(ExecutableValidation.UnsafeLocation)]
    public void Untrusted_executable_is_never_launched_and_is_reported_as_problem(ExecutableValidation reason)
    {
        using var r = new Rig();
        r.Locator.Path = null;
        r.Locator.Rejected.Add((@"C:\x\OneDrive.exe", reason));

        r.Manual().GetAwaiter().GetResult();

        Assert.Equal(0, r.Launcher.Starts);
        Assert.Equal(OneDriveState.Problem, r.Snap.State);
        Assert.Equal(OneDriveMonitorService.ExecutableRejectedMessage, r.Snap.Message);
        Assert.Contains(r.Log.Lines, l => l.Contains(reason.ToString()));
    }

    [Fact]
    public async Task Unverifiable_executable_is_never_launched_and_is_unknown_not_a_problem()
    {
        using var r = new Rig();
        r.Locator.Path = null;
        r.Locator.Rejected.Add((@"C:\x\OneDrive.exe", ExecutableValidation.Unverifiable));

        await r.Manual();

        Assert.Equal(0, r.Launcher.Starts);
        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Equal(MonitorStatus.Unknown, r.Snap.Status);
        Assert.Equal(OneDriveMonitorService.ExecutableUnverifiableMessage, r.Snap.Message);
        Assert.Null(r.Snap.LastProblem);
    }

    [Fact]
    public async Task Inconclusive_process_identification_does_not_launch_or_report_stopped()
    {
        using var r = new Rig();
        r.Process.Inconclusive = true;
        r.Process.Detail = "proprietarul unui proces nu a putut fi citit (acces restricționat)";

        await r.Manual();

        Assert.Equal(0, r.Launcher.Starts);
        Assert.Equal(0, r.Locator.Calls);
        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Equal(ProcessState.Unknown, r.Snap.Process);          // nu "Oprit"
        Assert.Equal(MonitorStatus.Unknown, r.Snap.Status);          // nu verde, nu rosu
        Assert.Equal(OneDriveMonitorService.ProcessInconclusiveMessage, r.Snap.Message);
        Assert.Null(r.Snap.LastProblem);
        Assert.Contains(r.Log.Lines, l => l.Contains("acces restricționat"));
    }

    [Fact]
    public async Task Inconclusive_reason_is_logged_once_not_every_check()
    {
        using var r = new Rig();
        r.Process.Inconclusive = true;

        await r.Manual();
        await r.Manual();
        await r.Manual();

        Assert.Single(r.Log.Lines, l => l.Contains("Identificare proces OneDrive"));
    }

    [Fact]
    public async Task Previous_known_state_is_replaced_by_unknown_without_losing_last_check_or_problem_history()
    {
        using var r = new Rig();
        r.Process.Running = true;
        r.Config.State = ConfigState.Missing;
        await r.Manual();                                  // NeedsSetup (problema inregistrata)
        var problem = r.Snap.LastProblem;

        r.Process.Inconclusive = true;
        await r.Manual();

        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Equal(problem, r.Snap.LastProblem);
        Assert.NotNull(r.Snap.LastCheck);
    }

    [Fact]
    public async Task Process_becoming_inconclusive_after_launch_stops_further_attempts()
    {
        using var r = new Rig(appears: n => false);
        var calls = 0;
        r.Process.OnProbe = () =>
        {
            // initial: nu ruleaza; dupa lansare, Windows nu mai permite citirea informatiilor
            if (++calls == 2) r.Process.Inconclusive = true;
        };

        await r.Manual();

        Assert.Equal(1, r.Launcher.Starts);                 // nu se lanseaza a doua instanta
        Assert.Equal(OneDriveState.Unknown, r.Snap.State);
        Assert.Contains(r.Log.Lines, l => l.Contains("nu se mai încearcă pornirea"));
    }

    [Fact]
    public async Task Verified_running_process_reports_active_with_unverified_sync_message()
    {
        using var r = new Rig();
        r.Process.Running = true;

        await r.Manual();

        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Equal("OneDrive rulează – sincronizare neverificată.", r.Snap.Message);
        Assert.DoesNotContain("autentificat", r.Snap.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, r.Locator.Calls); // nu este nevoie de executabil cand procesul ruleaza deja
    }

    [Fact]
    public async Task Impostor_only_means_not_running_and_a_trusted_executable_is_started()
    {
        using var r = new Rig();
        r.Process.Detail = "proces cu numele OneDrive ignorat (validare: Unsigned)";

        await r.Manual();

        Assert.Equal(1, r.Launcher.Starts);
        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Contains(r.Log.Lines, l => l.Contains("ignorat"));
    }
}

public class MigrationCompatibilityTests
{
    // 17: configuratia scrisa de MVP 1/MVP 2 (fara campuri noi) ramane valida
    [Fact]
    public void Config_written_by_earlier_versions_loads_unchanged()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, """
            {
              "SchemaVersion": 1,
              "MonitoringEnabled": true,
              "StartWithWindows": false,
              "CheckIntervalMinutes": 10,
              "NotificationsEnabled": true,
              "LogRetentionDays": 30
            }
            """);

        var config = new Meridian.OneDriveMonitor.Config.ConfigService(path, new ListLog()).Load();

        Assert.Equal(10, config.CheckIntervalMinutes);
        Assert.Equal(120, config.InitialCheckDelaySeconds);          // valoare implicita pentru campul nou
        Assert.Empty(Directory.GetFiles(dir.Path, "config.corrupt-*"));
        Assert.Contains("\"CheckIntervalMinutes\": 10", File.ReadAllText(path)); // nu a fost rescris
    }

    // 18: jurnalele existente se pastreaza si se continua
    [Fact]
    public void Existing_logs_are_kept_appended_to_and_only_expired_ones_purged()
    {
        using var dir = new TempDir();
        var today = DateTime.Now;
        var existing = Path.Combine(dir.Path, $"monitor-{today:yyyyMMdd}.log");
        var recent = Path.Combine(dir.Path, $"monitor-{today.AddDays(-5):yyyyMMdd}.log");
        var expired = Path.Combine(dir.Path, $"monitor-{today.AddDays(-45):yyyyMMdd}.log");
        File.WriteAllText(existing, "linie veche\r\n");
        File.WriteAllText(recent, "recent\r\n");
        File.WriteAllText(expired, "expirat\r\n");

        var logger = new Meridian.OneDriveMonitor.Logging.FileLogger(dir.Path);
        logger.Info("linie noua");
        logger.PurgeOldLogs(30);

        var lines = File.ReadAllLines(existing);
        Assert.Equal("linie veche", lines[0]);
        Assert.Contains("linie noua", lines[1]);
        Assert.True(File.Exists(recent));
        Assert.False(File.Exists(expired));
    }

    [Fact]
    public void Runtime_is_dotnet_10()
    {
        Assert.Equal(10, Environment.Version.Major);
        Assert.Contains(".NETCoreApp,Version=v10.0",
            typeof(Meridian.OneDriveMonitor.App.AppInfo).Assembly.GetCustomAttributes(typeof(System.Runtime.Versioning.TargetFrameworkAttribute), false)
                .Cast<System.Runtime.Versioning.TargetFrameworkAttribute>().Single().FrameworkName);
    }
}
