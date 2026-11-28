namespace Meridian.OneDriveMonitor.Monitoring;

public enum SignatureStatus
{
    /// <summary>Semnatura exista si lantul de certificate este de incredere (verificat de Windows).</summary>
    Trusted,
    /// <summary>Fisierul nu are semnatura Authenticode.</summary>
    Unsigned,
    /// <summary>Semnatura exista dar este invalida (modificat, necunoscut, respins explicit, lant neincredere).</summary>
    Invalid,
    /// <summary>Verificarea nu a putut fi efectuata (eroare Windows, acces, mediu offline pentru o verificare necesara).</summary>
    Unverifiable,
}

/// <param name="SignerSubject">Subiectul certificatului semnatarului (doar daca <see cref="SignatureStatus.Trusted"/>).</param>
/// <param name="IssuerSubject">Emitentul certificatului semnatarului.</param>
/// <param name="Detail">Motiv tehnic pentru jurnal (cod de eroare), fara date personale.</param>
public sealed record SignatureInfo(SignatureStatus Status, string? SignerSubject = null, string? IssuerSubject = null, string? Detail = null, string? ProductName = null, string? OriginalFilename = null);

public interface IAuthenticodeVerifier
{
    SignatureInfo Verify(string path);
}

public enum ExecutableValidation
{
    /// <summary>Cale sigura, fisier existent, semnatura valida de la Microsoft Corporation.</summary>
    Trusted,
    /// <summary>Calea nu indica un fisier OneDrive.exe (ignorat, nu este un candidat).</summary>
    NotOneDrive,
    NotFound,
    /// <summary>Cale relativa, UNC sau pe unitate non-locala (retea, amovibila).</summary>
    UnsafeLocation,
    Unsigned,
    InvalidSignature,
    /// <summary>Semnatura valida, dar nu de la Microsoft Corporation.</summary>
    UntrustedPublisher,
    /// <summary>Semnat de Microsoft, dar metadatele semnate nu indica OneDrive (ex. alt binar Microsoft redenumit OneDrive.exe).</summary>
    IdentityMismatch,
    Unverifiable,
}

public interface IExecutableValidator
{
    ExecutableValidation Validate(string path);
}

public static class ExecutableValidationExtensions
{
    /// <summary>Respingeri care indica un fisier suspect (nu doar lipsa sau imposibilitatea verificarii).</summary>
    public static bool IsSecurityRejection(this ExecutableValidation v) =>
        v is ExecutableValidation.UnsafeLocation or ExecutableValidation.Unsigned
            or ExecutableValidation.InvalidSignature or ExecutableValidation.UntrustedPublisher
            or ExecutableValidation.IdentityMismatch;
}
