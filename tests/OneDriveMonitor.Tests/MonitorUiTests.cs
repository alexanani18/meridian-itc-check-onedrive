using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

public class MonitorUiTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static List<string> Texts(Control root) =>
        All(root).Where(c => c.Visible).Select(c => c.Text).ToList();

    private static readonly DateTimeOffset T = new(2026, 10, 22, 14, 30, 0, TimeSpan.Zero);

    private static MonitorSnapshot Active() => new(MonitorStatus.Healthy, "ok", T,
        OneDriveState.Active, ProcessState.Running, ConfigState.Detected);

    private static MonitorSnapshot Problem() => new(MonitorStatus.Problem, "OneDrive nu a pornit după două încercări.", T,
        OneDriveState.Problem, ProcessState.NotRunning, ConfigState.NotApplicable,
        "OneDrive nu a pornit după două încercări.", T);

    // 14
    [Fact]
    public void Main_form_shows_real_state_process_config_last_check_and_last_problem()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var form = new MainForm(monitor);
            form.ShowAndActivate();

            monitor.Set(Active());
            var t = Texts(form);
            Assert.Contains("Stare: Activ", t);
            Assert.Contains("Proces OneDrive: Pornit", t);
            Assert.Contains("Configurație cont: Detectată", t);
            Assert.Contains(t, x => x.StartsWith("Ultima verificare: 22.10.2026"));
            Assert.DoesNotContain(t, x => x.StartsWith("Ultima problemă"));
            Assert.Contains(t, x => x.Contains("nu confirmă autentificarea sau sincronizarea"));

            monitor.Set(Problem());
            t = Texts(form);
            Assert.Contains("Stare: Problemă", t);
            Assert.Contains("Proces OneDrive: Oprit", t);
            Assert.Contains(t, x => x.StartsWith("Ultima problemă:") && x.Contains("nu a pornit"));
        });
    }

    [Fact]
    public void Main_form_shows_checking_indicator_and_disables_check_button_meanwhile()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var form = new MainForm(monitor);
            form.ShowAndActivate();
            var button = All(form).OfType<Button>().Single(b => b.Text == "Verifică acum");
            Assert.True(button.Enabled);
            Assert.DoesNotContain("Verificare în curs…", Texts(form));

            monitor.Set(Active() with { IsChecking = true });
            Assert.Contains("Verificare în curs…", Texts(form));
            Assert.False(button.Enabled);

            monitor.Set(Active());
            Assert.DoesNotContain("Verificare în curs…", Texts(form));
            Assert.True(button.Enabled);
        });
    }

    // 11 (UI): butonul declanseaza o verificare reala, o singura data
    [Fact]
    public void Check_now_button_triggers_one_manual_check()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var form = new MainForm(monitor);
            form.ShowAndActivate();
            All(form).OfType<Button>().Single(b => b.Text == "Verifică acum").PerformClick();

            Assert.Equal(1, monitor.CheckCalls);
        });
    }

    [Fact]
    public void Disabled_monitoring_shows_disabled_state_and_inactive_check_button()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor { IsAvailable = false, CheckInterval = null };
            monitor.Set(new MonitorSnapshot(MonitorStatus.Disabled, "Monitorizarea este dezactivată în configurație.", null,
                OneDriveState.Disabled, ProcessState.NotApplicable, ConfigState.NotApplicable));
            using var form = new MainForm(monitor);
            form.ShowAndActivate();

            Assert.Contains("Stare: Monitorizare dezactivată", Texts(form));
            Assert.False(All(form).OfType<Button>().Single(b => b.Text == "Verifică acum").Enabled);
        });
    }

    // 15
    [Fact]
    public void Tray_icon_and_text_follow_the_real_state()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var ctx = new TrayApplicationContext(monitor, new ListLog());
            var unknownIcon = ctx.Tray.Icon;

            monitor.Set(Active());
            var activeIcon = ctx.Tray.Icon;
            Assert.NotSame(unknownIcon, activeIcon);
            Assert.Contains("Activ", ctx.Tray.Text);
            Assert.Contains(ctx.Menu.Items.OfType<ToolStripMenuItem>(), i => i.Text == "Status: Activ");
            Assert.True(ctx.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text!.StartsWith("Verifică acum")).Enabled);

            monitor.Set(Problem());
            Assert.NotSame(activeIcon, ctx.Tray.Icon);
            Assert.Contains("Problemă", ctx.Tray.Text);
            Assert.True(ctx.Tray.Text.Length <= 63);

            monitor.Set(Active() with { IsChecking = true });
            Assert.Contains(ctx.Menu.Items.OfType<ToolStripMenuItem>(), i => i.Text!.Contains("verificare în curs"));
            Assert.False(ctx.Menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text!.StartsWith("Verifică acum")).Enabled);
        });
    }

    [Fact]
    public void Tray_check_now_runs_a_manual_check_only_when_monitoring_is_available()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var ctx = new TrayApplicationContext(monitor, new ListLog());
            ctx.CheckNowAsync().GetAwaiter().GetResult();
            Assert.Equal(1, monitor.CheckCalls);

            monitor.IsAvailable = false;
            ctx.CheckNowAsync().GetAwaiter().GetResult();
            Assert.Equal(1, monitor.CheckCalls);
        });
    }

    [Fact]
    public void Tray_applies_updates_raised_from_a_background_thread()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var ctx = new TrayApplicationContext(monitor, new ListLog());

            Task.Run(() => monitor.Set(Problem())).Wait();
            // BeginInvoke posteaza pe thread-ul UI: se proceseaza coada de mesaje
            Application.DoEvents();

            Assert.Contains("Problemă", ctx.Tray.Text);
        });
    }

    // 15: textul real al motorului este afisat si nu pretinde mai mult decat se verifica
    [Fact]
    public void Main_form_shows_the_unverified_sync_wording_for_an_active_state()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var form = new MainForm(monitor);
            form.ShowAndActivate();
            monitor.Set(Active() with { Message = OneDriveMonitorService.ActiveMessage });

            var t = Texts(form);
            Assert.Contains("OneDrive rulează – sincronizare neverificată.", t);
            Assert.DoesNotContain(t, x => x.Contains("sincronizat", StringComparison.OrdinalIgnoreCase)
                                          && !x.Contains("neverificat", StringComparison.OrdinalIgnoreCase)
                                          && !x.Contains("nu confirmă", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public void Main_form_shows_unknown_for_inconclusive_process_without_claiming_stopped()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            using var form = new MainForm(monitor);
            form.ShowAndActivate();
            monitor.Set(new MonitorSnapshot(MonitorStatus.Unknown, OneDriveMonitorService.ProcessInconclusiveMessage, T,
                OneDriveState.Unknown, ProcessState.Unknown, ConfigState.Unknown));

            var t = Texts(form);
            Assert.Contains("Stare: Necunoscută", t);
            Assert.Contains("Proces OneDrive: Necunoscut", t);
            Assert.DoesNotContain("Proces OneDrive: Oprit", t);
        });
    }

    [Fact]
    public void Tray_color_matrix_matches_the_spec()
    {
        Assert.Equal(StatusPalette.ColorFor(MonitorStatus.Healthy), Color.FromArgb(46, 160, 67)); // verde
        Assert.NotEqual(StatusPalette.ColorFor(MonitorStatus.Problem), StatusPalette.ColorFor(MonitorStatus.Unknown));
        Assert.NotEqual(StatusPalette.ColorFor(MonitorStatus.Disabled), StatusPalette.ColorFor(MonitorStatus.Healthy));
    }
}
