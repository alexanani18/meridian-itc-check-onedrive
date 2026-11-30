using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.App;

/// <summary>
/// Detine iconita din System Tray, meniul si fereastra principala (creata la prima deschidere).
/// Aplicatia nu are fereastra la pornire si se inchide doar prin „Închide aplicația”.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext, IFormActions
{
    private const string Unavailable = " (indisponibil)";

    private readonly IMonitorService _monitor;
    private readonly ILog _log;
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _statusItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _checkNowItem = new("Verifică acum" + Unavailable) { Enabled = false };
    private readonly Control _marshal = new(); // da acces la thread-ul UI pentru notificarile venite din fundal
    private readonly Dictionary<MonitorStatus, Icon> _icons = new();
    private readonly AppServices? _services;
    private MainForm? _mainForm;
    private HistoryForm? _historyForm;
    private SettingsForm? _settingsForm;
    private DiagnosticsForm? _diagnosticsForm;
    private bool _exiting;

    /// <summary>Inlocuibil in teste; implicit afiseaza dialogul de confirmare.</summary>
    public Func<bool> ConfirmExit { get; set; }

    /// <summary>Motivul inchiderii: la cererea utilizatorului se programeaza repornirea; la logoff/shutdown nu.</summary>
    public ExitReason ExitReason { get; private set; }

    public TrayApplicationContext(IMonitorService monitor, ILog log, AppServices? services = null)
    {
        _monitor = monitor;
        _services = services;
        ConfirmExit = () => ShowConfirmDialog(_services?.ExitMessage?.Invoke());
        _log = log;

        _ = _marshal.Handle; // creeaza handle-ul pe thread-ul UI

        foreach (var status in Enum.GetValues<MonitorStatus>())
            _icons[status] = StatusPalette.CreateIcon(status);

        BuildMenu();
        _tray = new NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = _icons[monitor.Current.Status],
            Text = TooltipText(monitor.Current),
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ShowMainWindow();
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;

        _monitor.Changed += OnMonitorChanged;
        RefreshStatus();
        _log.Info("System Tray inițializat.");
    }

    public NotifyIcon Tray => _tray;
    public ContextMenuStrip Menu => _menu;
    public MainForm? MainWindow => _mainForm;

    /// <summary>Verificare manuala imediata (nu face nimic daca monitorizarea nu este activa).</summary>
    public async Task CheckNowAsync()
    {
        if (!_monitor.IsAvailable) return;
        try { await _monitor.CheckNowAsync(CancellationToken.None); }
        catch (Exception ex) { _log.Error("Verificarea manuală a eșuat.", ex); }
    }

    /// <summary>Executa o actiune pe thread-ul UI din orice thread (ex. clickuri pe notificari).</summary>
    public void PostToUi(Action action)
    {
        try
        {
            if (_marshal.IsDisposed) return;
            if (_marshal.InvokeRequired) _marshal.BeginInvoke(action);
            else action();
        }
        catch (InvalidOperationException) { /* aplicatia se inchide */ }
    }

    public HistoryForm? HistoryWindow => _historyForm;
    public SettingsForm? SettingsWindow => _settingsForm;
    public DiagnosticsForm? DiagnosticsWindow => _diagnosticsForm;

    public void ShowDiagnostics()
    {
        if (_exiting || _services?.Diagnostics is not { } diagnostics) return;
        try
        {
            if (_diagnosticsForm is null || _diagnosticsForm.IsDisposed)
                _diagnosticsForm = new DiagnosticsForm(diagnostics, () => _monitor.CheckNowAsync(CancellationToken.None),
                    () => _monitor.IsAvailable, _log);
            ShowSecondary(_diagnosticsForm);
        }
        catch (Exception ex) { _log.Error("Fereastra Diagnostic nu a putut fi deschisă.", ex); }
    }

    public void ShowHistory()
    {
        if (_exiting || _services is null) return;
        try
        {
            if (_historyForm is null || _historyForm.IsDisposed)
                _historyForm = new HistoryForm(_services.HistoryStore, _log);
            ShowSecondary(_historyForm);
        }
        catch (Exception ex) { _log.Error("Fereastra Istoric nu a putut fi deschisă.", ex); }
    }

    public void ShowSettings()
    {
        if (_exiting || _services is null) return;
        try
        {
            if (_settingsForm is null || _settingsForm.IsDisposed)
                _settingsForm = new SettingsForm(_services.Settings);
            ShowSecondary(_settingsForm);
        }
        catch (Exception ex) { _log.Error("Fereastra Setări nu a putut fi deschisă.", ex); }
    }

    private static void ShowSecondary(Form form)
    {
        if (!form.Visible) form.Show();
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    public void ShowMainWindow()
    {
        if (_exiting) return;
        try
        {
            if (_mainForm is null || _mainForm.IsDisposed)
                _mainForm = new MainForm(_monitor, _services is null ? null : this);

            _mainForm.ShowAndActivate();
            _log.Info("Fereastra principală deschisă.");
        }
        catch (Exception ex)
        {
            _log.Error("Fereastra principală nu a putut fi deschisă.", ex);
        }
    }

    /// <summary>Cere confirmare si, daca este acceptata, inchide complet aplicatia.</summary>
    public void RequestExit()
    {
        if (_exiting) return;
        _exiting = true; // blocheaza redeschiderea dialogului cat timp este afisat

        bool confirmed;
        try { confirmed = ConfirmExit(); }
        catch (Exception ex)
        {
            _log.Error("Confirmarea închiderii a eșuat; aplicația rămâne activă.", ex);
            confirmed = false;
        }

        // Logoff/installer a cerut oprirea cat timp dialogul era deschis: acea oprire continua (fara repornire programata).
        if (ExitReason != ExitReason.None) return;

        if (!confirmed)
        {
            _exiting = false;
            _log.Info("Închiderea aplicației a fost anulată de utilizator.");
            return;
        }

        _log.Info("Închidere confirmată de utilizator.");
        ExitReason = ExitReason.UserRequested;
        if (_mainForm is { IsDisposed: false } form)
        {
            form.AllowClose = true;
            form.Close();
        }

        _historyForm?.Close();
        _settingsForm?.Close();
        _diagnosticsForm?.Close();
        ExitThread();
    }

    /// <summary>
    /// Logoff/shutdown: fara confirmare, fara a impiedica inchiderea Windows si fara a programa o repornire.
    /// La urmatorul logon, sarcina din Task Scheduler porneste monitorul daca pornirea automata este activata.
    /// </summary>
    private void OnSessionEnding(object? sender, Microsoft.Win32.SessionEndingEventArgs e) =>
        StopWithoutConfirmation(ExitReason.SessionEnding, "Închidere Windows (logoff/shutdown): aplicația se oprește controlat.");

    /// <summary>Inchidere ceruta de installer (actualizare/dezinstalare): ca la logoff, fara confirmare si fara repornire programata.</summary>
    public void RequestInstallerShutdown() =>
        StopWithoutConfirmation(ExitReason.InstallerRequested, "Închidere cerută de installer: aplicația se oprește controlat.");

    private void StopWithoutConfirmation(ExitReason reason, string logMessage)
    {
        if (ExitReason != ExitReason.None) return;
        ExitReason = reason;   // setat imediat: Program nu va programa repornirea
        PostToUi(() =>
        {
            _exiting = true;
            _log.Info(logMessage);
            _mainForm?.Close();
            _historyForm?.Close();
            _settingsForm?.Close();
            _diagnosticsForm?.Close();
            ExitThread();
        });
    }

    /// <summary>Simuleaza finalul sesiunii Windows (teste).</summary>
    internal void SimulateSessionEnding() => OnSessionEnding(this, new Microsoft.Win32.SessionEndingEventArgs(Microsoft.Win32.SessionEndReasons.SystemShutdown));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
            _monitor.Changed -= OnMonitorChanged;
            _tray.Visible = false; // evita iconita „fantoma” in tray
            _tray.Dispose();
            _menu.Dispose();
            _marshal.Dispose();
            _mainForm?.Dispose();
            _historyForm?.Dispose();
            _settingsForm?.Dispose();
            _diagnosticsForm?.Dispose();
            foreach (var icon in _icons.Values) icon.Dispose();
        }

        base.Dispose(disposing);
    }

    private static bool ShowConfirmDialog(string? details)
    {
        using var dialog = new ConfirmExitDialog(details);
        return dialog.ShowDialog() == DialogResult.Yes;
    }

    private void BuildMenu()
    {
        var open = new ToolStripMenuItem("Deschide aplicația") { Font = new Font(_menu.Font, FontStyle.Bold) };
        open.Click += (_, _) => ShowMainWindow();

        var history = new ToolStripMenuItem(_services is null ? "Istoric" + Unavailable : "Istoric") { Enabled = _services is not null };
        history.Click += (_, _) => ShowHistory();
        var settings = new ToolStripMenuItem(_services is null ? "Setări" + Unavailable : "Setări") { Enabled = _services is not null };
        settings.Click += (_, _) => ShowSettings();

        var diagnostics = new ToolStripMenuItem(_services?.Diagnostics is null ? "Diagnostic aplicație" + Unavailable : "Diagnostic aplicație")
        {
            Enabled = _services?.Diagnostics is not null,
        };
        diagnostics.Click += (_, _) => ShowDiagnostics();

        _checkNowItem.Click += async (_, _) => await CheckNowAsync();

        var exit = new ToolStripMenuItem("Închide aplicația");
        exit.Click += (_, _) => RequestExit();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            open,
            new ToolStripSeparator(),
            _statusItem,
            _checkNowItem,
            history,
            settings,
            diagnostics,
            new ToolStripSeparator(),
            exit,
        });
    }

    private void OnMonitorChanged(object? sender, EventArgs e)
    {
        try
        {
            if (_marshal.IsDisposed) return;
            if (_marshal.InvokeRequired) _marshal.BeginInvoke(RefreshStatus);
            else RefreshStatus();
        }
        catch (InvalidOperationException) { /* aplicatia se inchide */ }
    }

    private void RefreshStatus()
    {
        var snapshot = _monitor.Current;
        _statusItem.Text = "Status: " + MonitorStatusText.Label(snapshot.State) +
                           (snapshot.IsChecking ? " (verificare în curs)" : "") +
                           (_monitor.IsAvailable || snapshot.State == OneDriveState.Disabled ? "" : " – monitorizare indisponibilă");
        _checkNowItem.Enabled = _monitor.IsAvailable && !snapshot.IsChecking;
        _checkNowItem.Text = _monitor.IsAvailable ? "Verifică acum" : "Verifică acum" + Unavailable;
        _tray.Icon = _icons[snapshot.Status];
        _tray.Text = TooltipText(snapshot);
    }

    // NotifyIcon.Text accepta maximum 63 de caractere.
    private static string TooltipText(MonitorSnapshot snapshot)
    {
        var text = $"{AppInfo.Name} – {MonitorStatusText.Label(snapshot.State)}";
        return text.Length <= 63 ? text : text[..63];
    }
}
