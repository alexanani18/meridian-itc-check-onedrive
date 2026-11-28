using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Settings;
using Meridian.OneDriveMonitor.Startup;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>
/// Setari minimale. „Salvat” apare doar daca scrierea configuratiei a reusit; la esec valorile anterioare raman active.
/// Pornirea automata afiseaza starea EFECTIVA din Task Scheduler si ofera repararea sarcinii proprii.
/// </summary>
public sealed class SettingsForm : Form
{
    private static readonly Color MutedText = Color.FromArgb(107, 114, 128);
    private static readonly Color Good = Color.FromArgb(21, 128, 61);
    private static readonly Color Bad = Color.FromArgb(185, 28, 28);

    private readonly SettingsService _settings;
    private readonly IStartupPrompt _prompt;
    private readonly CheckBox _monitoring = new() { Text = "Activează monitorizarea OneDrive", AutoSize = true };
    private readonly ComboBox _interval = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly CheckBox _notifications = new() { Text = "Afișează notificări pentru probleme", AutoSize = true };
    private readonly CheckBox _reminders = new() { Text = "Reamintește problemele nerezolvate (la 30 de minute)", AutoSize = true };
    private readonly CheckBox _startup = new() { Text = "Pornește Meridian OneDrive Monitor odată cu Windows", AutoSize = true };
    private readonly Label _startupStatus = new() { AutoSize = true, MaximumSize = new Size(430, 0), Margin = new Padding(24, 2, 0, 0) };
    private readonly Label _supervisionStatus = new() { AutoSize = true, MaximumSize = new Size(430, 0), Margin = new Padding(24, 0, 0, 0) };
    private readonly Label _startupPath = new() { AutoSize = true, MaximumSize = new Size(430, 0), ForeColor = MutedText, Margin = new Padding(24, 0, 0, 0) };
    private readonly Label _startupProblem = new() { AutoSize = true, MaximumSize = new Size(430, 0), ForeColor = Bad, Margin = new Padding(24, 4, 0, 0), Visible = false };
    private readonly Button _repair = new() { Text = "Repară pornirea automată", Width = 190, Height = 30, Margin = new Padding(24, 6, 0, 0), Visible = false };
    private readonly Label _message = new() { AutoSize = true, MaximumSize = new Size(430, 0) };
    private readonly Button _save = new() { Text = "Salvează", Width = 110, Height = 32 };
    private readonly Button _close = new() { Text = "Închide", Width = 110, Height = 32, DialogResult = DialogResult.Cancel };

    private StartupStatus? _lastStatus;

