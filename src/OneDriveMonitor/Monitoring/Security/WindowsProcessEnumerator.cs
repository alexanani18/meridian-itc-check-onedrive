using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>Informatii despre un proces; null = Windows nu a permis citirea (acces restrictionat).</summary>
public sealed record ProcessInfo(int Pid, int? SessionId, string? OwnerSid, string? ImagePath);

public interface IProcessEnumerator
{
    int CurrentSessionId { get; }
    string? CurrentUserSid { get; }
    IReadOnlyList<ProcessInfo> FindByName(string processName);
}

/// <summary>Citeste sesiunea, proprietarul si calea imaginii cu drept minim (PROCESS_QUERY_LIMITED_INFORMATION). Nu modifica procese.</summary>
public sealed class WindowsProcessEnumerator : IProcessEnumerator
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenUser = 1;
    private const int ERROR_INVALID_PARAMETER = 87;

    public int CurrentSessionId { get; } = Process.GetCurrentProcess().SessionId;

    public string? CurrentUserSid { get; } = WindowsIdentity.GetCurrent().User?.Value;

    public IReadOnlyList<ProcessInfo> FindByName(string processName)
    {
        var result = new List<ProcessInfo>();
        foreach (var p in Process.GetProcessesByName(processName))
        {
            using (p)
            {
                int? session = null;
                try { session = p.SessionId; }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }

                var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                if (handle == IntPtr.Zero)
                {
                    // Procesul s-a terminat intre timp: nu mai este candidat. Altfel accesul este restrictionat.
                    if (Marshal.GetLastWin32Error() == ERROR_INVALID_PARAMETER) continue;
                    result.Add(new ProcessInfo(p.Id, session, null, null));
                    continue;
                }

                try { result.Add(new ProcessInfo(p.Id, session, ReadOwnerSid(handle), ReadImagePath(handle))); }
                finally { CloseHandle(handle); }
            }
        }

        return result;
    }

    private static string? ReadImagePath(IntPtr process)
    {
        var buffer = new StringBuilder(1024);
        var size = (uint)buffer.Capacity;
        return QueryFullProcessImageNameW(process, 0, buffer, ref size) ? buffer.ToString(0, (int)size) : null;
    }

    private static string? ReadOwnerSid(IntPtr process)
    {
        if (!OpenProcessToken(process, TOKEN_QUERY, out var token)) return null;
        try
        {
            GetTokenInformation(token, TokenUser, IntPtr.Zero, 0, out var needed);
            if (needed <= 0) return null;

            var buffer = Marshal.AllocHGlobal(needed);
            try
            {
                if (!GetTokenInformation(token, TokenUser, buffer, needed, out _)) return null;
                // TOKEN_USER incepe cu SID_AND_ATTRIBUTES; primul camp este pointerul spre SID.
                return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { CloseHandle(token); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint desiredAccess, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
