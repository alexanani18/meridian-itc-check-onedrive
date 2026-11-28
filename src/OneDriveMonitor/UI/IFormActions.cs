namespace Meridian.OneDriveMonitor.UI;

/// <summary>Ferestrele secundare pe care le poate deschide fereastra principala (implementat de contextul aplicatiei).</summary>
public interface IFormActions
{
    void ShowHistory();
    void ShowSettings();

    /// <summary>Fereastra „Diagnostic aplicație” (implicit indisponibila).</summary>
    void ShowDiagnostics() { }
}