    public SettingsForm(SettingsService settings, IStartupPrompt? prompt = null)
    {
        _settings = settings;
        _prompt = prompt ?? new StartupLocationPrompt();

        Text = "Setări – " + AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(500, 640);
        BackColor = Color.White;
        CancelButton = _close;

        LoadFrom(settings.Current);
        _notifications.CheckedChanged += (_, _) => _reminders.Enabled = _notifications.Checked;
        _save.Click += async (_, _) => await SaveClickedAsync();
        _repair.Click += async (_, _) => await RepairClickedAsync();
        _startup.Enabled = settings.Startup is not null;
        if (settings.Startup is null) _startupStatus.Text = "Indisponibil în această configurație.";
        Shown += async (_, _) => await RefreshStartupAsync();

        var intervalRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(24, 4, 0, 0) };
        intervalRow.Controls.Add(new Label { Text = "Interval de verificare:", AutoSize = true, Margin = new Padding(0, 6, 8, 0) });
        intervalRow.Controls.Add(_interval);

        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 16, 0, 0) };
        buttons.Controls.Add(_save);
        buttons.Controls.Add(_close);

        var panel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(24, 20, 24, 16),
        };
        panel.Controls.Add(Section("MONITORIZARE ONEDRIVE"));
        panel.Controls.Add(_monitoring);
        panel.Controls.Add(intervalRow);
        panel.Controls.Add(Section("NOTIFICĂRI"));
        panel.Controls.Add(_notifications);
        panel.Controls.Add(_reminders);
        panel.Controls.Add(Section("PORNIRE AUTOMATĂ WINDOWS"));
        panel.Controls.Add(_startup);
        panel.Controls.Add(_startupStatus);
        panel.Controls.Add(_supervisionStatus);
        panel.Controls.Add(_startupPath);
        panel.Controls.Add(_startupProblem);
        panel.Controls.Add(_repair);
        panel.Controls.Add(buttons);
        panel.Controls.Add(_message);
        Controls.Add(panel);
    }

    /// <summary>Starea afisata a pornirii automate (pentru teste).</summary>
    public StartupStatus? DisplayedStartupStatus => _lastStatus;

    /// <summary>Reciteste starea efectiva din Task Scheduler pe un thread din fundal (interfata nu se blocheaza).</summary>
    public async Task RefreshStartupAsync()
    {
        if (_settings.Startup is null) return;
        var status = await Task.Run(() => _settings.Startup.GetStatus());
        if (!IsDisposed) ShowStartup(status);
    }

    /// <summary>Varianta sincrona (teste).</summary>
    public void RefreshStartup()
    {
        if (_settings.Startup is not null) ShowStartup(_settings.Startup.GetStatus());
    }

    /// <summary>Salveaza si aplica; intoarce true doar daca scrierea a reusit. (Varianta sincrona; clic-ul foloseste varianta asincrona.)</summary>
    public bool TrySave()
    {
        if (!TryCollect(forceStartup: null, out var change)) return false;
        var result = _settings.Apply(change);
        Present(result);
        RefreshStartup();
        return result.Success;
    }

    /// <summary>Repara sarcina proprie (reia fluxul de activare); doar sarcina aplicatiei este afectata.</summary>
    public bool TryRepair()
    {
        if (!TryCollect(forceStartup: true, out var change)) return false;
        var result = _settings.Apply(change);
        Present(result);
        RefreshStartup();
        return result.Success;
    }

    private async Task SaveClickedAsync()
    {
        if (!TryCollect(null, out var change)) return;
        _save.Enabled = false;
        try
        {
            var result = await Task.Run(() => _settings.Apply(change));
            if (IsDisposed) return;
            Present(result);
            await RefreshStartupAsync();
        }
        finally { if (!IsDisposed) _save.Enabled = true; }
    }

    private async Task RepairClickedAsync()
    {
        if (!TryCollect(true, out var change)) return;
        _repair.Enabled = false;
        try
        {
            var result = await Task.Run(() => _settings.Apply(change));
            if (IsDisposed) return;
            Present(result);
            await RefreshStartupAsync();
        }
        finally { if (!IsDisposed) _repair.Enabled = true; }
    }

    /// <summary>Citeste valorile din interfata; la activarea pornirii automate intreaba despre locatia executabilului.</summary>
    private bool TryCollect(bool? forceStartup, out SettingsChange change)
    {
        var minutes = (_interval.SelectedItem as IntervalItem)?.Minutes ?? _settings.Current.CheckIntervalMinutes;
        bool? startup = _settings.Startup is null ? null : forceStartup ?? _startup.Checked;
        var copy = false;

        var needsEnable = startup == true && (_lastStatus is null || _lastStatus.State != StartupState.Enabled);
        if (needsEnable && _settings.Startup!.NeedsLocationChoice)
        {
            var choice = _prompt.AskLocation(this, Environment.ProcessPath ?? "", _settings.Startup.StableExecutablePath);
            if (choice == LocationChoice.Cancel)
            {
                _startup.Checked = _lastStatus?.State is StartupState.Enabled or StartupState.NeedsRepair;
                _message.ForeColor = MutedText;
                _message.Text = "Activarea pornirii automate a fost anulată.";
                change = null!;
                return false;
            }

            copy = choice == LocationChoice.CopyToStable;
        }

        change = new SettingsChange(_monitoring.Checked, minutes, _notifications.Checked, _reminders.Checked, startup, copy);
        return true;
    }

    private void Present(SettingsResult result)
    {
        if (result.Success)
        {
            _message.ForeColor = Good;
            _message.Text = "Setările au fost salvate și aplicate." + (result.Info is null ? "" : " " + result.Info);
            return;
        }

        // Configuratia anterioara ramane activa; interfata nu afirma nimic fals.
        _message.ForeColor = Bad;
        _message.Text = result.Error ?? "Setările nu au putut fi salvate.";
    }

    private void ShowStartup(StartupStatus status)
    {
        _lastStatus = status;
        _startup.Checked = status.State is StartupState.Enabled or StartupState.NeedsRepair;

        _startupStatus.Text = "Pornire automată: " + status.State switch
        {
            StartupState.Enabled => "Activată",
            StartupState.NotConfigured => "Dezactivată",
            _ => "Problemă",
        };
        _startupStatus.ForeColor = status.State switch
        {
            StartupState.Enabled => Good,
            StartupState.NotConfigured => MutedText,
            _ => Bad,
        };

        _supervisionStatus.Text = "Supraveghere automată: " + (status.State == StartupState.Enabled
            ? status.SupervisionActive ? "Activă (repornire în ~5 minute după închidere)" : "Inactivă (monitorizarea OneDrive este dezactivată)"
            : status.State == StartupState.NotConfigured ? "Inactivă" : "Problemă");

        _startupPath.Text = status.ExecutablePath is null ? "" : "Executabil: " + status.ExecutablePath;
        _startupPath.Visible = status.ExecutablePath is not null;

        _startupProblem.Visible = status.Problem is not null;
        _startupProblem.Text = status.Problem ?? "";
        _repair.Visible = status.State == StartupState.NeedsRepair;
    }

    private void LoadFrom(AppConfig config)
    {
        _monitoring.Checked = config.MonitoringEnabled;
        _notifications.Checked = config.NotificationsEnabled;
        _reminders.Checked = config.RemindersEnabled;
        _reminders.Enabled = config.NotificationsEnabled;

        var choices = AppConfig.IntervalChoices.ToList();
        if (!choices.Contains(config.CheckIntervalMinutes)) choices.Add(config.CheckIntervalMinutes); // valoare din fisier
        choices.Sort();
        foreach (var m in choices) _interval.Items.Add(new IntervalItem(m));
        _interval.SelectedItem = _interval.Items.Cast<IntervalItem>().First(i => i.Minutes == config.CheckIntervalMinutes);
    }

    private static Label Section(string text) => new()
    {
        Text = text, AutoSize = true, ForeColor = MutedText, Font = new Font("Segoe UI Semibold", 8f), Margin = new Padding(0, 14, 0, 6),
    };

    private sealed record IntervalItem(int Minutes)
    {
        public override string ToString() => Minutes == 1 ? "1 minut" : $"{Minutes} minute";
    }
}
