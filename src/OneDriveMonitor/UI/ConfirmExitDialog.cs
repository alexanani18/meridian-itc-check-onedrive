using Meridian.OneDriveMonitor.App;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>
/// Confirmarea inchiderii complete. Butonul implicit este „Anulează”. Textul despre repornire reflecta starea REALA
/// a supravegherii: nu se promite o repornire care nu este activa.
/// </summary>
public sealed class ConfirmExitDialog : Form
{
    public const string Question = "Închide Meridian OneDrive Monitor?";

    /// <summary>Mesajul cand starea supravegherii nu este cunoscuta (implicit, fara promisiuni).</summary>
    public const string DefaultDetails =
        "Monitorizarea va fi oprită temporar.\n\nRepornirea automată nu este activă. " +
        "Aplicația va rămâne închisă până la pornirea manuală.";

    public ConfirmExitDialog(string? details = null)
    {
        Text = AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(480, 230);
        BackColor = Color.White;

        var question = new Label
        {
            Text = Question,
            Font = new Font("Segoe UI Semibold", 10.5f),
            Location = new Point(20, 20),
            Size = new Size(440, 24),
        };
        var body = new Label
        {
            Text = details ?? DefaultDetails,
            ForeColor = Color.FromArgb(75, 85, 99),
            Location = new Point(20, 54),
            Size = new Size(440, 118),
        };

        var yes = new Button
        {
            Text = "Da, închide",
            DialogResult = DialogResult.Yes,
            Size = new Size(120, 32),
            Location = new Point(210, 184),
        };
        var cancel = new Button
        {
            Text = "Anulează",
            DialogResult = DialogResult.Cancel,
            Size = new Size(120, 32),
            Location = new Point(340, 184),
        };

        Controls.AddRange(new Control[] { question, body, yes, cancel });
        AcceptButton = cancel;
        CancelButton = cancel;
    }
}
