namespace Meridian.OneDriveMonitor.Config;

/// <summary>Adrese externe permise: doar HTTPS spre domenii oficiale Microsoft.</summary>
public static class OfficialLinks
{
    public const string DefaultOneDriveDownloadUrl = "https://www.microsoft.com/en-us/microsoft-365/onedrive/download";

    public static bool IsAllowed(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo) || !uri.IsDefaultPort) return false;

        var host = uri.IdnHost.ToLowerInvariant();
        return host == "microsoft.com" || host.EndsWith(".microsoft.com", StringComparison.Ordinal)
               || host == "onedrive.live.com";
    }
}
