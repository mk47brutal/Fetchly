using System.Runtime.Versioning;
using System.Text;
using System.Security.Cryptography;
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
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ClockRollback_IsDetectedAfterTrialRecordExists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fetchly-license-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var service = new LicenseService(dir);
            var now = DateTimeOffset.UtcNow;
            var first = service.Evaluate(now);
            Assert.True(first.IsTrial);
            var rolledBack = service.Evaluate(now.AddDays(-1));
            Assert.False(rolledBack.CanDownload);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}