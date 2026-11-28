using System.Collections.Concurrent;

namespace Meridian.OneDriveMonitor.Monitoring;

/// <summary>
/// Validare in ordine: forma caii, unitate locala fixa, existenta fisierului, semnatura Authenticode
/// (verificata de Windows), apoi identitatea semnatarului. Metadatele versiunii NU sunt folosite ca dovada.
/// </summary>
public sealed class OneDriveExecutableValidator : IExecutableValidator
{
    private const string Publisher = "Microsoft Corporation";

    private readonly IAuthenticodeVerifier _verifier;

    public OneDriveExecutableValidator(IAuthenticodeVerifier verifier) => _verifier = verifier;

    public ExecutableValidation Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return ExecutableValidation.NotOneDrive;

        string full;
        try
        {
            if (!Path.IsPathFullyQualified(path)) return ExecutableValidation.UnsafeLocation;
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return ExecutableValidation.UnsafeLocation;
        }

        if (!string.Equals(Path.GetFileName(full), OneDriveLocator.ExecutableName, StringComparison.OrdinalIgnoreCase))
            return ExecutableValidation.NotOneDrive;

        if (!IsLocalFixedDrive(full)) return ExecutableValidation.UnsafeLocation;

        try { if (!File.Exists(full)) return ExecutableValidation.NotFound; }
        catch (Exception) { return ExecutableValidation.Unverifiable; }

        SignatureInfo info;
        try { info = _verifier.Verify(full); }
        catch (Exception) { return ExecutableValidation.Unverifiable; }

        return info.Status switch
        {
            SignatureStatus.Unsigned => ExecutableValidation.Unsigned,
            SignatureStatus.Invalid => ExecutableValidation.InvalidSignature,
            SignatureStatus.Trusted when !IsMicrosoftSigner(info.SignerSubject, info.IssuerSubject)
                => ExecutableValidation.UntrustedPublisher,
            // Metadatele sunt de incredere DOAR pentru ca fac parte din fisierul semnat; ele completeaza, nu inlocuiesc semnatura.
            SignatureStatus.Trusted when !LooksLikeOneDrive(info)
                => ExecutableValidation.IdentityMismatch,
            SignatureStatus.Trusted => ExecutableValidation.Trusted,
            _ => ExecutableValidation.Unverifiable,
        };
    }

    private static bool LooksLikeOneDrive(SignatureInfo info) =>
        string.Equals(info.OriginalFilename, OneDriveLocator.ExecutableName, StringComparison.OrdinalIgnoreCase)
        || (info.ProductName?.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>Calea trebuie sa fie pe o unitate fixa locala (nu UNC, retea, amovibila, RAM virtuala de retea).</summary>
    private static bool IsLocalFixedDrive(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try { return new DriveInfo(root).DriveType == DriveType.Fixed; }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// Semnatarul trebuie sa fie CN si O = "Microsoft Corporation", iar emitentul sa aiba O = "Microsoft Corporation"
    /// (CA Microsoft). O potrivire de nume pe un certificat de alt emitent nu este suficienta.
    /// </summary>
    public static bool IsMicrosoftSigner(string? signerSubject, string? issuerSubject) =>
        GetRdn(signerSubject, "CN") == Publisher
        && GetRdn(signerSubject, "O") == Publisher
        && GetRdn(issuerSubject, "O") == Publisher;

    /// <summary>Valoarea (exacta, case-sensitive) primului RDN cu numele dat dintr-un DN; null daca lipseste.</summary>
    public static string? GetRdn(string? distinguishedName, string name)
    {
        if (string.IsNullOrEmpty(distinguishedName)) return null;

        var prefix = name + "=";
        foreach (var part in SplitRdns(distinguishedName))
        {
            var p = part.Trim();
            if (!p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var value = p[prefix.Length..].Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            return value;
        }

        return null;
    }

    private static IEnumerable<string> SplitRdns(string dn)
    {
        var start = 0;
        var quoted = false;
        for (var i = 0; i < dn.Length; i++)
        {
            if (dn[i] == '"') quoted = !quoted;
            else if (dn[i] == ',' && !quoted)
            {
                yield return dn[start..i];
                start = i + 1;
            }
        }

        yield return dn[start..];
    }
}

/// <summary>Memoreaza doar rezultatele "Trusted" pentru (cale, dimensiune, data modificarii); orice schimbare reverifica.</summary>
public sealed class CachingExecutableValidator : IExecutableValidator
{
    private readonly IExecutableValidator _inner;
    private readonly ConcurrentDictionary<string, (long Length, DateTime Written)> _trusted = new(StringComparer.OrdinalIgnoreCase);

    public CachingExecutableValidator(IExecutableValidator inner) => _inner = inner;

    public ExecutableValidation Validate(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (info.Exists && _trusted.TryGetValue(info.FullName, out var known)
                && known.Length == info.Length && known.Written == info.LastWriteTimeUtc)
                return ExecutableValidation.Trusted;

            var result = _inner.Validate(path);
            if (result == ExecutableValidation.Trusted && info.Exists)
                _trusted[info.FullName] = (info.Length, info.LastWriteTimeUtc);
            else if (info.Exists)
                _trusted.TryRemove(info.FullName, out _);
            return result;
        }
        catch (Exception)
        {
            return _inner.Validate(path);
        }
    }
}
