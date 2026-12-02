using System.Runtime.Versioning;
using DownloadManager.Core;

namespace DownloadManager.Tests;

[SupportedOSPlatform("windows")]
public class LicenseServiceTests
{
    [Fact]
    public void InvalidKey_IsRejected()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            Assert.False(service.TryActivate("FCL1.invalid.invalid", out _));
            Assert.False(service.Current.IsLicensed);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void FreshTrial_Is49Days()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            var now = DateTimeOffset.UtcNow;
            var state = service.Evaluate(now);
            Assert.True(state.IsTrial);
            Assert.True(state.CanDownload);
            Assert.InRange(state.TrialEndsAt!.Value, now.AddDays(48.99), now.AddDays(49.01));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ClockRollback_IsDetectedAfterTrialRecordExists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            var now = DateTimeOffset.UtcNow;
            Assert.True(service.Evaluate(now).IsTrial);
            Assert.False(service.Evaluate(now.AddDays(-1)).CanDownload);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void StreakRewards_AddBonusDaysAtMilestones()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            var start = DateTimeOffset.UtcNow;

            var day1 = service.Evaluate(start);
            Assert.Equal(1, day1.Streak);
            Assert.Equal(0, day1.BonusDays);

            var day3 = service.Evaluate(start.AddDays(2));
            Assert.Equal(3, day3.Streak);
            Assert.Equal(1, day3.BonusDays);

            var day7 = service.Evaluate(start.AddDays(6));
            Assert.Equal(7, day7.Streak);
            Assert.Equal(3, day7.BonusDays);

            var day14 = service.Evaluate(start.AddDays(13));
            Assert.Equal(14, day14.Streak);
            Assert.Equal(6, day14.BonusDays);

            var day45 = service.Evaluate(start.AddDays(44));
            Assert.Equal(45, day45.Streak);
            Assert.Equal(28, day45.BonusDays);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void MissedDay_ResetsStreakWithoutRemovingEarnedBonus()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            var start = DateTimeOffset.UtcNow;
            service.Evaluate(start);
            var day3 = service.Evaluate(start.AddDays(2));
            Assert.Equal(1, day3.BonusDays);

            var afterMiss = service.Evaluate(start.AddDays(4));
            Assert.Equal(1, afterMiss.Streak);
            Assert.Equal(1, afterMiss.BonusDays);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
