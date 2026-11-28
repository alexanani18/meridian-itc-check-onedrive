using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>Culorile starilor si iconitele de tray (desenate in cod, fara fisiere binare).</summary>
public static class StatusPalette
{
    public static Color ColorFor(MonitorStatus status) => status switch
    {
        MonitorStatus.Healthy => Color.FromArgb(46, 160, 67),
        MonitorStatus.Problem => Color.FromArgb(210, 45, 45),
        MonitorStatus.Disabled => Color.FromArgb(140, 146, 154),
        _ => Color.FromArgb(230, 168, 0),
    };

    /// <summary>Iconita noua (apelantul o elibereaza cu Dispose).</summary>
    public static Icon CreateIcon(MonitorStatus status)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(ColorFor(status));
            using var ring = new Pen(Color.FromArgb(230, 255, 255, 255), 2f);
            g.FillEllipse(fill, 3, 3, 26, 26);
            g.DrawEllipse(ring, 3, 3, 26, 26);
        }

        // Icon.FromHandle nu detine handle-ul: il clonam si eliberam handle-ul GDI original.
        var hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
