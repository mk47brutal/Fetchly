using DownloadManager.Core;

namespace DownloadManager.Networking;

/// <summary>Sends plain files to the HTTP engine and video-page links (items with a MediaFormat) to the media engine.</summary>
public sealed class RoutingDownloadEngine : IDownloadEngine
{
    private readonly IDownloadEngine _http;
    private readonly IDownloadEngine _media;

    public RoutingDownloadEngine(IDownloadEngine http, IDownloadEngine media)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _media = media ?? throw new ArgumentNullException(nameof(media));
    }

    public Task RunAsync(DownloadItem item, IProgress<DownloadProgress> progress, CancellationToken ct) =>
        (item.MediaFormat is null ? _http : _media).RunAsync(item, progress, ct);
}
