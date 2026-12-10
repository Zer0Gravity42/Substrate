using System.Text.Json.Nodes;

namespace Mining.Core.Account;

/// <summary>One connection to the Discord app on this PC (its local pipe). The real one is <see cref="DiscordPipe"/>; tests supply their own.</summary>
public interface IPresencePipe : IDisposable
{
    /// <summary>False when no Discord app is running to talk to.</summary>
    Task<bool> ConnectAsync(CancellationToken ct);

    /// <summary>Throws an <see cref="IOException"/> when the pipe has closed.</summary>
    Task WriteAsync(byte[] frame, CancellationToken ct);

    /// <summary>The next message, or null when none comes within the time. Throws an <see cref="IOException"/> when the pipe has closed.</summary>
    Task<(int Opcode, string Json)?> ReadAsync(TimeSpan timeout, CancellationToken ct);
}

/// <summary>
/// Shows what the player is doing on their Discord profile (Rich Presence), through the Discord app on this PC. It sends nothing
/// to any server of ours and needs no sign-in, only the Discord application's ID. Off unless switched on. It connects only while
/// there is something to show, sends a card only when it changed (and at most every <see cref="MinGap"/>), clears it when the game
/// closes or the switch goes off, and tries again later when Discord is closed or the pipe breaks. It never throws.
/// </summary>
public sealed class DiscordPresence(string clientId, Func<IPresencePipe> pipeFactory, Func<DateTime> clock, int processId)
{
    public static readonly TimeSpan MinGap = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan RetryGap = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Reply = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(30);

    private readonly string _clientId = clientId ?? "";
    private IPresencePipe? _pipe;
    private string? _lastKey;
    private DateTime _lastSent = DateTime.MinValue;
    private DateTime _retryAt = DateTime.MinValue;
    private int _nonce;

    /// <summary>A short line for the Settings card.</summary>
    public string Status { get; private set; } = "Off";

    public bool Available => _clientId.Length > 0;

    /// <summary>Brings the card in line with <paramref name="state"/>. Call it about once a minute.</summary>
    public async Task UpdateAsync(bool enabled, PresenceState? state, CancellationToken ct)
    {
        var now = clock();
        try
        {
            if (!enabled) { await ShutAsync(ct).ConfigureAwait(false); Status = "Off"; return; }
            if (!Available) { Status = "Discord Rich Presence isn't set up in this build."; return; }

            if (_pipe is null)
            {
                if (now < _retryAt) return;
                if (!await ConnectAsync(now, ct).ConfigureAwait(false)) return;
            }

            if (!await DrainAsync(ct).ConfigureAwait(false)) { Drop(now, "Discord closed the connection. Trying again soon."); return; }

            var wanted = PresenceText.For(state);
            var key = wanted?.Key ?? "";
            if (key == (_lastKey ?? "")) { Status = _lastKey is null ? "Connected. Nothing to show while the game is closed." : Status; return; }
            if (_lastSent != DateTime.MinValue && now - _lastSent < MinGap) return;

            await SendAsync(wanted, ct).ConfigureAwait(false);
            _lastKey = wanted is null ? null : key;
            _lastSent = now;
            Status = wanted is null ? "Connected. Nothing to show while the game is closed." : "Showing on your Discord profile.";
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
        {
            Drop(now, "Lost touch with Discord. Trying again soon.");
        }
    }

    /// <summary>Clears the card and lets go (switch off, or the app closing).</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        try { await ShutAsync(ct).ConfigureAwait(false); }
        catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException) { Drop(clock(), "Off"); }
        Status = "Off";
    }

    private async Task<bool> ConnectAsync(DateTime now, CancellationToken ct)
    {
        var pipe = pipeFactory();
        try
        {
            if (!await pipe.ConnectAsync(ct).ConfigureAwait(false))
            {
                pipe.Dispose();
                _retryAt = now + RetryGap;
                Status = "Discord isn't running.";
                return false;
            }
            await pipe.WriteAsync(PresenceFrames.Encode(PresenceFrames.Hello, PresenceFrames.HelloJson(_clientId)), ct).ConfigureAwait(false);
            var answer = await pipe.ReadAsync(Reply, ct).ConfigureAwait(false);
            if (answer is not { } a || a.Opcode == PresenceFrames.Close || IsError(a.Json))
            {
                pipe.Dispose();
                _retryAt = now + TimeSpan.FromMinutes(5);
                Status = "Discord didn't accept this build's application ID.";
                return false;
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException or InvalidOperationException)
        {
            pipe.Dispose();
            _retryAt = now + RetryGap;
            Status = "Discord isn't running.";
            return false;
        }
        _pipe = pipe;
        _lastKey = null;
        _lastSent = DateTime.MinValue;
        return true;
    }

    // Answers pings and notices a close. False when Discord closed the connection.
    private async Task<bool> DrainAsync(CancellationToken ct)
    {
        for (var i = 0; i < 8; i++)
        {
            var message = await _pipe!.ReadAsync(Poll, ct).ConfigureAwait(false);
            if (message is not { } m) return true;
            if (m.Opcode == PresenceFrames.Close) return false;
            if (m.Opcode == PresenceFrames.Ping)
                await _pipe.WriteAsync(PresenceFrames.Encode(PresenceFrames.Pong, m.Json), ct).ConfigureAwait(false);
        }
        return true;
    }

    private async Task SendAsync(PresenceActivity? card, CancellationToken ct)
    {
        var nonce = (++_nonce).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await _pipe!.WriteAsync(PresenceFrames.Encode(PresenceFrames.Frame, PresenceFrames.SetActivity(card, processId, nonce)), ct).ConfigureAwait(false);
        // Discord answers each command; reading it keeps the pipe from filling up.
        var reply = await _pipe.ReadAsync(Reply, ct).ConfigureAwait(false);
        if (reply is { Opcode: PresenceFrames.Close }) throw new IOException("Discord closed the connection");
    }

    private async Task ShutAsync(CancellationToken ct)
    {
        if (_pipe is null) return;
        if (_lastKey is not null) await SendAsync(null, ct).ConfigureAwait(false);
        Drop(clock(), "Off");
    }

    private void Drop(DateTime now, string status)
    {
        _pipe?.Dispose();
        _pipe = null;
        _lastKey = null;
        _lastSent = DateTime.MinValue;
        _retryAt = now + RetryGap;
        Status = status;
    }

    private static bool IsError(string json)
    {
        try { return JsonNode.Parse(json) is JsonObject o && string.Equals(o["evt"]?.GetValue<string>(), "ERROR", StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { return true; }
    }
}
