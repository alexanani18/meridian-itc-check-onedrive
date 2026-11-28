using Meridian.OneDriveMonitor.App;

namespace Meridian.OneDriveMonitor.UI;

public enum LocationChoice { Cancel, CopyToStable, UseCurrent }

/// <summary>Intrebarea despre locatia executabilului (inlocuibila in teste).</summary>
public interface IStartupPrompt
{
    LocationChoice AskLocation(IWin32Window? owner, string currentPath, string stablePath);
}

public sealed class StartupLocationPrompt : IStartupPrompt
{
    public LocationChoice AskLocation(IWin32Window? owner, string currentPath, string stablePath)
    {
        using var dialog = new StartupLocationDialog(currentPath, stablePath);
        return dialog.ShowDialog(owner) switch
        {
            DialogResult.Yes => LocationChoice.CopyToStable,
            DialogResult.No => LocationChoice.UseCurrent,
            _ => LocationChoice.Cancel,
        };
    }
}

/// <summary>Aplicatia este portabila, iar Task Scheduler si notificarile depind de cale: se ofera o locatie stabila. Nimic nu se copiaza fara acord.</summary>
public sealed class StartupLocationDialog : Form
{
    public StartupLocationDialog(string currentPath, string stablePath)
    {
        Text = AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(520, 300);
        BackColor = Color.White;

        var title = new Label
        {
            Text = "Unde să fie păstrat executabilul pentru pornirea automată?",
            Font = new Font("Segoe UI Semibold", 10.5f),
            Location = new Point(20, 18),
            Size = new Size(480, 24),
        };
        var details = new Label
        {
            Text = "Pornirea automată și notificările Windows depind de calea executabilului. Recomandăm o locație stabilă:\n\n" +
                   stablePath + "\n\nOriginalul din " + currentPath + " nu este șters sau modificat.",
            ForeColor = Color.FromArgb(75, 85, 99),
            Location = new Point(20, 50),
            Size = new Size(480, 170),
        };

        var copy = new Button { Text = "Copiază în locația stabilă", DialogResult = DialogResult.Yes, Size = new Size(190, 32), Location = new Point(20, 245) };
        var current = new Button { Text = "Folosește locația curentă", DialogResult = DialogResult.No, Size = new Size(170, 32), Location = new Point(220, 245) };
        var cancel = new Button { Text = "Anulează", DialogResult = DialogResult.Cancel, Size = new Size(100, 32), Location = new Point(400, 245) };

        Controls.AddRange(new Control[] { title, details, copy, current, cancel });
        AcceptButton = copy;
        CancelButton = cancel;
    }
}
