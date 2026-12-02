using System.Net;

namespace DownloadManager.Core;

/// <summary>Exponential backoff that honours the server's Retry-After.</summary>
public sealed class RetryPolicy
{
    public const double MaxRetryAfterSeconds = 600;

    public int MaxRetries { get; set; } = 5;
    public double BaseDelaySeconds { get; set; } = 2;
    public double MaxDelaySeconds { get; set; } = 60;
    public bool UseJitter { get; set; } = true;

    /// <param name="attempt">1 for the first retry.</param>
    public TimeSpan GetDelay(int attempt, TimeSpan? retryAfter = null)
    {
        if (retryAfter is TimeSpan serverDelay)
            return TimeSpan.FromSeconds(Math.Clamp(serverDelay.TotalSeconds, 0, MaxRetryAfterSeconds));

        var seconds = Math.Min(MaxDelaySeconds, BaseDelaySeconds * Math.Pow(2, Math.Max(0, attempt - 1)));
        if (UseJitter) seconds *= 0.8 + Random.Shared.NextDouble() * 0.4;
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Network hiccups and server overload are retried; 403/404/410, bad input and disk errors are not.</summary>
    public static bool IsRetryable(Exception ex) => ex switch
    {
        OperationCanceledException => false,
        DownloadException d => d.IsTransient,
        FileNotFoundException or DirectoryNotFoundException or PathTooLongException => false,
        IOException io when IsDiskFull(io) => false,
        IOException or HttpRequestException => true,
        _ => false,
    };

    public static bool IsTransientStatus(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
        || (int)code == 425;

    private static bool IsDiskFull(IOException ex) => (ex.HResult & 0xFFFF) is 0x70 or 0x27; // ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL
}
