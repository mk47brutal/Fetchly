using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace DownloadManager.Core;

[SupportedOSPlatform("windows")]
public sealed class LicenseService
{
    public const int TrialDays = 49;
    private const string Product = "Fetchly";
    private const string LicensePrefix = "FCL1";

    private static readonly (int Streak, int RewardDays)[] StreakRewards =
    [
        (3, 1), (7, 2), (14, 3), (21, 5), (30, 7), (45, 10),
    ];

    private const string PublicKeyPem = """
-----BEGIN PUBLIC KEY-----
MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAmr+b3c2zXdgEuEO5jhMa
fqD0qNs1KprMpnsjmRPcao/8Wb2yWU+US2sX/TF3L/zqEMomH1tGTnNnapH3332o
A6Oo82aBPCPzx9Xo+lvGyN3x7jdJNG8akwEaidv1CGRd6KZka5/vsalSO8PX8LFw
3jj2dEKnrx/zOoDgoLOVWlLHFSy3su4ze0/MFgloENmqjMvHYyNcxWPrXlOl7nr9
/uroV58aNuCYUcDzytZFCuSZF+1acVuMLPpG7VoN67vR1sS4q2nZYwWDurVTkfi2
R4JI367OvFzDVf95DBPq1M1HBp5uin1tJnOiNjPPS8kgBMQGoRGnw4T8vS++3niq
GwIDAQAB
-----END PUBLIC KEY-----
""";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _licensePath;
    private readonly string _trialPath;

    public LicenseService(string dataDirectory)
    {
        var directory = Path.GetFullPath(dataDirectory);
        Directory.CreateDirectory(directory);
        _licensePath = Path.Combine(directory, "license.key");
        _trialPath = Path.Combine(directory, "trial.dat");
    }

    public string LicensePath => _licensePath;
    public LicenseState Current => Evaluate(DateTimeOffset.UtcNow);

    public LicenseState Evaluate(DateTimeOffset now)
    {
        var licensed = TryReadLicense(now);
        if (licensed is not null) return licensed;

        var trial = ReadOrCreateTrial(now);
        if (trial.LastSeenAt > now.AddMinutes(5))
            return LicenseState.Locked("The system clock moved backwards. Set the correct Windows date/time or enter a license key.");

        trial = UpdateStreak(trial, now);
        var ends = trial.FirstSeenAt.AddDays(TrialDays + trial.BonusDays);

        if (now <= ends)
        {
            WriteTrial(trial with { LastSeenAt = now });
            return LicenseState.Trial(ends, trial.Streak, trial.BonusDays, NextRewardFor(trial.Streak));
        }

        return LicenseState.Locked($"Your {TrialDays}-day trial has expired. Enter a Fetchly license key to continue downloading.");
    }

    public void EnsureCanDownload()
    {
        var state = Current;
        if (!state.CanDownload) throw new LicenseRequiredException(state.Message);
    }

    public bool TryActivate(string licenseText, out string message)
    {
        try
        {
            if (!TryParseAndVerify(licenseText, DateTimeOffset.UtcNow, out var payload, out var error))
            {
                message = error;
                return false;
            }

            File.WriteAllText(_licensePath, licenseText.Trim() + Environment.NewLine, new UTF8Encoding(false));
            message = payload!.ExpiresAt is null ? "License activated." : $"License activated until {payload.ExpiresAt:yyyy-MM-dd}.";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            message = "Could not save the license: " + ex.Message;
            return false;
        }
    }

    public LicenseState EvaluateForLicenseText(string text, DateTimeOffset now) =>
        TryParseAndVerify(text, now, out var payload, out _) && payload is not null
            ? LicenseState.Licensed(payload.Customer, payload.ExpiresAt)
            : LicenseState.Locked("Invalid license key.");

