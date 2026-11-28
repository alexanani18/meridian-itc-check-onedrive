using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

public class MonitorTests
{
    [Fact]
    public void Placeholder_never_reports_healthy_or_a_last_check()
    {
        var monitor = new PlaceholderMonitorService(monitoringEnabled: true);

        Assert.Equal(MonitorStatus.Unknown, monitor.Current.Status);
        Assert.Null(monitor.Current.LastCheck);
        Assert.False(monitor.IsAvailable);
        Assert.Contains("nu este implementată", monitor.Current.Message);
        Assert.ThrowsAsync<NotSupportedException>(() => monitor.CheckNowAsync(CancellationToken.None));
    }

    [Fact]
    public void Placeholder_is_disabled_when_config_disables_monitoring()
    {
        Assert.Equal(MonitorStatus.Disabled, new PlaceholderMonitorService(false).Current.Status);
    }
}

public class UiTests
{
    [Fact]
    public void Main_form_shows_unknown_state_and_disabled_actions()
    {
        Sta.Run(() =>
        {
            using var form = new MainForm(new PlaceholderMonitorService(true));
            var labels = AllControls(form).OfType<Label>().Select(l => l.Text).ToList();
            var buttons = AllControls(form).OfType<Button>().ToDictionary(b => b.Text);

            Assert.Contains("Stare: Necunoscută", labels);
            Assert.Contains(labels, t => t.Contains("Monitorizarea nu este încă disponibilă"));
            Assert.Contains("Ultima verificare: Niciodată", labels);
            Assert.Equal(3, buttons.Count);
            Assert.All(buttons.Values, b => Assert.False(b.Enabled));
            Assert.DoesNotContain(labels, t => t.Contains("normală"));
        });
    }

    [Fact]
    public void Minimize_and_close_button_hide_the_window_without_disposing_it()
    {
        Sta.Run(() =>
        {
            using var form = new MainForm(new PlaceholderMonitorService(true));
            form.ShowAndActivate();
            Assert.True(form.Visible);

            form.WindowState = FormWindowState.Minimized;
            Assert.False(form.Visible);

            form.ShowAndActivate();
            Assert.True(form.Visible);
            Assert.Equal(FormWindowState.Normal, form.WindowState);

            form.Close(); // echivalent cu butonul X
            Assert.False(form.Visible);
            Assert.False(form.IsDisposed);

            form.ShowAndActivate();
            Assert.True(form.Visible);
        });
    }

    [Fact]
    public void Tray_menu_has_required_items_and_unimplemented_ones_are_disabled()
    {
        Sta.Run(() =>
        {
            using var ctx = new TrayApplicationContext(new PlaceholderMonitorService(true), new ListLog());
            var items = ctx.Menu.Items.OfType<ToolStripMenuItem>().ToDictionary(i => i.Text!);

            Assert.True(ctx.Tray.Visible);
            Assert.True(items["Deschide aplicația"].Enabled);
            Assert.True(items["Închide aplicația"].Enabled);
            Assert.Contains(items.Values, i => i.Text!.StartsWith("Status:") && !i.Enabled);
            foreach (var name in new[] { "Verifică acum", "Istoric", "Setări" })
            {
                var item = items.Values.Single(i => i.Text!.StartsWith(name));
                Assert.False(item.Enabled);
                Assert.Contains("indisponibil", item.Text);
            }
            Assert.Contains("Necunoscută", ctx.Tray.Text);
        });
    }

    [Fact]
    public void Opening_window_creates_it_lazily_and_exit_can_be_cancelled_or_confirmed()
    {
        Sta.Run(() =>
        {
            var log = new ListLog();
            using var ctx = new TrayApplicationContext(new PlaceholderMonitorService(true), log);
            Assert.Null(ctx.MainWindow);

            ctx.ShowMainWindow();
            Assert.True(ctx.MainWindow!.Visible);

            var exited = false;
            ctx.ThreadExit += (_, _) => exited = true;

            ctx.ConfirmExit = () => false;
            ctx.RequestExit();
            Assert.False(exited);
            Assert.NotNull(ctx.MainWindow);
            Assert.False(ctx.MainWindow!.IsDisposed);

            ctx.ConfirmExit = () => true;
            ctx.RequestExit();
            Assert.True(exited);
            Assert.True(ctx.MainWindow!.IsDisposed);
            Assert.Contains(log.Lines, l => l.Contains("anulată"));
            Assert.Contains(log.Lines, l => l.Contains("confirmată"));
        });
    }

    [Fact]
    public void Confirm_dialog_has_required_text_and_buttons_with_cancel_default()
    {
        Sta.Run(() =>
        {
            using var dialog = new ConfirmExitDialog();
            var texts = AllControls(dialog).Select(c => c.Text).ToList();

            Assert.Contains("Închide Meridian OneDrive Monitor?", texts);          // MVP 4: titlul cerut
            Assert.Contains(texts, t => t.Contains("Monitorizarea va fi oprită temporar."));   // MVP 4: fara promisiune de repornire implicita
            Assert.Contains("Da, închide", texts);
            Assert.Contains("Anulează", texts);
            Assert.Equal("Anulează", ((Button)dialog.AcceptButton!).Text);
        });
    }

    [Fact]
    public void Each_status_has_a_distinct_color_and_a_valid_icon()
    {
        var colors = Enum.GetValues<MonitorStatus>().Select(StatusPalette.ColorFor).Distinct().Count();
        Assert.Equal(4, colors);

        foreach (var status in Enum.GetValues<MonitorStatus>())
        {
            using var icon = StatusPalette.CreateIcon(status);
            Assert.True(icon.Width > 0);
        }
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in AllControls(c)) yield return child;
        }
    }
}
