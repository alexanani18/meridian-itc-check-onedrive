using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Diagnostics;
using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>
/// „Diagnostic aplicație”: tabel simplu cu starea reala si trei actiuni (verificare manuala prin motorul existent,
/// deschiderea folderului de jurnale, copierea unui rezumat anonimizat in clipboard). Starea se citeste pe un thread
/// din fundal (Task Scheduler/Windows), deci fereastra nu se blocheaza.
/// </summary>
public sealed class DiagnosticsForm : Form
{
    private static readonly Color MutedText = Color.FromArgb(107, 114, 128);

    private readonly DiagnosticsService _diagnostics;
    private readonly Func<Task> _checkNow;
    private readonly Func<bool> _canCheckNow;
    private readonly Action<string> _openFolder;
    private readonly Action<string> _setClipboard;
    private readonly ILog _log;
    private readonly ListView _table = new()
    {
        View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.None, MultiSelect = false,
        BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill, HideSelection = false, ShowItemToolTips = true, Scrollable = false,
    };
    private readonly Button _check = new() { Text = "Verifică acum", Width = 130, Height = 32 };
    private readonly Button _logs = new() { Text = "Deschide jurnalele", Width = 150, Height = 32 };
    private readonly Button _copy = new() { Text = "Copiază diagnosticul", Width = 160, Height = 32 };
    private readonly Label _message = new() { AutoSize = true, ForeColor = MutedText, MaximumSize = new Size(760, 0) };

    private DiagnosticReport? _report;

    public DiagnosticsForm(DiagnosticsService diagnostics, Func<Task> checkNow, Func<bool> canCheckNow, ILog log,
        Action<string>? openFolder = null, Action<string>? setClipboard = null)
    {
        _diagnostics = diagnostics;
        _checkNow = checkNow;
        _canCheckNow = canCheckNow;
        _log = log;
        _openFolder = openFolder ?? DefaultOpenFolder;
        _setClipboard = setClipboard ?? DefaultSetClipboard;

        Text = "Diagnostic aplicație – " + AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(800, 440);
        BackColor = Color.White;

        _table.Columns.Add("Informație", 190);
        _table.Columns.Add("Valoare", 560);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = false, Padding = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange(new Control[] { _check, _logs, _copy });

        var note = new Label
        {
            AutoSize = true, ForeColor = MutedText, MaximumSize = new Size(760, 0),
            Text = "Rezumatul copiat nu conține date de cont, parole, tokenuri sau e-mailuri; căile sunt anonimizate.",
            Margin = new Padding(0, 6, 0, 0),
        };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        footer.Controls.Add(buttons);
        footer.Controls.Add(_message);
        footer.Controls.Add(note);

        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 16, 20, 16) };
        body.Controls.Add(_table);
        body.Controls.Add(footer);
        Controls.Add(body);

        _check.Click += async (_, _) => await CheckNowClickedAsync();
        _logs.Click += (_, _) => OpenLogs();
        _copy.Click += (_, _) => CopyDiagnostics();
        Shown += async (_, _) => await RefreshAsync();
    }

    /// <summary>Ultimul raport afisat (pentru teste).</summary>
    public DiagnosticReport? Report => _report;

    public string DisplayedValue(string label) =>
        _table.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Text == label)?.SubItems[1].Text ?? "";

    public bool CheckNowEnabled => _check.Enabled;

    public async Task RefreshAsync()
    {
        DiagnosticReport report;
        try { report = await Task.Run(_diagnostics.Collect); }
        catch (Exception ex)
        {
            _log.Error("Diagnosticul nu a putut fi construit.", ex);
            if (!IsDisposed) SetMessage("Diagnosticul nu a putut fi citit. Detalii în jurnal.");
            return;
        }

        if (IsDisposed) return;
        Present(report);
    }

    /// <summary>Executa o verificare manuala prin motorul existent, apoi reciteste starea.</summary>
    public async Task CheckNowClickedAsync()
    {
        _check.Enabled = false;
        try
        {
            if (_canCheckNow()) await _checkNow();
            else SetMessage("Monitorizarea este dezactivată; nu se execută verificări OneDrive.");
        }
        catch (Exception ex) { _log.Error("Verificarea din Diagnostic a eșuat.", ex); }
        finally
        {
            if (!IsDisposed)
            {
                await RefreshAsync();
                if (!IsDisposed) _check.Enabled = _canCheckNow();
            }
        }
    }

    public void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(_diagnostics.LogsDirectory);
            _openFolder(_diagnostics.LogsDirectory);
        }
        catch (Exception ex)
        {
            _log.Warn($"Folderul de jurnale nu a putut fi deschis [{ex.GetType().Name}].");
            SetMessage("Folderul de jurnale nu a putut fi deschis.");
        }
    }

    public void CopyDiagnostics()
    {
        try
        {
            var report = _diagnostics.Collect();
            Present(report);
            _setClipboard(report.ToSupportText());
            SetMessage("Diagnosticul a fost copiat în clipboard.");
        }
        catch (Exception ex)
        {
            _log.Warn($"Diagnosticul nu a putut fi copiat [{ex.GetType().Name}].");
            SetMessage("Diagnosticul nu a putut fi copiat în clipboard.");
        }
    }

    private void Present(DiagnosticReport report)
    {
        _report = report;
        _table.BeginUpdate();
        _table.Items.Clear();
        foreach (var row in report.Rows)
            _table.Items.Add(new ListViewItem(new[] { row.Label, row.Value }));
        _table.EndUpdate();
        _check.Enabled = _canCheckNow();
    }

    private void SetMessage(string text) => _message.Text = text;

    private static void DefaultOpenFolder(string path) =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false })?.Dispose();

    private static void DefaultSetClipboard(string text) => Clipboard.SetText(text);
}
