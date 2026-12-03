using System.Net;

namespace DownloadManager.Networking;

public static class DownloadHttpClientFactory
{
    /// <summary>
    /// HttpClient tuned for large streaming downloads. Certificate validation is left at its secure default.
    /// Automatic decompression is off so byte counts and Range offsets refer to the bytes on the wire.
    /// </summary>
    public static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 20,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(30),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan, // streaming; cancellation is via CancellationToken
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36 Edg/130.0.0.0");
        return client;
    }
}
