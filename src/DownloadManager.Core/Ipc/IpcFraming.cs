using System.Buffers.Binary;

namespace DownloadManager.Core.Ipc;

/// <summary>
/// Length-prefixed frames: 4-byte little-endian length, then that many UTF-8 JSON bytes.
/// This is exactly the browser's Native Messaging framing, reused for the host-to-app pipe.
/// </summary>
public static class IpcFraming
{
    /// <summary>Returns null on a clean end-of-stream before a new frame. Throws InvalidDataException for bad lengths.</summary>
    public static async Task<byte[]?> ReadFrameAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var header = new byte[4];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false)) return null;

        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (length == 0) throw new InvalidDataException("Empty message.");
        if (length > (uint)maxBytes) throw new InvalidDataException($"Message of {length} bytes exceeds the {maxBytes}-byte limit.");

        var body = new byte[length];
        if (!await ReadExactAsync(stream, body, ct).ConfigureAwait(false))
            throw new EndOfStreamException("Stream ended in the middle of a message.");
        return body;
    }

    public static async Task WriteFrameAsync(Stream stream, byte[] payload, CancellationToken ct)
    {
        var buffer = new byte[4 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, (uint)payload.Length);
        payload.CopyTo(buffer, 4);
        await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>False only when the stream ended before the first byte; EOF mid-buffer throws.</summary>
    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false);
            if (read == 0)
            {
                if (total == 0) return false;
                throw new EndOfStreamException("Stream ended in the middle of a message.");
            }
            total += read;
        }
        return true;
    }
}
