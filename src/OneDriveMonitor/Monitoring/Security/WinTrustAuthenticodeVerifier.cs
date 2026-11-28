using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Verifica semnatura Authenticode prin WinVerifyTrust (politica generica V2, fara interfata grafica).
/// Revocarea nu este verificata online si nu se acceseaza reteaua (WTD_CACHE_ONLY_URL_RETRIEVAL): un mediu
/// offline nu produce rezultate false, iar un certificat revocat dupa semnare ramane nedetectat (risc documentat).
/// </summary>
public sealed class WinTrustAuthenticodeVerifier : IAuthenticodeVerifier
{
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_IGNORE = 0;
    private const uint WTD_REVOCATION_CHECK_NONE = 0x10;
    private const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000;

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    // HRESULT-uri WinVerifyTrust relevante.
    private const uint TRUST_E_NOSIGNATURE = 0x800B0100;
    private const uint TRUST_E_PROVIDER_UNKNOWN = 0x800B0001;
    private const uint TRUST_E_SUBJECT_FORM_UNKNOWN = 0x800B0003;
    private const uint TRUST_E_SUBJECT_NOT_TRUSTED = 0x800B0004;
    private const uint TRUST_E_BAD_DIGEST = 0x80096010;
    private const uint TRUST_E_EXPLICIT_DISTRUST = 0x800B0111;
    private const uint CERT_E_UNTRUSTEDROOT = 0x800B0109;
    private const uint CERT_E_UNTRUSTEDTESTROOT = 0x800B010D;
    private const uint CERT_E_CHAINING = 0x800B010A;
    private const uint CERT_E_REVOKED = 0x800B010C;
    private const uint CERT_E_EXPIRED = 0x800B0101;
    private const uint CERT_E_UNTRUSTEDCA = 0x800B010F;
    private const uint CERT_E_WRONG_USAGE = 0x800B0110;
    private const uint CERT_E_PURPOSE = 0x800B0106;
    private const uint CRYPT_E_SECURITY_SETTINGS = 0x80092026;

    public SignatureInfo Verify(string path)
    {
        WinVerifyTrustOnFile(path, out var code);
        var detail = $"WinVerifyTrust=0x{code:X8}";

        var kind = Classify(code);
        if (kind != SignatureStatus.Trusted) return new SignatureInfo(kind, Detail: detail);

        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile nu are inlocuitor pentru extragerea semnatarului dintr-un PE
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return new SignatureInfo(SignatureStatus.Trusted, cert.Subject, cert.Issuer, detail,
                version.ProductName, version.OriginalFilename);
        }
        catch (Exception ex)
        {
            return new SignatureInfo(SignatureStatus.Unverifiable, Detail: detail + "; semnatar ilizibil: " + ex.GetType().Name);
        }
    }

    /// <summary>Clasificarea unui cod WinVerifyTrust (public pentru teste).</summary>
    public static SignatureStatus Classify(uint code) => code switch
    {
        0 => SignatureStatus.Trusted,
        TRUST_E_NOSIGNATURE or TRUST_E_PROVIDER_UNKNOWN or TRUST_E_SUBJECT_FORM_UNKNOWN => SignatureStatus.Unsigned,
        TRUST_E_BAD_DIGEST or TRUST_E_EXPLICIT_DISTRUST or TRUST_E_SUBJECT_NOT_TRUSTED
            or CERT_E_UNTRUSTEDROOT or CERT_E_UNTRUSTEDTESTROOT or CERT_E_UNTRUSTEDCA or CERT_E_REVOKED
            or CERT_E_EXPIRED or CERT_E_CHAINING or CERT_E_WRONG_USAGE or CERT_E_PURPOSE
            or CRYPT_E_SECURITY_SETTINGS => SignatureStatus.Invalid,
        _ => SignatureStatus.Unverifiable, // ex. eroare de acces, fisier blocat, revocare offline, resurse insuficiente
    };

    private static bool WinVerifyTrustOnFile(string path, out uint code)
    {
        var pathPtr = Marshal.StringToHGlobalUni(path);
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = pathPtr,
        };
        var filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        try
        {
            Marshal.StructureToPtr(fileInfo, filePtr, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = filePtr,
                dwStateAction = WTD_STATEACTION_IGNORE,
                dwProvFlags = WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL,
            };
            var action = GenericVerifyV2;
            code = unchecked((uint)WinVerifyTrust(new IntPtr(-1), ref action, ref data));
            return code == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(filePtr);
            Marshal.FreeHGlobal(pathPtr);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
