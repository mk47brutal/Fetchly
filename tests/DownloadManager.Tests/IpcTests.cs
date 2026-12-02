using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using DownloadManager.Core;
using DownloadManager.Core.Ipc;
using DownloadManager.NativeHost;
using static DownloadManager.Tests.TestHelpers;

namespace DownloadManager.Tests;

internal static class IpcTestUtil
{
    public static byte[] Req(string command, object? payload = null, int v = 1, string id = "t1") =>
        JsonSerializer.SerializeToUtf8Bytes(new { v, id, command, payload }, IpcProtocol.Json);

    public static JsonElement Parse(byte[] bytes) => JsonDocument.Parse(bytes).RootElement.Clone();

    public static string ErrorCode(byte[] bytes)
    {
        var root = Parse(bytes);
        Assert.False(root.GetProperty("ok").GetBoolean());
        return root.GetProperty("error").GetProperty("code").GetString()!;
    }
}

public class IpcFramingTests
{
    [Fact]
    public async Task Frames_round_trip()
    {
        var ms = new MemoryStream();
        await IpcFraming.WriteFrameAsync(ms, Encoding.UTF8.GetBytes("{\"a\":1}"), default);
        ms.Position = 0;
        var frame = await IpcFraming.ReadFrameAsync(ms, 1024, default);
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(frame!));
        Assert.Null(await IpcFraming.ReadFrameAsync(ms, 1024, default)); // clean EOF
    }

    [Fact]
    public async Task Length_prefix_is_little_endian_like_native_messaging()
    {
        var ms = new MemoryStream();
        await IpcFraming.WriteFrameAsync(ms, new byte[258], default);
        Assert.Equal(new byte[] { 2, 1, 0, 0 }, ms.ToArray()[..4]);
    }

    [Fact]
    public async Task Oversized_and_empty_frames_are_rejected()
    {
        var big = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(big, 5000);
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFraming.ReadFrameAsync(new MemoryStream(big), 1024, default));
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFraming.ReadFrameAsync(new MemoryStream(new byte[4]), 1024, default));

        var huge = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(huge, uint.MaxValue);
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFraming.ReadFrameAsync(new MemoryStream(huge), IpcProtocol.MaxMessageBytes, default));
    }

    [Fact]
    public async Task Truncated_frames_fail_instead_of_returning_partial_data()
    {
        var data = new byte[] { 10, 0, 0, 0, 1, 2, 3 };
        await Assert.ThrowsAsync<EndOfStreamException>(() => IpcFraming.ReadFrameAsync(new MemoryStream(data), 1024, default));
    }
}

public class IpcParserTests
{
    [Fact]
    public void Accepts_a_valid_request_and_keeps_the_id()
    {
        Assert.True(IpcParser.TryParse(IpcTestUtil.Req("ping"), out var req, out _, out var id));
        Assert.Equal("ping", req.Command);
        Assert.Equal("t1", id);
    }

    [Theory]
    [InlineData("not json", "invalid_json")]
    [InlineData("[1,2]", "bad_request")]
    [InlineData("{\"v\":2,\"command\":\"ping\"}", "unsupported_version")]
    [InlineData("{\"command\":\"ping\"}", "unsupported_version")]
    [InlineData("{\"v\":1}", "bad_request")]
    [InlineData("{\"v\":1,\"command\":\"format_c\"}", "unknown_command")]
    [InlineData("{\"v\":1,\"command\":\"ping\",\"payload\":\"x\"}", "bad_request")]
    [InlineData("{\"v\":1,\"command\":\"ping\",\"id\":5}", "bad_request")]
    public void Rejects_malformed_requests(string json, string expectedCode)
    {
        Assert.False(IpcParser.TryParse(Encoding.UTF8.GetBytes(json), out _, out var error, out _));
        Assert.Equal(expectedCode, error.Code);
    }

    [Fact]
    public void Rejects_oversized_messages_and_runaway_nesting()
    {
        var big = new byte[IpcProtocol.MaxMessageBytes + 1];
        Assert.False(IpcParser.TryParse(big, out _, out var e1, out _));
        Assert.Equal("message_too_large", e1.Code);

        var nested = Encoding.UTF8.GetBytes("{\"v\":1,\"command\":\"ping\",\"payload\":" + new string('[', 50) + new string(']', 50) + "}");
        Assert.False(IpcParser.TryParse(nested, out _, out var e2, out _));
        Assert.Equal("invalid_json", e2.Code);
    }

    private static AddDownloadRequest? TryAdd(object payload, out IpcError? error)
    {
        IpcParser.TryParse(IpcTestUtil.Req("add_download", payload), out var req, out _, out _);
        return IpcParser.TryGetAddDownload(req!.Payload, out var add, out error) ? add : null;
    }

