using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Meridian.OneDriveMonitor.Startup;

/// <param name="UserId">Contul utilizatorului curent (DOMENIU\utilizator).</param>
/// <param name="SupervisionStart">Momentul primei declansari periodice (faza repetarii la 5 minute).</param>
public sealed record TaskSpec(string UserId, string ExecutablePath, bool Supervise, DateTime SupervisionStart);

public sealed record TaskInspection(
    bool IsOurs,
    string? ExecutablePath,
    bool SupervisionActive,
    IReadOnlyList<string> Problems)
{
    public bool IsValid => IsOurs && Problems.Count == 0;
}

/// <summary>
/// Definitia sarcinii noastre si validarea ei. Generata cu XDocument (fara concatenari de siruri).
/// Declansatoare: la autentificarea utilizatorului + repetare la 5 minute. O singura instanta la un moment dat
/// (IgnoreNew): cat timp monitorul pornit de sarcina ruleaza, repetarea nu lanseaza nimic; dupa inchidere/crash,
/// urmatoarea repetare il porneste din nou.
/// </summary>
public static class TaskDefinition
{
    public const string DefaultTaskName = "Meridian.OneDriveMonitor";

    /// <summary>Marcajul care identifica o sarcina creata de aceasta aplicatie (in descriere).</summary>
    public const string OwnershipMarker = "ManagedBy=Meridian.OneDriveMonitor";

    public static readonly TimeSpan RestartInterval = TimeSpan.FromMinutes(5);

    /// <summary>Argument dat de sarcina: o a doua instanta lansata de programator iese in tacere (fara zgomot in jurnal la fiecare 5 minute).</summary>
    public const string ScheduledArgument = "--scheduled";

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    public static string Build(TaskSpec spec)
    {
        var exeDir = Path.GetDirectoryName(spec.ExecutablePath) ?? "";

        var doc = new XDocument(new XDeclaration("1.0", "UTF-16", null),
            new XElement(Ns + "Task", new XAttribute("version", "1.2"),
                new XElement(Ns + "RegistrationInfo",
                    new XElement(Ns + "Author", "Meridian OneDrive Monitor"),
                    new XElement(Ns + "Description",
                        "Pornește Meridian OneDrive Monitor la autentificare și îl repornește după închidere. " + OwnershipMarker)),
                new XElement(Ns + "Triggers",
                    new XElement(Ns + "LogonTrigger",
                        new XElement(Ns + "Enabled", "true"),
                        new XElement(Ns + "UserId", spec.UserId)),
                    new XElement(Ns + "TimeTrigger",
                        new XElement(Ns + "Repetition",
                            new XElement(Ns + "Interval", XmlConvert.ToString(RestartInterval))),
                        new XElement(Ns + "StartBoundary", spec.SupervisionStart.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)),
                        new XElement(Ns + "Enabled", spec.Supervise ? "true" : "false"))),
                new XElement(Ns + "Settings",
                    new XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(Ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(Ns + "AllowHardTerminate", "true"),
                    new XElement(Ns + "StartWhenAvailable", "false"),
                    new XElement(Ns + "RunOnlyIfNetworkAvailable", "false"),
                    new XElement(Ns + "AllowStartOnDemand", "true"),
                    new XElement(Ns + "Enabled", "true"),
                    new XElement(Ns + "Hidden", "false"),
                    new XElement(Ns + "RunOnlyIfIdle", "false"),
                    new XElement(Ns + "WakeToRun", "false"),
                    new XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                    new XElement(Ns + "Priority", "7")),
                new XElement(Ns + "Principals",
                    new XElement(Ns + "Principal", new XAttribute("id", "Author"),
                        new XElement(Ns + "UserId", spec.UserId),
                        new XElement(Ns + "LogonType", "InteractiveToken"),
                        new XElement(Ns + "RunLevel", "LeastPrivilege"))),
                new XElement(Ns + "Actions", new XAttribute("Context", "Author"),
                    new XElement(Ns + "Exec",
                        new XElement(Ns + "Command", spec.ExecutablePath),
                        new XElement(Ns + "Arguments", ScheduledArgument),
                        new XElement(Ns + "WorkingDirectory", exeDir)))));

        return doc.Declaration + Environment.NewLine + doc.Root;
    }

