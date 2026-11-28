using System.Diagnostics;
using Meridian.OneDriveMonitor.Config;
using Meridian.OneDriveMonitor.Logging;
using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Notifications;

/// <summary>Executa actiunile butoanelor din notificari, doar prin mecanisme existente si validate.</summary>
public sealed class ToastActionHandler
{
    private readonly IMonitorService _monitor;
    private readonly IOneDriveLocator _locator;
    private readonly IOneDriveUiOpener _opener;
    private readonly Func<AppConfig> _config;
    private readonly Action _showMainWindow;
    private readonly Action<string> _openUrl;
    private readonly ILog _log;

    public ToastActionHandler(IMonitorService monitor, IOneDriveLocator locator, IOneDriveUiOpener opener,
        Func<AppConfig> config, Action showMainWindow, ILog log, Action<string>? openUrl = null)
    {
        _monitor = monitor;
        _locator = locator;
        _opener = opener;
        _config = config;
        _showMainWindow = showMainWindow;
        _log = log;
        _openUrl = openUrl ?? DefaultOpenUrl;
    }

    public void Handle(ToastAction action)
    {
        try
        {
            switch (action)
            {
                case ToastAction.OpenApp:
                    _showMainWindow();
                    break;

                case ToastAction.Retry:
                    // Aceeasi verificare ca „Verifică acum”: limita de cicluri de pornire pe ora ramane in vigoare.
                    if (_monitor.IsAvailable)
                        _ = _monitor.CheckNowAsync(CancellationToken.None).ContinueWith(
                            t => _log.Error("Reîncercarea din notificare a eșuat.", t.Exception?.GetBaseException()),
                            TaskContinuationOptions.OnlyOnFaulted);
                    break;

                case ToastAction.OpenMicrosoftPage:
                    var url = _config().MicrosoftOneDriveUrl;
                    if (OfficialLinks.IsAllowed(url)) _openUrl(url);
                    else _log.Warn("Adresa paginii Microsoft nu este validă; nu se deschide.");
                    break;

                case ToastAction.OpenOneDrive:
                    var exe = _locator.Find().TrustedPath;
                    if (exe is null) _log.Warn("OneDrive nu poate fi deschis: executabilul validat nu a fost găsit.");
                    else if (!_opener.TryOpen(exe, out var error)) _log.Warn($"OneDrive nu a putut fi deschis: {error}");
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Acțiunea de notificare „{action}” a eșuat.", ex);
        }
    }

    private static void DefaultOpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
}
