using System.Runtime.InteropServices;

namespace Meridian.OneDriveMonitor.Startup;

/// <summary>
/// API-ul oficial Task Scheduler 2.0 (Schedule.Service) prin COM, fara dependente NuGet si fara schtasks.exe.
/// Sarcina se inregistreaza pentru utilizatorul curent cu token interactiv (TASK_LOGON_INTERACTIVE_TOKEN), deci
/// nu cere parola si nu necesita administrator. Se opereaza doar pe sarcina cu numele dat, in radacina (\).
/// </summary>
public sealed class ComTaskSchedulerClient : ITaskSchedulerClient
{
    private const int TaskCreateOrUpdate = 6;
    private const int TaskLogonInteractiveToken = 3;

    private const int FileNotFound = unchecked((int)0x80070002);        // ERROR_FILE_NOT_FOUND
    private const int PathNotFound = unchecked((int)0x80070003);
    private const int AccessDenied = unchecked((int)0x80070005);

    public TaskSnapshot? Get(string taskName)
    {
        try
        {
            dynamic folder = Connect().GetFolder("\\");
            try
            {
                dynamic task = folder.GetTask(taskName);
                return new TaskSnapshot((string)task.Xml, (bool)task.Enabled);
            }
            catch (Exception ex) when (IsNotFound(ex))
            {
                return null;
            }
        }
        catch (OsSchedulerException) { throw; }
        catch (Exception ex) { throw Wrap("Task Scheduler nu a putut fi interogat", ex); }
    }

    public void Register(string taskName, string xml)
    {
        try
        {
            dynamic folder = Connect().GetFolder("\\");
            // userId/password nule: identitatea vine din <Principal> (utilizatorul curent, token interactiv).
            folder.RegisterTask(taskName, xml, TaskCreateOrUpdate, null, null, TaskLogonInteractiveToken, null);
        }
        catch (OsSchedulerException) { throw; }
        catch (Exception ex) { throw Wrap("Sarcina nu a putut fi înregistrată", ex); }
    }

    public void Delete(string taskName)
    {
        try
        {
            dynamic folder = Connect().GetFolder("\\");
            try { folder.DeleteTask(taskName, 0); }
            catch (Exception ex) when (IsNotFound(ex)) { /* deja inexistenta */ }
        }
        catch (OsSchedulerException) { throw; }
        catch (Exception ex) { throw Wrap("Sarcina nu a putut fi ștearsă", ex); }
    }

    /// <summary>Binder-ul dinamic traduce HRESULT in exceptii .NET (ex. FileNotFoundException); se verifica codul, nu tipul.</summary>
    private static bool IsNotFound(Exception ex) => ex.HResult is FileNotFound or PathNotFound;

    private static dynamic Connect()
    {
        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
            dynamic service = Activator.CreateInstance(type)!;
            service.Connect();
            return service;
        }
        catch (Exception ex) { throw Wrap("Serviciul Task Scheduler nu este disponibil", ex); }
    }

    private static OsSchedulerException Wrap(string message, Exception ex)
    {
        var hresult = ex is COMException com ? com.HResult : ex.HResult;
        var denied = ex is UnauthorizedAccessException || hresult == AccessDenied;
        return new OsSchedulerException($"{message} (cod 0x{hresult:X8}).", ex) { AccessDenied = denied };
    }
}
