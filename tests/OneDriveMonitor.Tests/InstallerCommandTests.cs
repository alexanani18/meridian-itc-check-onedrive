using Meridian.OneDriveMonitor;
using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.Tests;

/// <summary>Comenzile folosite de installer: inchidere controlata, detectarea folderului instalat.</summary>
public class InstallerCommandTests
{
    private static string Unique(string kind) => $@"Local\Meridian.Test.{kind}.{Guid.NewGuid():N}";

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Meridian-ITC\OneDriveMonitor\MeridianOneDriveMonitor.exe", @"C:\Users\u\AppData\Local\Programs\Meridian-ITC\OneDriveMonitor\", true)]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Meridian-ITC\OneDriveMonitor\MeridianOneDriveMonitor.exe", @"c:\users\u\appdata\local\programs\meridian-itc\onedrivemonitor", true)]
    [InlineData(@"C:\Users\u\Downloads\MeridianOneDriveMonitor.exe", @"C:\Users\u\AppData\Local\Programs\Meridian-ITC\OneDriveMonitor\", false)]
    [InlineData(@"C:\Programs\OneDriveMonitor\Sub\MeridianOneDriveMonitor.exe", @"C:\Programs\OneDriveMonitor\", false)]
    [InlineData(@"C:\Programs\OneDriveMonitor2\MeridianOneDriveMonitor.exe", @"C:\Programs\OneDriveMonitor", false)]
    [InlineData(@"C:\Programs\OneDriveMonitor\MeridianOneDriveMonitor.exe", null, false)]
    [InlineData(@"C:\Programs\OneDriveMonitor\MeridianOneDriveMonitor.exe", "", false)]
    [InlineData(@"C:\Programs\OneDriveMonitor\MeridianOneDriveMonitor.exe", @"relative\path", false)]
    [InlineData(null, @"C:\Programs\OneDriveMonitor\", false)]
    public void Installed_location_matches_only_the_registered_folder(string? exe, string? installLocation, bool expected) =>
        Assert.Equal(expected, InstalledLocation.Contains(exe, installLocation));

    [Fact]
    public void Installed_executable_needs_no_stable_location_choice()
    {
        using var dir = new TempDir();
        var exe = Path.Combine(dir.Path, "Programs", StableLocation.ExecutableName);
        var stable = new StableLocation(Path.Combine(dir.Path, "App"));

        StartupService Create(Func<string, bool>? installed) =>
            new(new FakeTaskScheduler(), stable, () => exe, () => "PC\\user", new ListLog(), isInstalledExecutable: installed);

        Assert.True(Create(null).NeedsLocationChoice);                 // comportamentul existent (exe neinstalat)
        Assert.True(Create(_ => false).NeedsLocationChoice);
        Assert.False(Create(path => path == exe).NeedsLocationChoice);  // exe instalat: se foloseste direct
    }

    [Fact]
    public void Shutdown_request_without_a_running_instance_succeeds_immediately()
    {
        var result = Program.RequestShutdown(Unique("Guard"), Unique("Signal"), TimeSpan.FromSeconds(5), new ListLog());
        Assert.Equal(0, result);
    }

    [Fact]
    public void Shutdown_request_signals_the_running_instance_and_waits_until_it_exits()
    {
        var guardName = Unique("Guard");
        var signalName = Unique("Signal");

        // Mutex-ul este legat de thread: instanta simulata il detine si il elibereaza pe propriul thread.
        using var acquired = new ManualResetEventSlim();
        using var stop = new ManualResetEventSlim();
        var instance = new Thread(() =>
        {
            SingleInstanceGuard.TryAcquire(guardName, out var owned);
            using var signal = new ShutdownSignal(signalName, stop.Set);
            acquired.Set();
            stop.Wait(TimeSpan.FromSeconds(10));
            owned!.Dispose();
        });
        instance.Start();
        Assert.True(acquired.Wait(TimeSpan.FromSeconds(5)));

        var result = Program.RequestShutdown(guardName, signalName, TimeSpan.FromSeconds(10), new ListLog());

        Assert.Equal(0, result);
        Assert.True(stop.IsSet);
        instance.Join();
    }

    [Fact]
    public void Shutdown_request_reaches_an_instance_that_starts_listening_after_taking_the_mutex()
    {
        var guardName = Unique("Guard");
        var signalName = Unique("Signal");
        using var acquired = new ManualResetEventSlim();
        using var stop = new ManualResetEventSlim();
        var instance = new Thread(() =>
        {
            SingleInstanceGuard.TryAcquire(guardName, out var owned);
            acquired.Set();
            Thread.Sleep(800);   // initializarea aplicatiei, inainte de a asculta semnalul
            using var signal = new ShutdownSignal(signalName, stop.Set);
            stop.Wait(TimeSpan.FromSeconds(10));
            owned!.Dispose();
        });
        instance.Start();
        Assert.True(acquired.Wait(TimeSpan.FromSeconds(5)));

        var result = Program.RequestShutdown(guardName, signalName, TimeSpan.FromSeconds(10), new ListLog());

        Assert.Equal(0, result);
        instance.Join();
    }

    [Fact]
    public void Shutdown_request_reports_an_instance_that_does_not_listen()
    {
        var guardName = Unique("Guard");
        Assert.True(SingleInstanceGuard.TryAcquire(guardName, out var guard));
        try
        {
            var log = new ListLog();
            var result = Program.RequestShutdown(guardName, Unique("Signal"), TimeSpan.FromSeconds(1), log);
            Assert.Equal(Program.ExitInstanceRunning, result);
            Assert.True(SingleInstanceGuard.IsHeldElsewhere(guardName));   // nu este oprit nimic fortat
        }
        finally { guard!.Dispose(); }
    }

    [Fact]
    public void Shutdown_request_times_out_when_the_instance_stays_running()
    {
        var guardName = Unique("Guard");
        var signalName = Unique("Signal");
        Assert.True(SingleInstanceGuard.TryAcquire(guardName, out var guard));
        using var signal = new ShutdownSignal(signalName, () => { });   // primeste semnalul, dar nu se opreste
        try
        {
            var result = Program.RequestShutdown(guardName, signalName, TimeSpan.FromMilliseconds(600), new ListLog());
            Assert.Equal(Program.ExitInstanceRunning, result);
        }
        finally { guard!.Dispose(); }
    }

    [Fact]
    public void Installer_shutdown_closes_the_tray_without_confirmation_or_restart()
    {
        Sta.Run(() =>
        {
            var log = new ListLog();
            using var ctx = new TrayApplicationContext(new FakeMonitor(), log);
            var confirmAsked = false;
            ctx.ConfirmExit = () => { confirmAsked = true; return true; };
            var exited = false;
            ctx.ThreadExit += (_, _) => exited = true;

            ctx.RequestInstallerShutdown();

            Assert.False(confirmAsked);
            Assert.True(exited);
            Assert.Equal(ExitReason.InstallerRequested, ctx.ExitReason);   // Program nu programeaza repornirea
            Assert.Contains(log.Lines, l => l.Contains("installer"));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Installer_shutdown_while_the_exit_dialog_is_open_wins_over_the_dialog_answer(bool userConfirms)
    {
        Sta.Run(() =>
        {
            using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog());
            ctx.ConfirmExit = () => { ctx.RequestInstallerShutdown(); return userConfirms; };

            ctx.RequestExit();

            Assert.Equal(ExitReason.InstallerRequested, ctx.ExitReason);   // nu UserRequested: nicio repornire programata
        });
    }

    [Fact]
    public void Installer_shutdown_after_a_user_confirmed_exit_does_not_change_the_reason()
    {
        Sta.Run(() =>
        {
            using var ctx = new TrayApplicationContext(new FakeMonitor(), new ListLog());
            ctx.ConfirmExit = () => true;
            ctx.RequestExit();
            ctx.RequestInstallerShutdown();
            Assert.Equal(ExitReason.UserRequested, ctx.ExitReason);
        });
    }
}
