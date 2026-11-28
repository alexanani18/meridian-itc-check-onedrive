using Meridian.OneDriveMonitor.Monitoring;

namespace Meridian.OneDriveMonitor.Notifications;

public enum ToastAction { OpenApp, Retry, OpenMicrosoftPage, OpenOneDrive }

public sealed record ToastButton(ToastAction Action, string Label);

/// <param name="Key">Cheia problemei (tag Toast: o notificare noua pentru aceeasi problema o inlocuieste pe cea veche).</param>
public sealed record ToastRequest(string Key, string Title, string Message, IReadOnlyList<ToastButton> Buttons, bool IsReminder);

public interface IToastService
{
    /// <summary>true daca notificarea a fost trimisa catre Windows. Nu arunca exceptii.</summary>
    bool Show(ToastRequest request);

    event Action<ToastAction>? ActionInvoked;
}

/// <summary>Cheile problemelor care pot genera notificari.</summary>
public static class IssueKeys
{
    public const string StartFailed = "StartFailed";
    public const string NotInstalled = "NotInstalled";
    public const string NeedsSetup = "NeedsSetup";
    public const string SecurityRejected = "SecurityRejected";
    public const string NoConnection = "NoConnection";

    public static readonly string[] MonitorIssues = { StartFailed, NotInstalled, NeedsSetup, SecurityRejected };

    public static string? For(MonitorIssue issue) => issue switch
    {
        MonitorIssue.StartFailed => StartFailed,
        MonitorIssue.NotInstalled => NotInstalled,
        MonitorIssue.NeedsSetup => NeedsSetup,
        MonitorIssue.SecurityRejected => SecurityRejected,
        _ => null,
    };

    public static string Label(string key) => key switch
    {
        StartFailed => "Pornirea automată OneDrive a eșuat",
        NotInstalled => "OneDrive nu este instalat",
        NeedsSetup => "OneDrive necesită configurare",
        SecurityRejected => "Executabilul OneDrive nu a trecut verificările de securitate",
        NoConnection => "Conexiune la internet indisponibilă",
        _ => key,
    };
}

/// <summary>Textele notificarilor. Nu contin date personale.</summary>
public static class ToastContents
{
    public static ToastRequest For(string key, bool reminder)
    {
        var open = new ToastButton(ToastAction.OpenApp, "Deschide aplicația");
        var openMonitor = new ToastButton(ToastAction.OpenApp, "Deschide monitorul");

        var (title, message, buttons) = key switch
        {
            IssueKeys.StartFailed => (
                "Meridian – OneDrive necesită atenție",
                "OneDrive nu a putut fi pornit automat. Fișierele tale ar putea să nu fie sincronizate.",
                new[] { new ToastButton(ToastAction.Retry, "Încearcă din nou"), open }),
            IssueKeys.NotInstalled => (
                "Meridian – OneDrive nu este instalat",
                "Microsoft OneDrive nu a fost găsit pe acest calculator. Este necesară instalarea pentru sincronizarea fișierelor.",
                new[] { new ToastButton(ToastAction.OpenMicrosoftPage, "Deschide pagina Microsoft"), open }),
            IssueKeys.NeedsSetup => (
                "Meridian – Configurează OneDrive",
                "OneDrive este pornit, dar nu a fost detectat niciun cont configurat. Deschide OneDrive pentru a finaliza configurarea.",
                new[] { new ToastButton(ToastAction.OpenOneDrive, "Deschide OneDrive"), openMonitor }),
            IssueKeys.SecurityRejected => (
                "Meridian – Problemă de verificare OneDrive",
                "Fișierul OneDrive detectat nu a trecut verificările de securitate. Pornirea automată a fost blocată.",
                new[] { openMonitor }), // fara buton de lansare pentru executabilul respins
            IssueKeys.NoConnection => (
                "Meridian – Conexiune indisponibilă",
                "Nu a fost detectată o conexiune funcțională la internet. Sincronizarea OneDrive ar putea fi temporar indisponibilă.",
                Array.Empty<ToastButton>()),
            _ => throw new ArgumentException("Cheie de problemă necunoscută: " + key, nameof(key)),
        };

        if (reminder) message += " Reamintire: problema nu a fost rezolvată.";
        return new ToastRequest(key, title, message, buttons, reminder);
    }
}