    /// <summary>Analizeaza o definitie existenta: este a noastra? este configurata asa cum o dorim?</summary>
    public static TaskInspection Inspect(string xml, IReadOnlyCollection<string> acceptedUserIds, string ownershipMarker = OwnershipMarker)
    {
        XElement root;
        try { root = XDocument.Parse(xml).Root ?? throw new XmlException("gol"); }
        catch (XmlException) { return new TaskInspection(false, null, false, new[] { "Definiția sarcinii nu poate fi citită." }); }

        var description = (string?)root.Element(Ns + "RegistrationInfo")?.Element(Ns + "Description") ?? "";
        if (!description.Contains(ownershipMarker, StringComparison.Ordinal))
            return new TaskInspection(false, null, false, Array.Empty<string>());

        var problems = new List<string>();
        var settings = root.Element(Ns + "Settings");
        var triggers = root.Element(Ns + "Triggers");
        var principal = root.Element(Ns + "Principals")?.Element(Ns + "Principal");
        var exe = (string?)root.Element(Ns + "Actions")?.Elements(Ns + "Exec").FirstOrDefault()?.Element(Ns + "Command");
        var execCount = root.Element(Ns + "Actions")?.Elements().Count() ?? 0;

        // Windows omite valorile implicite la citire: lipsa lui Enabled inseamna "true".
        if (string.Equals((string?)settings?.Element(Ns + "Enabled"), "false", StringComparison.OrdinalIgnoreCase))
            problems.Add("Sarcina este dezactivată în Task Scheduler.");

        if (!string.Equals((string?)settings?.Element(Ns + "MultipleInstancesPolicy"), "IgnoreNew", StringComparison.Ordinal))
            problems.Add("Sarcina permite instanțe multiple.");

        // Windows poate normaliza utilizatorul din principal la SID: se accepta numele sau SID-ul utilizatorului curent.
        if (!Accepts(acceptedUserIds, (string?)principal?.Element(Ns + "UserId")))
            problems.Add("Sarcina este asociată altui utilizator.");

        if (!string.Equals((string?)principal?.Element(Ns + "LogonType"), "InteractiveToken", StringComparison.Ordinal))
            problems.Add("Sarcina nu rulează în sesiunea interactivă a utilizatorului.");

        // RunLevel lipsa = LeastPrivilege (implicit); doar HighestAvailable este o problema.
        if (string.Equals((string?)principal?.Element(Ns + "RunLevel"), "HighestAvailable", StringComparison.Ordinal))
            problems.Add("Sarcina rulează cu privilegii ridicate.");

        var logon = triggers?.Element(Ns + "LogonTrigger");
        if (logon is null || string.Equals((string?)logon.Element(Ns + "Enabled"), "false", StringComparison.OrdinalIgnoreCase))
            problems.Add("Declanșatorul de la autentificare lipsește sau este dezactivat.");
        else if (!Accepts(acceptedUserIds, (string?)logon.Element(Ns + "UserId")))
            problems.Add("Declanșatorul de la autentificare nu este limitat la utilizatorul curent.");

        var periodic = triggers?.Element(Ns + "TimeTrigger");
        var interval = (string?)periodic?.Element(Ns + "Repetition")?.Element(Ns + "Interval");
        var supervisionPresent = periodic is not null && TryParseInterval(interval) == RestartInterval;
        if (!supervisionPresent) problems.Add("Declanșatorul periodic (repornire la ~5 minute) lipsește sau este modificat.");

        if (string.IsNullOrWhiteSpace(exe) || execCount != 1)
            problems.Add("Acțiunea sarcinii lipsește sau a fost modificată.");

        var supervisionActive = supervisionPresent
            && !string.Equals((string?)periodic!.Element(Ns + "Enabled"), "false", StringComparison.OrdinalIgnoreCase);

        return new TaskInspection(true, exe, supervisionActive, problems);
    }

    private static bool Accepts(IReadOnlyCollection<string> accepted, string? value) =>
        value is not null && accepted.Any(a => string.Equals(a, value, StringComparison.OrdinalIgnoreCase));

    private static TimeSpan? TryParseInterval(string? iso)
    {
        try { return iso is null ? null : XmlConvert.ToTimeSpan(iso); }
        catch (FormatException) { return null; }
    }
}