    [Fact]
    public void Add_download_accepts_http_and_https_only()
    {
        Assert.NotNull(TryAdd(new { url = "https://example.com/a.zip" }, out _));
        Assert.NotNull(TryAdd(new { url = "http://example.com/a.zip", source = "browser" }, out _));
        foreach (var bad in new[] { "ftp://example.com/a", "file:///C:/a.exe", "javascript:alert(1)", "data:text/html,x", "blob:https://a/b", "" })
        {
            Assert.Null(TryAdd(new { url = bad }, out var error));
            Assert.Equal("invalid_url", error!.Code);
        }
    }

    [Fact]
    public void Add_download_refuses_destination_paths_and_unknown_fields()
    {
        foreach (var field in new[] { "destination", "path", "directory", "command", "exec" })
        {
            var payload = new Dictionary<string, object> { ["url"] = "https://example.com/a", [field] = @"C:\Windows\System32" };
            Assert.Null(TryAdd(payload, out var error));
            Assert.Equal("field_not_allowed", error!.Code);
        }
    }

    [Fact]
    public void Add_download_sanitises_file_names()
    {
        var add = TryAdd(new { url = "https://example.com/a", fileName = @"..\..\Windows\evil.exe" }, out _);
        Assert.Equal("evil.exe", add!.FileName);
    }
}

public class IpcHandlerTests
{
    private static IpcCommandHandler NewHandler(Rig rig, Func<string, Task>? open = null) =>
        new(rig.Manager, new DownloadManagerOptions { DefaultDirectory = rig.OutDir }, open);

    [Fact]
    public async Task Ping_and_status_work()
    {
        await using var rig = new Rig(1000);
        await rig.Manager.InitializeAsync();
        var h = NewHandler(rig);

        var ping = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("ping")));
        Assert.True(ping.GetProperty("ok").GetBoolean());
        Assert.True(ping.GetProperty("data").GetProperty("pong").GetBoolean());

        var status = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("get_status")));
        Assert.Equal(0, status.GetProperty("data").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Add_download_really_downloads_the_file()
    {
        await using var rig = new Rig(1_000_000);
        await rig.Manager.InitializeAsync();
        var h = NewHandler(rig);

        var reply = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("add_download", new { url = rig.Url, source = "browser" })));
        Assert.True(reply.GetProperty("ok").GetBoolean());
        var id = Guid.Parse(reply.GetProperty("data").GetProperty("id").GetString()!);
        Assert.False(reply.GetProperty("data").GetProperty("duplicate").GetBoolean());

        await rig.Manager.WaitAsync(id);
        var item = rig.Manager.Get(id);
        Assert.Equal(DownloadStatus.Completed, item.Status);
        Assert.Equal(rig.Server.Content, await File.ReadAllBytesAsync(item.FinalPath));
    }

    [Fact]
    public async Task Same_url_twice_is_not_downloaded_twice()
    {
        await using var rig = new Rig(8_000_000);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();
        var h = NewHandler(rig);

        var first = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("add_download", new { url = rig.Url })));
        var second = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("add_download", new { url = rig.Url })));

        Assert.True(second.GetProperty("data").GetProperty("duplicate").GetBoolean());
        Assert.Equal(first.GetProperty("data").GetProperty("id").GetString(), second.GetProperty("data").GetProperty("id").GetString());
        Assert.Single(rig.Manager.Items);

        await rig.Manager.CancelAsync(Guid.Parse(first.GetProperty("data").GetProperty("id").GetString()!));
    }

    [Fact]
    public async Task Pause_resume_cancel_and_recent_work_over_the_protocol()
    {
        await using var rig = new Rig(8_000_000);
        rig.Server.ChunkDelayMs = 5;
        await rig.Manager.InitializeAsync();
        var h = NewHandler(rig);

        var add = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("add_download", new { url = rig.Url })));
        var idText = add.GetProperty("data").GetProperty("id").GetString()!;
        var item = rig.Manager.Get(Guid.Parse(idText));
        Assert.True(await WaitUntilAsync(() => item.DownloadedBytes > 0));

        var paused = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("pause_download", new { id = idText })));
        Assert.Equal("paused", paused.GetProperty("data").GetProperty("status").GetString());

        var recent = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("get_recent_downloads", new { limit = 5 })));
        var first = recent.GetProperty("data").GetProperty("downloads")[0];
        Assert.Equal(idText, first.GetProperty("id").GetString());
        Assert.False(first.TryGetProperty("url", out _)); // URLs may contain signed tokens and are never returned

        rig.Server.ChunkDelayMs = 0;
        var resumed = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("resume_download", new { id = idText })));
        Assert.True(resumed.GetProperty("ok").GetBoolean());
        await rig.Manager.WaitAsync(item.Id);
        Assert.Equal(DownloadStatus.Completed, item.Status);
    }

    [Fact]
    public async Task Bad_ids_and_unknown_downloads_return_structured_errors()
    {
        await using var rig = new Rig(10);
        await rig.Manager.InitializeAsync();
        var h = NewHandler(rig);

        Assert.Equal("invalid_id", IpcTestUtil.ErrorCode(await h.HandleAsync(IpcTestUtil.Req("pause_download", new { id = "nope" }))));
        Assert.Equal("not_found", IpcTestUtil.ErrorCode(await h.HandleAsync(IpcTestUtil.Req("pause_download", new { id = Guid.NewGuid().ToString() }))));
        Assert.Equal("unknown_command", IpcTestUtil.ErrorCode(await h.HandleAsync(IpcTestUtil.Req("shell", new { cmd = "calc" }))));
    }

    [Fact]
    public async Task Open_folder_only_ever_opens_the_configured_downloads_directory()
    {
        await using var rig = new Rig(10);
        await rig.Manager.InitializeAsync();
        string? opened = null;
        var h = NewHandler(rig, dir => { opened = dir; return Task.CompletedTask; });

        // Any path the extension tries to smuggle in is rejected? It is simply not part of the protocol: payload is ignored.
        var reply = IpcTestUtil.Parse(await h.HandleAsync(IpcTestUtil.Req("open_downloads_folder", new { path = @"C:\Windows" })));
        Assert.True(reply.GetProperty("ok").GetBoolean());
        Assert.Equal(rig.OutDir, opened);

        var noCallback = NewHandler(rig, null);
        Assert.Equal("not_supported", IpcTestUtil.ErrorCode(await noCallback.HandleAsync(IpcTestUtil.Req("open_downloads_folder"))));
    }
}

