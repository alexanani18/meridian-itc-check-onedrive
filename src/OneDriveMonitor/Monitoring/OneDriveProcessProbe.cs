namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Un proces este "OneDrive al utilizatorului curent" doar daca: are numele OneDrive, ruleaza in sesiunea curenta,
/// este detinut de utilizatorul curent si imaginea sa trece validarea (cale sigura + semnatura Microsoft).
/// Cand Windows nu permite citirea unei dovezi, rezultatul este neconcludent, nu "oprit".
/// </summary>
public sealed class OneDriveProcessProbe : IOneDriveProcessProbe
{
    private readonly IProcessEnumerator _processes;
    private readonly IExecutableValidator _validator;

    public OneDriveProcessProbe(IProcessEnumerator processes, IExecutableValidator validator)
    {
        _processes = processes;
        _validator = validator;
    }

    public ProcessCheckResult Check()
    {
        var currentSession = _processes.CurrentSessionId;
        var currentSid = _processes.CurrentUserSid;
        if (currentSid is null)
            return new ProcessCheckResult(ProcessEvidence.Inconclusive, "identitatea utilizatorului curent nu a putut fi stabilită");

        var inconclusive = new List<string>();
        var ignored = new List<string>();

        foreach (var p in _processes.FindByName("OneDrive"))
        {
            if (p.SessionId is null) { inconclusive.Add("sesiunea unui proces nu a putut fi citită"); continue; }
            if (p.SessionId != currentSession) continue;                     // alta sesiune Windows

            if (p.OwnerSid is null) { inconclusive.Add("proprietarul unui proces nu a putut fi citit (acces restricționat)"); continue; }
            if (!string.Equals(p.OwnerSid, currentSid, StringComparison.OrdinalIgnoreCase)) continue; // alt utilizator

            if (p.ImagePath is null) { inconclusive.Add("calea executabilului unui proces nu a putut fi citită"); continue; }

            switch (_validator.Validate(p.ImagePath))
            {
                case ExecutableValidation.Trusted:
                    return new ProcessCheckResult(ProcessEvidence.Running);
                case ExecutableValidation.Unverifiable:
                    inconclusive.Add("semnătura executabilului unui proces nu a putut fi verificată");
                    break;
                case ExecutableValidation.NotFound:
                    inconclusive.Add("fișierul executabilului unui proces nu mai există (posibilă actualizare)");
                    break;
                case var other:
                    ignored.Add($"proces cu numele OneDrive ignorat (validare: {other})");
                    break;
            }
        }

        if (inconclusive.Count > 0)
            return new ProcessCheckResult(ProcessEvidence.Inconclusive, string.Join("; ", inconclusive.Distinct()));

        return new ProcessCheckResult(ProcessEvidence.NotRunning, ignored.Count > 0 ? string.Join("; ", ignored.Distinct()) : null);
    }
}
