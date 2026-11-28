using System.Net.Sockets;

namespace Meridian.OneDriveMonitor.Connectivity;

public enum EndpointOutcome
{
    Success,
    /// <summary>Esec de retea: DNS, conexiune refuzata, retea inaccesibila.</summary>
    NetworkFailure,
    Timeout,
    /// <summary>Raspuns neasteptat (status sau continut): portal captiv, proxy, filtrare.</summary>
    Unexpected,
}

/// <summary>
/// Testeaza endpoint-urile Microsoft folosite de Windows pentru starea conexiunii (NCSI). Nu trimite date
/// personale (cerere GET simpla, fara cookie-uri/autentificare). Redirectarile nu sunt urmate.
/// </summary>
public sealed class HttpConnectivityProbe : IConnectivityProbe, IDisposable
{
    public static readonly (string Url, string Expected)[] DefaultEndpoints =
    {
        ("http://www.msftconnecttest.com/connecttest.txt", "Microsoft Connect Test"),
        ("http://www.msftncsi.com/ncsi.txt", "Microsoft NCSI"),
    };

    private readonly HttpClient _http;
    private readonly (string Url, string Expected)[] _endpoints;

    public HttpConnectivityProbe(HttpMessageHandler? handler = null, TimeSpan? timeout = null,
        (string Url, string Expected)[]? endpoints = null)
    {
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(8),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Meridian-OneDriveMonitor-Connectivity");
        _endpoints = endpoints ?? DefaultEndpoints;
    }

    public async Task<ConnectivityResult> CheckAsync(CancellationToken cancellationToken)
    {
        // Endpoint-urile se verifica in paralel, cu timeout; primul succes este suficient pentru "Online".
        var outcomes = await Task.WhenAll(_endpoints.Select(e => TestAsync(e.Url, e.Expected, cancellationToken)))
            .ConfigureAwait(false);
        return Aggregate(outcomes);
    }

    /// <summary>Un singur succes = Online. "Offline" doar daca TOATE (cel putin doua) au esuat la nivel de retea; altfel neconcludent.</summary>
    public static ConnectivityResult Aggregate(IReadOnlyCollection<EndpointOutcome> outcomes)
    {
        if (outcomes.Any(o => o == EndpointOutcome.Success)) return ConnectivityResult.Online;
        if (outcomes.Count >= 2 && outcomes.All(o => o == EndpointOutcome.NetworkFailure)) return ConnectivityResult.Offline;
        return ConnectivityResult.Inconclusive;
    }

    private async Task<EndpointOutcome> TestAsync(string url, string expected, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return EndpointOutcome.Unexpected;

            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return body.Trim() == expected ? EndpointOutcome.Success : EndpointOutcome.Unexpected;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return EndpointOutcome.Timeout; } // timeout-ul HttpClient
        catch (HttpRequestException ex) when (ex.InnerException is SocketException or IOException) { return EndpointOutcome.NetworkFailure; }
        catch (HttpRequestException ex) when (ex.HttpRequestError is HttpRequestError.NameResolutionError
                                                  or HttpRequestError.ConnectionError) { return EndpointOutcome.NetworkFailure; }
        catch (HttpRequestException) { return EndpointOutcome.Unexpected; }
        catch (Exception) { return EndpointOutcome.Unexpected; }
    }

    public void Dispose() => _http.Dispose();
}
