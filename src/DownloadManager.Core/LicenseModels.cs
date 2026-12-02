using System.Text.Json.Serialization;

namespace DownloadManager.Core;

public sealed record LicensePayload(
    [property: JsonPropertyName("product")] string Product,
    [property: JsonPropertyName("customer")] string Customer,
    [property: JsonPropertyName("issuedAt")] DateTimeOffset IssuedAt,
    [property: JsonPropertyName("expiresAt")] DateTimeOffset? ExpiresAt,
    [property: JsonPropertyName("keyId")] string KeyId);

public sealed record LicenseState(
    bool IsLicensed,
    bool IsTrial,
    bool CanDownload,
    DateTimeOffset? TrialEndsAt,
    DateTimeOffset? LicenseExpiresAt,
    string Customer,
    string Message)
{
    public int TrialStreak { get; init; }
    public int TrialBonusDays { get; init; }
    public int NextTrialRewardDays { get; init; }
    public static LicenseState Trial(DateTimeOffset endsAt) =>
        new(false, true, true, endsAt, null, "", $"Trial · {Math.Max(0, (endsAt - DateTimeOffset.UtcNow).Days)} days remaining");

    public static LicenseState Licensed(string customer, DateTimeOffset? expiresAt) =>
        new(true, false, true, null, expiresAt, customer, expiresAt is null ? "Licensed" : $"Licensed · expires {expiresAt:yyyy-MM-dd}");

    public static LicenseState Locked(string message) =>
        new(false, false, false, null, null, "", message);
}

public sealed class LicenseRequiredException : InvalidOperationException
{
    public LicenseRequiredException(string message) : base(message) { }
}
