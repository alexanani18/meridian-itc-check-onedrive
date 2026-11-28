using Microsoft.Toolkit.Uwp.Notifications;
using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.Notifications;

/// <summary>
/// Toast nativ Windows 10/11 pentru o aplicatie neimpachetata. Biblioteca Microsoft.Toolkit.Uwp.Notifications inregistreaza
/// local (HKCU, fara administrator) un AppUserModelID si un activator COM, astfel incat Windows poate afisa notificarea si
/// livra clickurile pe butoane chiar daca bannerul a trecut in Centrul de notificari. Inregistrarea se anuleaza cu
/// <see cref="Unregister"/>. Nu necesita shortcut in Start Menu si nu modifica pornirea Windows.
/// Niciun apel nu arunca exceptii.
/// </summary>
public sealed class WindowsToastService : IToastService, IDisposable
{
    private const string ActionKey = "action";

    private readonly ILog _log;
    private bool _blockedLogged;

    public WindowsToastService(ILog log)
    {
        _log = log;
        try { ToastNotificationManagerCompat.OnActivated += OnActivated; }
        catch (Exception ex) { _log.Error("Înregistrarea activării notificărilor a eșuat.", ex); }
    }

    public event Action<ToastAction>? ActionInvoked;

    public bool Show(ToastRequest request)
    {
        try
        {
            // Respecta setarile Windows: dezactivat de utilizator / politica de grup / manifest.
            // Focus Assist / Nu deranjați nu este raportat aici: Windows pune notificarea direct in Centrul de notificari.
            var setting = ToastNotificationManagerCompat.CreateToastNotifier().Setting;
            if (setting != Windows.UI.Notifications.NotificationSetting.Enabled)
            {
                if (!_blockedLogged)
                {
                    _blockedLogged = true;
                    _log.Warn($"Notificările sunt blocate de Windows ({setting}); nu se afișează.");
                }

                return false;
            }

            _blockedLogged = false;

            var builder = new ToastContentBuilder()
                .AddArgument(ActionKey, ToastAction.OpenApp.ToString())   // click pe corpul notificarii
                .AddText(request.Title)
                .AddText(request.Message);

            foreach (var button in request.Buttons)
            {
                builder.AddButton(new Microsoft.Toolkit.Uwp.Notifications.ToastButton()
                    .SetContent(button.Label)
                    .AddArgument(ActionKey, button.Action.ToString())
                    .SetBackgroundActivation());
            }

            builder.Show(toast =>
            {
                toast.Tag = request.Key;      // o notificare noua pentru aceeasi problema o inlocuieste pe cea veche
                toast.Group = "Meridian";
            });
            return true;
        }
        catch (Exception ex)
        {
            _log.Error("Afișarea notificării Toast a eșuat.", ex);
            return false;
        }
    }

    /// <summary>Starea notificarilor in Windows pentru aplicatie (setari, politica de grup). Nu arunca exceptii.</summary>
    public Diagnostics.WindowsNotificationState GetWindowsState()
    {
        try
        {
            return ToastNotificationManagerCompat.CreateToastNotifier().Setting == Windows.UI.Notifications.NotificationSetting.Enabled
                ? Diagnostics.WindowsNotificationState.Enabled
                : Diagnostics.WindowsNotificationState.Blocked;
        }
        catch (Exception)
        {
            return Diagnostics.WindowsNotificationState.Unknown;
        }
    }

    /// <summary>Elimina inregistrarile Toast ale aplicatiei din profilul utilizatorului (reversibil; pentru dezinstalare).</summary>
    public void Unregister()
    {
        try { ToastNotificationManagerCompat.Uninstall(); }
        catch (Exception ex) { _log.Warn($"Dezînregistrarea Toast a eșuat [{ex.GetType().Name}]."); }
    }

    public void Dispose()
    {
        try
        {
            ToastNotificationManagerCompat.OnActivated -= OnActivated;
            ToastNotificationManagerCompat.History.Clear(); // nu lasa notificari cu butoane fara aplicatie in spate
        }
        catch (Exception) { /* la inchidere nu are rost sa esueze zgomotos */ }
    }

    private void OnActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            if (args.TryGetValue(ActionKey, out var value) && Enum.TryParse<ToastAction>(value, out var action)
                && Enum.IsDefined(action))
                ActionInvoked?.Invoke(action);
        }
        catch (Exception ex)
        {
            _log.Error("Activarea notificării a eșuat.", ex);
        }
    }
}
