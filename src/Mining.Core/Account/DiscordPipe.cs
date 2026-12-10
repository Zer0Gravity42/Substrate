using System.IO.Pipes;
using System.Runtime.Versioning;

namespace Mining.Core.Account;

/// <summary>Discord's local pipe (\\.\pipe\discord-ipc-0 to 9), the way its Rich Presence is reached. Windows only.</summary>
[SupportedOSPlatform("windows")]
public sealed class DiscordPipe : IPresencePipe
{
    private readonly string _namePrefix;
    private NamedPipeClientStream? _pipe;

    /// <param name="namePrefix">The pipe name without its number; Discord's own is the default. Tests use another so a running Discord is not touched.</param>
    public DiscordPipe(string namePrefix = "discord-ipc-") => _namePrefix = namePrefix;

    public async Task<bool> ConnectAsync(CancellationToken ct)
    {
        for (var i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", _namePrefix + i, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(250, ct).ConfigureAwait(false);
                _pipe = pipe;
                return true;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                pipe.Dispose();
            }
        }
        return false;
    }

    public async Task WriteAsync(byte[] frame, CancellationToken ct)
    {
        var pipe = _pipe ?? throw new IOException("not connected");
        await pipe.WriteAsync(frame, ct).ConfigureAwait(false);
        await pipe.FlushAsync(ct).ConfigureAwait(false);
    }

    public async Task<(int Opcode, string Json)?> ReadAsync(TimeSpan timeout, CancellationToken ct)
    {
        var pipe = _pipe ?? throw new IOException("not connected");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        var header = new byte[8];
        try
        {
            if (!await ReadExactAsync(pipe, header, limit.Token).ConfigureAwait(false)) return null;
            var length = BitConverter.ToInt32(header, 4);
            if (length < 0 || length > PresenceFrames.MaxPayload) throw new IOException("bad message from Discord");
            var all = new byte[8 + length];
            header.CopyTo(all, 0);
            // The rest of a message that has started is read to the end, even past the first deadline.
            using var rest = CancellationTokenSource.CreateLinkedTokenSource(ct);
            rest.CancelAfter(TimeSpan.FromSeconds(2));
            if (length > 0 && !await ReadExactAsync(pipe, all.AsMemory(8), rest.Token).ConfigureAwait(false)) throw new IOException("Discord closed the pipe");
            return PresenceFrames.TryDecode(all, out var opcode, out var json, out _) ? (opcode, json) : throw new IOException("bad message from Discord");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    // True when the buffer was filled; false when the deadline passed before the first byte came.
    private static async Task<bool> ReadExactAsync(Stream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var got = 0;
        while (got < buffer.Length)
        {
            int n;
            try { n = await stream.ReadAsync(buffer[got..], ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (got == 0) { return false; }
            if (n == 0) throw new IOException("Discord closed the pipe");
            got += n;
        }
        return true;
    }

    public void Dispose()
    {
        _pipe?.Dispose();
        _pipe = null;
    }
}
