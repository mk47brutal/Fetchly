using DownloadManager.Core;

namespace DownloadManager.Tests;

public class FileNameHelperTests
{
    [Theory]
    [InlineData("..\\..\\evil.exe", "evil.exe")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\system32\\cmd.exe", "cmd.exe")]
    [InlineData("a<b>c:d\"e|f?g*h.txt", "a_b_c_d_e_f_g_h.txt")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("report. ", "report")]
    [InlineData("..", "download")]
    [InlineData("", "download")]
    [InlineData("résumé 日本語.pdf", "résumé 日本語.pdf")]
    public void Sanitize_produces_safe_names(string input, string expected) =>
        Assert.Equal(expected, FileNameHelper.Sanitize(input));

    [Fact]
    public void Sanitize_limits_length_and_keeps_extension()
    {
        var result = FileNameHelper.Sanitize(new string('a', 500) + ".zip");
        Assert.True(result.Length <= 200);
        Assert.EndsWith(".zip", result);
    }

    [Theory]
    [InlineData("https://example.com/files/archive.zip?token=abc", "archive.zip")]
    [InlineData("https://example.com/files/my%20file%20%E2%82%AC.txt", "my file €.txt")]
    [InlineData("https://example.com/", "example.com")]
    public void FromUrl_decodes_last_segment(string url, string expected) =>
        Assert.Equal(expected, FileNameHelper.FromUrl(new Uri(url)));
}

public class UrlValidatorTests
{
    [Theory]
    [InlineData("http://example.com/a.zip")]
    [InlineData("  https://example.com/a.zip  ")]
    public void Accepts_http_and_https(string url) =>
        Assert.True(UrlValidator.TryParse(url, out _, out _));

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("ftp://example.com/a.zip")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain;base64,AAAA")]
    public void Rejects_everything_else(string url)
    {
        Assert.False(UrlValidator.TryParse(url, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Redact_hides_query_and_path() =>
        Assert.Equal("https://example.com/...", UrlValidator.Redact("https://example.com/a/b.zip?sig=SECRET"));
}
