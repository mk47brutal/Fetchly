using DownloadManager.Core;

namespace DownloadManager.Networking;

public static class FileNameResolver
{
    /// <summary>Content-Disposition (filename* preferred) first, then the final URL after redirects.</summary>
    public static string Resolve(HttpResponseMessage response, Uri requestUri)
    {
        var disposition = response.Content.Headers.ContentDisposition;
        var name = disposition?.FileNameStar ?? disposition?.FileName;
        if (!string.IsNullOrWhiteSpace(name))
            return FileNameHelper.Sanitize(name.Trim().Trim('"'));

        var finalUri = response.RequestMessage?.RequestUri ?? requestUri;
        return FileNameHelper.FromUrl(finalUri);
    }
}
