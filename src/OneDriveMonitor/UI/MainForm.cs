using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>
/// Fereastra principala. Minimizarea si butonul X doar ascund fereastra;
/// inchiderea completa este controlata de <see cref="TrayApplicationContext"/> (AllowClose).
/// </summary>
public sealed class MainForm : Form
{
    private static readonly Color PageBack = Color.FromArgb(243, 244, 246);
    private static readonly Color HeaderBack = Color.FromArgb(31, 41, 55);
    private static readonly Color MutedText = Color.FromArgb(107, 114, 128);

    private readonly IMonitorService _monitor;
    private readonly IFormActions? _actions;
    private readonly Label _actionsNote = new() { AutoSize = true, ForeColor = MutedText, Margin = new Padding(0, 10, 0, 0), Text = "Istoric și Setări nu sunt disponibile în această configurație." };
    private readonly Panel _statusDot = new() { Size = new Size(16, 16), Margin = new Padding(0, 4, 12, 0) };
    private readonly Label _statusLabel = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 11f) };
    private readonly Label _messageLabel = new() { AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = MutedText };
    private readonly Label _processLabel = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
    private readonly Label _configLabel = new() { AutoSize = true };
    private readonly Label _lastCheckLabel = new() { AutoSize = true };
    private readonly Label _checkingLabel = new() { AutoSize = true, ForeColor = MutedText, Text = "Verificare în curs…", Visible = false };
    private readonly Label _problemLabel = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = MutedText, Visible = false };
    private readonly Label _monitoringLabel = new() { AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = MutedText };
    private readonly Button _checkNow = CreateButton("Verifică acum");
    private readonly Button _history = CreateButton("Istoric");
    private readonly Button _settings = CreateButton("Setări");
    private readonly LinkLabel _diagnostics = new() { Text = "Diagnostic aplicație", AutoSize = true, Margin = new Padding(0, 10, 0, 0) };

    private Color _dotColor = Color.Gray;

    /// <summary>Setat doar de contextul aplicatiei la inchiderea completa.</summary>
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool AllowClose { get; set; }

    public MainForm(IMonitorService monitor, IFormActions? actions = null)
    {
        _monitor = monitor;
        _actions = actions;

        Text = AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 640);
        MinimumSize = Size;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = PageBack;
        Icon = StatusPalette.CreateIcon(MonitorStatus.Unknown);

        BuildLayout();
        _statusDot.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(_dotColor);
            e.Graphics.FillEllipse(brush, 0, 0, _statusDot.Width - 1, _statusDot.Height - 1);
        };
        _checkNow.Click += async (_, _) => await RunManualCheckAsync();
        _history.Click += (_, _) => _actions?.ShowHistory();
        _settings.Click += (_, _) => _actions?.ShowSettings();
        _diagnostics.LinkClicked += (_, _) => _actions?.ShowDiagnostics();

        _monitor.Changed += OnMonitorChanged;
        RefreshStatus();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) Hide();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) RefreshStatus(); // starea poate fi schimbata cat timp fereastra era ascunsa
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _monitor.Changed -= OnMonitorChanged;
            Icon?.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Afiseaza fereastra in prim-plan, restaurand-o daca era ascunsa/minimizata.</summary>
    public void ShowAndActivate()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private async Task RunManualCheckAsync()
    {
        _checkNow.Enabled = false; // reactivat de RefreshStatus dupa verificare
        try { await _monitor.CheckNowAsync(CancellationToken.None); }
        catch (Exception) { /* serviciul isi jurnalizeaza erorile; UI-ul ramane functional */ }
        finally { if (!IsDisposed) RefreshStatus(); }
    }

    private void OnMonitorChanged(object? sender, EventArgs e)
    {
        if (!IsHandleCreated || IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(RefreshStatus);
            else RefreshStatus();
        }
        catch (InvalidOperationException) { /* fereastra se inchide */ }
    }

    private void RefreshStatus()
    {
        if (IsDisposed) return;   // BeginInvoke poate ajunge dupa inchiderea ferestrei
        var s = _monitor.Current;
        _dotColor = StatusPalette.ColorFor(s.Status);
        _statusDot.Invalidate();
        _statusLabel.Text = "Stare: " + MonitorStatusText.Label(s.State);
        _messageLabel.Text = !_monitor.IsAvailable && s.State == OneDriveState.Unknown
            ? "Monitorizarea nu este încă disponibilă."
            : s.Message;
        _processLabel.Text = "Proces OneDrive: " + MonitorStatusText.Label(s.Process);
        _configLabel.Text = "Configurație cont: " + MonitorStatusText.Label(s.Config);

        _lastCheckLabel.Text = "Ultima verificare: " +
            (s.LastCheck is { } t ? t.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss") : "Niciodată");
        _checkingLabel.Visible = s.IsChecking;
        _problemLabel.Visible = s.LastProblem is not null;
        if (s.LastProblem is not null)
            _problemLabel.Text = $"Ultima problemă: {s.LastProblemAt?.LocalDateTime:dd.MM.yyyy HH:mm} – {s.LastProblem}";

        _monitoringLabel.Text = _monitor.IsAvailable
            ? $"Monitorizare activă: verificare automată la fiecare {_monitor.CheckInterval?.TotalMinutes:0} minute. " +
              "Starea „Activ” înseamnă doar că OneDrive rulează și are o configurație detectată; " +
              "nu confirmă autentificarea sau sincronizarea."
            : s.State == OneDriveState.Disabled
                ? "Monitorizarea este dezactivată în configurație."
                : "Monitorizarea automată OneDrive nu este disponibilă în această configurație.";

        _checkNow.Enabled = _monitor.IsAvailable && !s.IsChecking;
        _history.Enabled = _actions is not null;
        _settings.Enabled = _actions is not null;
        _diagnostics.Enabled = _actions is not null;
        _actionsNote.Visible = _actions is null;
    }

    private void BuildLayout()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 72, BackColor = HeaderBack };
        header.Controls.Add(new Label
        {
            Text = "Monitorizare Microsoft OneDrive",
            ForeColor = Color.FromArgb(156, 163, 175),
            AutoSize = true,
            Location = new Point(24, 42),
        });
        header.Controls.Add(new Label
        {
            Text = AppInfo.Name,
            ForeColor = Color.White,
            Font = new Font("Segoe UI Semibold", 14f),
            AutoSize = true,
            Location = new Point(22, 10),
        });

        var statusText = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty,
        };
        statusText.Controls.Add(_statusLabel);
        statusText.Controls.Add(_messageLabel);
        statusText.Controls.Add(_processLabel);
        statusText.Controls.Add(_configLabel);

        var statusRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        statusRow.Controls.Add(_statusDot);
        statusRow.Controls.Add(statusText);

        var lastCheck = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty,
        };
        lastCheck.Controls.Add(_lastCheckLabel);
        lastCheck.Controls.Add(_checkingLabel);
        lastCheck.Controls.Add(_problemLabel);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange(new Control[] { _checkNow, _history, _settings });

        var actions = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty,
        };
        actions.Controls.Add(buttons);
        actions.Controls.Add(_diagnostics);
        actions.Controls.Add(_actionsNote);

        var body = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(20, 16, 20, 16),
            AutoScroll = false,
        };
        body.Controls.Add(Card("STATUS ONEDRIVE", statusRow));
        body.Controls.Add(Card("ULTIMA VERIFICARE", lastCheck));
        body.Controls.Add(Card("MONITORIZARE", _monitoringLabel));
        body.Controls.Add(Card("ACȚIUNI", actions));

        Controls.Add(body);
        Controls.Add(header);
    }

    private static Panel Card(string title, Control content)
    {
        var inner = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
        };
        inner.Controls.Add(new Label
        {
            Text = title,
            AutoSize = true,
            ForeColor = MutedText,
            Font = new Font("Segoe UI Semibold", 8f),
            Margin = new Padding(0, 0, 0, 6),
        });
        content.Margin = Padding.Empty;
        inner.Controls.Add(content);

        var card = new Panel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.White,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 0, 10),
            MinimumSize = new Size(480, 0),
            MaximumSize = new Size(480, 0),
        };
        card.Controls.Add(inner);
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(229, 231, 235));
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        return card;
    }

    private static Button CreateButton(string text) => new()
    {
        Text = text,
        Size = new Size(130, 34),
        Margin = new Padding(0, 0, 10, 0),
        FlatStyle = FlatStyle.System,
    };
}