    private LicenseState? TryReadLicense(DateTimeOffset now)
    {
        if (!File.Exists(_licensePath)) return null;
        try
        {
            var text = File.ReadAllText(_licensePath).Trim();
            return TryParseAndVerify(text, now, out var payload, out _)
                ? LicenseState.Licensed(payload!.Customer, payload.ExpiresAt)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryParseAndVerify(string text, DateTimeOffset now, out LicensePayload? payload, out string error)
    {
        payload = null;
        error = "Invalid license key.";
        var parts = text.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !string.Equals(parts[0], LicensePrefix, StringComparison.Ordinal)) return false;

        try
        {
            var payloadBytes = Base64UrlDecode(parts[1]);
            var signature = Base64UrlDecode(parts[2]);
            payload = JsonSerializer.Deserialize<LicensePayload>(payloadBytes, JsonOptions);
            if (payload is null || !string.Equals(payload.Product, Product, StringComparison.Ordinal))
            {
                error = "This key is not a Fetchly license.";
                return false;
            }

            using var rsa = RSA.Create();
            rsa.ImportFromPem(PublicKeyPem);
            if (!rsa.VerifyData(payloadBytes, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            {
                payload = null;
                error = "The license signature is invalid.";
                return false;
            }

            if (payload.IssuedAt > now.AddMinutes(10))
            {
                payload = null;
                error = "The license was issued in the future.";
                return false;
            }

            if (payload.ExpiresAt is not null && now > payload.ExpiresAt.Value)
            {
                error = "This license has expired.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(payload.Customer) || string.IsNullOrWhiteSpace(payload.KeyId))
            {
                payload = null;
                error = "The license is incomplete.";
                return false;
            }

            return true;
        }
        catch (FormatException)
        {
            error = "The license key is malformed.";
            return false;
        }
        catch (JsonException)
        {
            error = "The license payload is malformed.";
            return false;
        }
        catch (CryptographicException)
        {
            error = "The license could not be verified.";
            return false;
        }
    }

    private TrialRecord ReadOrCreateTrial(DateTimeOffset now)
    {
        try
        {
            if (File.Exists(_trialPath))
            {
                var protectedBytes = File.ReadAllBytes(_trialPath);
                var plain = ProtectedData.Unprotect(protectedBytes, null, DataProtectionScope.CurrentUser);
                var record = JsonSerializer.Deserialize<TrialRecord>(plain, JsonOptions);
                if (record is not null && record.FirstSeenAt <= record.LastSeenAt)
                {
                    if (record.LastActiveDate == default)
                    {
                        record = record with
                        {
                            LastActiveDate = record.LastSeenAt.UtcDateTime.Date,
                            Streak = 1,
                            BonusDays = 0,
                            RewardMask = 0
                        };
                    }
                    return record;
                }
            }
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or JsonException) { }

        var fresh = new TrialRecord(Guid.NewGuid(), now, now, now.UtcDateTime.Date, 1, 0, 0);
        WriteTrial(fresh);
        return fresh;
    }

    private static TrialRecord UpdateStreak(TrialRecord record, DateTimeOffset now)
    {
        var today = now.UtcDateTime.Date;
        if (today <= record.LastActiveDate) return record;

        var gap = today - record.LastActiveDate;
        var streak = gap == TimeSpan.FromDays(1) ? record.Streak + 1 : 1;
        var bonus = record.BonusDays;
        var mask = record.RewardMask;

        for (var i = 0; i < StreakRewards.Length; i++)
        {
            var (requiredStreak, rewardDays) = StreakRewards[i];
            var bit = 1 << i;
            if (streak >= requiredStreak && (mask & bit) == 0)
            {
                bonus += rewardDays;
                mask |= bit;
            }
        }

        return record with { LastActiveDate = today, Streak = streak, BonusDays = bonus, RewardMask = mask };
    }

    private static int? NextRewardFor(int streak)
    {
        foreach (var (requiredStreak, _) in StreakRewards)
            if (streak < requiredStreak) return requiredStreak;
        return null;
    }

    private void WriteTrial(TrialRecord record)
    {
        try
        {
            var plain = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
            var protectedBytes = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
            var temp = _trialPath + ".tmp";
            File.WriteAllBytes(temp, protectedBytes);
            File.Move(temp, _trialPath, true);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException) { }
    }

    private static byte[] Base64UrlDecode(string text) =>
        Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/') + new string('=', (4 - text.Length % 4) % 4));

    private sealed record TrialRecord(
        Guid InstallId,
        DateTimeOffset FirstSeenAt,
        DateTimeOffset LastSeenAt,
        DateTime LastActiveDate,
        int Streak,
        int BonusDays,
        int RewardMask);
}