public class NativeHostTests
{
    private static string NewPipeName() => "Fetchly.Test." + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Host_forwards_through_the_real_named_pipe_to_the_app()
    {
        await using var rig = new Rig(500_000);
        await rig.Manager.InitializeAsync();
        var pipe = NewPipeName();
        await using var server = new IpcPipeServer(
            new IpcCommandHandler(rig.Manager, new DownloadManagerOptions { DefaultDirectory = rig.OutDir }), pipe);
        server.Start();

        var host = new HostMessageProcessor(new AppForwarder(pipe, appPath: null));

        var ping = IpcTestUtil.Parse(await host.ProcessAsync(IpcTestUtil.Req("ping")));
        Assert.True(ping.GetProperty("data").GetProperty("appConnected").GetBoolean());

        var add = IpcTestUtil.Parse(await host.ProcessAsync(IpcTestUtil.Req("add_download", new { url = rig.Url })));
        Assert.True(add.GetProperty("ok").GetBoolean());
        var id = Guid.Parse(add.GetProperty("data").GetProperty("id").GetString()!);
        await rig.Manager.WaitAsync(id);
        Assert.Equal(DownloadStatus.Completed, rig.Manager.Get(id).Status);
    }

    [Fact]
    public async Task Host_reports_app_unavailable_when_the_app_is_not_running()
    {
        var host = new HostMessageProcessor(new AppForwarder(NewPipeName(), appPath: Path.Combine(Path.GetTempPath(), "does-not-exist.exe")));

        var ping = IpcTestUtil.Parse(await host.ProcessAsync(IpcTestUtil.Req("ping")));
        Assert.True(ping.GetProperty("ok").GetBoolean());
        Assert.False(ping.GetProperty("data").GetProperty("appConnected").GetBoolean());

        Assert.Equal("app_unavailable",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("add_download", new { url = "https://example.com/a.zip" }))));
        Assert.Equal("app_unavailable",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("get_status"))));
    }

    [Fact]
    public async Task Host_rejects_bad_input_without_contacting_the_app()
    {
        var host = new HostMessageProcessor(new AppForwarder(NewPipeName(), appPath: null));

        Assert.Equal("invalid_url",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("add_download", new { url = "file:///C:/Windows/notepad.exe" }))));
        Assert.Equal("field_not_allowed",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("add_download", new { url = "https://a.com/x", destination = @"C:\Windows" }))));
        Assert.Equal("unsupported_version",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("ping", v: 9))));
        Assert.Equal("invalid_json",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(Encoding.UTF8.GetBytes("{broken"))));
        Assert.Equal("invalid_id",
            IpcTestUtil.ErrorCode(await host.ProcessAsync(IpcTestUtil.Req("cancel_download", new { id = "1; del *" }))));
    }
}
