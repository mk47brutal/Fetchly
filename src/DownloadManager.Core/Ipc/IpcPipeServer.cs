using System.IO.Pipes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DownloadManager.Core.Ipc;

/// <summary>
/// Local named-pipe server used by the native host. The pipe is restricted to the current user
/// (PipeOptions.CurrentUserOnly) - there is no TCP/HTTP listener anywhere.
/// </summary>
public sealed class IpcPipeServer : IAsyncDisposable
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);

    private readonly IpcCommandHandler _handler;
    private readonly string _pipeName;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;

    public IpcPipeServer(IpcCommandHandler handler, string pipeName = IpcProtocol.PipeName, ILogger? logger = null)
    {
        _handler = handler;
        _pipeName = pipeName;
        _log = logger ?? NullLogger.Instance;
    }

    public void Start() => _acceptLoop ??= Task.Run(() => AcceptLoopAsync(_cts.Token));

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogError(ex, "Could not create IPC pipe; browser integration is unavailable.");
                return;
            }

            try { await server.WaitForConnectionAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { await server.DisposeAsync(); return; }
            catch (IOException) { await server.DisposeAsync(); continue; }

            _ = Task.Run(() => ServeAsync(server, ct), ct);
        }
    }

    private async Task ServeAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        await using (server)
        {
            try
            {
                while (!ct.IsCancellationRequested && server.IsConnected)
                {
                    using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    idle.CancelAfter(IdleTimeout);

                    byte[]? frame;
                    try { frame = await IpcFraming.ReadFrameAsync(server, IpcProtocol.MaxMessageBytes, idle.Token).ConfigureAwait(false); }
                    catch (InvalidDataException ex)
                    {
                        var bad = IpcResponse.Fail(null, "message_too_large", ex.Message).ToBytes();
                        await IpcFraming.WriteFrameAsync(server, bad, ct).ConfigureAwait(false);
                        return; // cannot resynchronise after a bad length
                    }
                    if (frame is null) return;

                    var reply = await _handler.HandleAsync(frame, ct).ConfigureAwait(false);
                    await IpcFraming.WriteFrameAsync(server, reply, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or EndOfStreamException)
            {
                // Client went away or idled out; nothing to report.
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "IPC connection failed");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
        _cts.Dispose();
    }
}
