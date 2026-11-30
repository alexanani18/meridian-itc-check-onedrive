using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.Diagnostics;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Migration;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor;

internal static class Program
{
    private const int ExitOk = 0;
    private const int ExitFatal = 1;
    private const int ExitGuardFailed = 2;
    // Coduri folosite de installer (installer/MeridianOneDriveMonitor.iss).
    internal const int ExitInstanceRunning = 3;
    internal const int ExitOperationFailed = 4;

    // Comenzi fara interfata, apelate doar de installer.
    internal const string ShutdownArgument = "--shutdown";
    internal const string EnableStartupArgument = "--enable-startup";
    internal const string SilentArgument = "--silent";

    [STAThread]
    private static int Main(string[] args)
    {
        var log = new FileLogger(AppPaths.LogsDirectory);
        SingleInstanceGuard? guard = null;
        SingleInstanceGuard? legacyGuard = null;
        var decision = StartDecision.Proceed;

        try
        {
            // Nu achizitioneaza mutex-ul: doar cere instantei existente sa se opreasca si asteapta.
            if (HasArgument(args, ShutdownArgument))
                return RequestShutdown(SingleInstanceGuard.DefaultName(), ShutdownSignal.DefaultName(), TimeSpan.FromSeconds(30), log);

            var enableStartup = HasArgument(args, EnableStartupArgument);
            var silent = HasArgument(args, SilentArgument);

            // Protectia de instanta unica este verificata prima, pentru ca o a doua
            // instanta sa nu atinga fisierul de configurare (creare/redenumire).
            try
            {
                decision = Decide(SingleInstanceGuard.DefaultName(), SingleInstanceGuard.LegacyName(), IsUninstallRequest(args) || enableStartup, out guard, out legacyGuard);
                if (decision == StartDecision.AnotherInstance)
                {
                    if (enableStartup || (silent && IsUninstallRequest(args)))
                    {
                        log.Warn("Comanda installerului nu a rulat: aplicația este pornită.");
                        return ExitInstanceRunning;
                    }

                    if (IsUninstallRequest(args))
                    {
                        ApplicationConfiguration.Initialize();
                        MessageBox.Show("Meridian OneDrive Monitor rulează. Închide-l din meniul System Tray (Închide aplicația), " +
                                        "după ce ai dezactivat pornirea automată din Setări, apoi repetă dezinstalarea.",
                            AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return ExitOk;
                    }

                    // Lansarile periodice ale programatorului (la fiecare 5 minute) nu trebuie sa umple jurnalul.
                    if (!IsScheduledLaunch(args))
                        log.Info("Instanță suplimentară detectată; se închide fără a porni un al doilea monitor.");
                    return ExitOk;
                }
            }
            catch (Exception ex)
            {
                log.Error("Nu s-a putut verifica instanța unică; aplicația nu pornește.", ex);
                return ExitGuardFailed;
            }

            if (IsUninstallRequest(args)) return RunUninstall(log, silent);
            if (enableStartup) return RunEnableStartup(log);

            if (decision == StartDecision.LegacyRunning)
            {
                log.Warn("O instanță a versiunii anterioare rulează; această instanță se închide fără a porni un al doilea monitor.");
                if (!IsScheduledLaunch(args))
                {
                    ApplicationConfiguration.Initialize();
                    MessageBox.Show(LegacyRunningMessage, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                return ExitOk;
            }

            log.Info($"Pornire {AppInfo.Name} v{AppInfo.Version}{(IsScheduledLaunch(args) ? " (lansată de Task Scheduler)" : "")}.");

            // Migrarea datelor anterioare ruleaza INAINTE de prima citire a configuratiei (altfel s-ar crea una implicita).
            new LegacyDataMigrator(log).Run(AppPaths.LegacyDataDirectory, AppPaths.DataDirectory);

            var configService = new ConfigService(AppPaths.ConfigFile, log);
            var config = configService.Load();
            log.PurgeOldLogs(config.LogRetentionDays);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => log.Error("Excepție neprinsă în interfață.", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                log.Error("Excepție fatală neprinsă.", e.ExceptionObject as Exception);
            // Task-uri abandonate cu eroare: se jurnalizeaza (fara a opri aplicatia) in loc sa dispara neobservate.
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                log.Error("Excepție neobservată într-un task de fundal.", e.Exception?.GetBaseException());
                e.SetObserved();
            };

            ApplicationConfiguration.Initialize();

            // Validatorul fara cache este folosit la lansare (verificare proaspata); cel cu cache pentru verificarile periodice.
            var validator = new OneDriveExecutableValidator(new WinTrustAuthenticodeVerifier());
            var cachedValidator = new CachingExecutableValidator(validator);
            var locator = new OneDriveLocator(cachedValidator);
            var launcher = new OneDriveLauncher(validator);

            // Istoric si notificari: scrieri/afisari pe un thread de fundal serial, ca motorul sa nu astepte niciodata dupa ele.
            var historyStore = new JsonLinesHistoryStore(AppPaths.HistoryFile);
            var history = new HistoryRecorder(historyStore, log);
            history.RunRetention(config.LogRetentionDays);
            history.Record(HistoryEventType.MonitorStarted, "Monitor pornit", $"Versiunea {AppInfo.Version}.");

            using var monitor = new OneDriveMonitorService(
                locator,
                new OneDriveProcessProbe(new WindowsProcessEnumerator(), cachedValidator),
                launcher,
                new OneDriveConfigProbe(new RegistryAccountsReader()),
                MonitorOptions.FromConfig(config), log, sink: history);

            using var queue = new BackgroundQueue(log);
            using var toast = new WindowsToastService(log);
            var policy = new NotificationPolicy(new JsonNotificationStateStore(AppPaths.NotificationStateFile, log),
                () => DateTimeOffset.Now, log);
            var coordinator = new NotificationCoordinator(policy, toast, history, () => configService.Current, log);
            monitor.Changed += (_, _) =>
            {
                var snapshot = monitor.Current;
                queue.Enqueue(() => { history.OnSnapshot(snapshot); coordinator.OnSnapshot(snapshot); });
            };

            using var probe = new HttpConnectivityProbe();
            using var connectivity = new ConnectivityMonitor(probe, new SystemDelayProvider(), log,
                initialDelay: TimeSpan.FromSeconds(config.InitialCheckDelaySeconds));
            connectivity.Changed += (_, change) => queue.Enqueue(() => coordinator.OnConnectivity(change));
            connectivity.FirstOnline += (_, _) => queue.Enqueue(coordinator.OnConnectivityVerified);

            // Pornirea automata: sarcina proprie din Task Scheduler (sursa principala de adevar), cu locatie stabila pentru exe.
            var currentExe = Environment.ProcessPath ?? "";
            var scheduler = new ComTaskSchedulerClient();
            Func<string> userName = () => System.Security.Principal.WindowsIdentity.GetCurrent().Name;
            Func<string?> userSid = () => System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
            // Cat timp sarcina anterioara (demonstrabil a aplicatiei) este activa, pornirea automata noua nu se activeaza (ar fi doua sarcini).
            var legacyTasks = new LegacyTaskInspector(scheduler, userName, userSid);
            var startup = NewStartupService(scheduler, currentExe, log, legacyTasks.ActiveConflict);
            // Sarcina anterioara: migrata doar daca apartine demonstrabil aplicatiei anterioare (vezi LegacyTaskMigrator).
            new LegacyTaskMigrator(scheduler, startup, userName, userSid, log, enable: startup.EnableForMigration).Run();
            ReconcileStartup(startup, configService, history, log);

            // Inregistrari Toast orfane (executabil mutat/sters): doar cele proprii, in fundal.
            var toastMaintenance = new ToastRegistrationMaintenance(new WindowsToastRegistry(), log);
            queue.Enqueue(() =>
            {
                toastMaintenance.CleanOrphans(currentExe);
                toastMaintenance.CleanLegacyOrphans(currentExe);
                log.Info("Înregistrare Toast pentru executabilul curent: " +
                         (toastMaintenance.HasRegistrationFor(currentExe) ? "prezentă." : "absentă (se creează la prima notificare)."));
            });

            var settings = new SettingsService(configService, monitor, connectivity, history, log, startup);
            var diagnostics = new DiagnosticsService(monitor, () => configService.Current, startup.GetStatus,
                toast.GetWindowsState, () => Environment.ProcessPath ?? "", AppPaths.LogsDirectory);
            using var context = new TrayApplicationContext(monitor, log, new AppServices(historyStore, settings,
                () => startup.GetExitInfo(configService.Current.MonitoringEnabled).Message, diagnostics));

            var actions = new ToastActionHandler(monitor, locator, launcher, () => configService.Current,
                () => context.PostToUi(context.ShowMainWindow), log);
            toast.ActionInvoked += actions.Handle;

            using var shutdownSignal = new ShutdownSignal(ShutdownSignal.DefaultName(), context.RequestInstallerShutdown);

            monitor.Start();
            if (config.MonitoringEnabled) connectivity.Start();
            Application.Run(context);

            // Oprire controlata: anuleaza verificarile in curs inainte de a elibera restul.
            // Inchidere ceruta de utilizator: prima repornire peste ~5 minute. Nu la logoff/shutdown.
            if (context.ExitReason == ExitReason.UserRequested)
                startup.ScheduleRestart(configService.Current.MonitoringEnabled);

            connectivity.Stop();
            monitor.Dispose();
            history.Record(HistoryEventType.MonitorStopped, "Monitor oprit", context.ExitReason switch
            {
                ExitReason.SessionEnding => "Închidere Windows (logoff/shutdown).",
                ExitReason.InstallerRequested => "Închidere cerută de installer (actualizare sau dezinstalare).",
                _ => "Închidere confirmată de utilizator.",
            });

            log.Info("Aplicația a fost închisă.");
            return ExitOk;
        }
        catch (Exception ex)
        {
            log.Error("Eroare fatală la pornire.", ex);
            // Lansat de Task Scheduler (fara utilizator in fata): doar jurnal, fara fereastra nedorita.
            if (!IsScheduledLaunch(args))
                MessageBox.Show(
                    "Meridian OneDrive Monitor nu a putut porni. Detalii în fișierul de jurnal.",
                    AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return ExitFatal;
        }
        finally
        {
            legacyGuard?.Dispose();
            guard?.Dispose();
        }
    }

    internal enum StartDecision { Proceed, AnotherInstance, LegacyRunning }

    /// <summary>
    /// Protectia de instanta unica si fata de versiunea anterioara, indiferent de ordinea de pornire: instanta Meridian detine SI mutex-ul
    /// versiunii anterioare. Daca acesta exista deja, versiunea anterioara ruleaza (nu o oprim si nu pornim un al doilea monitor).
    /// Daca nu exista, il detinem cat timp rulam, deci o lansare ulterioara a executabilului anterior (manuala sau din sarcina veche)
    /// vede o instanta existenta si iese singura, fara a modifica binarul vechi. Dezinstalarea nu este blocata de versiunea anterioara.
    /// </summary>
    internal static StartDecision Decide(string name, string legacyName, bool uninstall,
        out SingleInstanceGuard? guard, out SingleInstanceGuard? legacyGuard)
    {
        legacyGuard = null;
        if (!SingleInstanceGuard.TryAcquire(name, out guard)) return StartDecision.AnotherInstance;
        if (uninstall) return StartDecision.Proceed;

        if (SingleInstanceGuard.TryAcquire(legacyName, out legacyGuard)) return StartDecision.Proceed;

        guard!.Dispose();   // nu pastram mutex-ul nou cand versiunea anterioara ruleaza
        guard = null;
        return StartDecision.LegacyRunning;
    }

    internal const string LegacyRunningMessage =
        "Rulează deja o versiune anterioară a aplicației de monitorizare OneDrive, deci " + AppInfo.Name + " nu a pornit " +
        "(două aplicații ar monitoriza același OneDrive).\n\n" +
        "Ce ai de făcut:\n" +
        "1. În versiunea anterioară deschide Setări și dezactivează pornirea automată (dacă este activată).\n" +
        "2. Închide-o din meniul System Tray (Închide aplicația).\n" +
        "3. Pornește din nou " + AppInfo.Name + ".\n\n" +
        "Nu opri alte procese și nu șterge fișiere; configurația și istoricul se păstrează.";

    internal static bool IsUninstallRequest(string[] args) =>
        args.Any(a => string.Equals(a, UninstallCommand.Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>Curatarea proprie la dezinstalare (rulata explicit de utilizator, vezi docs/GHID-DEZINSTALARE.md).</summary>
    /// <param name="silent">Rulata de installer: fara confirmare si fara ferestre; rezultatul este codul de iesire.</param>
    private static int RunUninstall(FileLogger log, bool silent)
    {
        if (!silent) ApplicationConfiguration.Initialize();
        var currentExe = Environment.ProcessPath ?? "";
        var stable = new StableLocation(AppPaths.AppDirectory);
        var startup = NewStartupService(new ComTaskSchedulerClient(), currentExe, log);
        var cleaner = new OwnedResourcesCleaner(startup, new ToastRegistrationMaintenance(new WindowsToastRegistry(), log), stable, log);
        var command = new UninstallCommand(cleaner, stable, currentExe, silent
            ? _ => true
            : question => MessageBox.Show(question, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);

        log.Info(silent ? "Dezinstalare cerută de installer (--uninstall --silent)." : "Dezinstalare cerută explicit (--uninstall).");
        var outcome = command.Run();
        log.Info($"Dezinstalare: {outcome}. {command.Message}");
        if (!silent)
        {
            MessageBox.Show(command.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return ExitOk;
        }

        return outcome == UninstallOutcome.Done && command.Summary?.TaskRemoved == true ? ExitOk : ExitOperationFailed;
    }

    /// <summary>
    /// Activarea pornirii automate din installer, prin mecanismul existent (sarcina proprie din Task Scheduler), pentru executabilul
    /// instalat (fara copia din locatia stabila). Preferinta din config.json se aliniaza; monitorizarea ramane cum a fost setata.
    /// </summary>
    private static int RunEnableStartup(FileLogger log)
    {
        new LegacyDataMigrator(log).Run(AppPaths.LegacyDataDirectory, AppPaths.DataDirectory);
        var configService = new ConfigService(AppPaths.ConfigFile, log);
        var config = configService.Load();

        var scheduler = new ComTaskSchedulerClient();
        var legacyTasks = new LegacyTaskInspector(scheduler,
            () => System.Security.Principal.WindowsIdentity.GetCurrent().Name,
            () => System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value);
        var startup = NewStartupService(scheduler, Environment.ProcessPath ?? "", log, legacyTasks.ActiveConflict);

        var result = startup.Enable(copyToStableLocation: false, config.MonitoringEnabled);
        if (!result.Success)
        {
            log.Warn("Pornirea automată nu a putut fi activată din installer: " + result.Error);
            return ExitOperationFailed;
        }

        if (!config.StartWithWindows)
        {
            var updated = config.Clone();
            updated.StartWithWindows = true;
            configService.Save(updated);
        }

        log.Info("Pornirea automată a fost activată din installer.");
        return ExitOk;
    }

    /// <summary>Cere instantei care ruleaza sa se opreasca controlat si asteapta eliberarea mutex-ului de instanta unica.</summary>
    internal static int RequestShutdown(string guardName, string signalName, TimeSpan timeout, ILog log)
    {
        // O instanta abia pornita detine mutex-ul inainte sa asculte semnalul: semnalul se reincearca pana la expirare.
        var signaled = false;
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (!SingleInstanceGuard.IsHeldElsewhere(guardName)) return ExitOk;
            if (DateTime.UtcNow >= deadline) break;
            if (!signaled) signaled = ShutdownSignal.Request(signalName);
            Thread.Sleep(200);
        }

        log.Warn(signaled
            ? "Închidere cerută de installer: instanța pornită nu s-a oprit în timpul alocat."
            : "Închidere cerută de installer: instanța pornită nu acceptă închiderea automată (versiune anterioară).");
        return ExitInstanceRunning;
    }

    private static StartupService NewStartupService(ITaskSchedulerClient scheduler, string currentExe, ILog log,
        Func<string?>? legacyConflict = null) =>
        new(scheduler, new StableLocation(AppPaths.AppDirectory), () => currentExe,
            () => System.Security.Principal.WindowsIdentity.GetCurrent().Name, log,
            legacyConflict: legacyConflict, isInstalledExecutable: InstalledLocation.IsInstalledExecutable);

    private static bool HasArgument(string[] args, string argument) =>
        args.Any(a => string.Equals(a, argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lansare facuta de sarcina din Task Scheduler (argumentul fix --scheduled).</summary>
    internal static bool IsScheduledLaunch(string[] args) =>
        args.Any(a => string.Equals(a, TaskDefinition.ScheduledArgument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Task Scheduler este sursa principala: preferinta din config.json se aliniaza starii efective cand diferenta
    /// este neechivoca (ex. configuratie recreata dupa corupere). O problema de configurare nu se „repara” in tacere.
    /// </summary>
    internal static void ReconcileStartup(IStartupService startup, ConfigService configService, HistoryRecorder history, ILog log)
    {
        try
        {
            var status = startup.GetStatus();
            var config = configService.Current;
            log.Info($"Pornire automată (Task Scheduler): {status.State}, supraveghere: {(status.SupervisionActive ? "activă" : "inactivă")}.");

            // Supravegherea periodica urmareste monitorizarea: dupa o configuratie recreata/editata manual nu trebuie sa repornim
            // aplicatia in fundal cand monitorizarea este dezactivata (si invers). Nu face nimic cand starea este deja consecventa.
            if (status.State == StartupState.Enabled && status.SupervisionActive != config.MonitoringEnabled)
            {
                var sync = startup.SyncSupervision(config.MonitoringEnabled);
                log.Info(sync.Success ? "Supravegherea automată a fost aliniată la setarea de monitorizare."
                                      : "Supravegherea automată nu a putut fi aliniată: " + sync.Error);
            }

            switch (status.State)
            {
                case StartupState.Enabled when !config.StartWithWindows:
                case StartupState.NotConfigured when config.StartWithWindows:
                    var aligned = config.Clone();
                    aligned.StartWithWindows = status.State == StartupState.Enabled;
                    configService.Save(aligned);
                    log.Info("Preferința de pornire automată a fost aliniată la starea reală din Task Scheduler.");
                    break;

                case StartupState.NeedsRepair or StartupState.Conflict when config.StartWithWindows:
                    log.Warn("Pornirea automată necesită atenție: " + status.Problem);
                    history.Record(HistoryEventType.StartupProblem, "Pornire automată cu probleme", status.Problem);
                    break;
            }
        }
        catch (Exception ex)
        {
            log.Error("Verificarea pornirii automate a eșuat; aplicația continuă.", ex);
        }
    }
}
