using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace Mining.Core.Account;

/// <summary>
/// The messages Discord's desktop app takes on its local pipe: an opcode (4 bytes), the length of the JSON (4 bytes), then the
/// JSON itself, all little-endian. Opcodes: 0 hello, 1 a command or its reply, 2 close, 3 ping, 4 pong.
/// </summary>
public static class PresenceFrames
{
    public const int Hello = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4;

    /// <summary>The longest message read; anything claiming more is not Discord talking.</summary>
    public const int MaxPayload = 64 * 1024;

    public static byte[] Encode(int opcode, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, opcode);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame.AsSpan(8));
        return frame;
    }

    /// <summary>Reads one message from the front of <paramref name="data"/>. False when it is not all there yet or the length is absurd.</summary>
    public static bool TryDecode(ReadOnlySpan<byte> data, out int opcode, out string json, out int used)
    {
        (opcode, json, used) = (0, "", 0);
        if (data.Length < 8) return false;
        var length = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        if (length < 0 || length > MaxPayload || data.Length < 8 + length) return false;
        opcode = BinaryPrimitives.ReadInt32LittleEndian(data);
        json = Encoding.UTF8.GetString(data.Slice(8, length));
        used = 8 + length;
        return true;
    }

    public static string HelloJson(string clientId) => new JsonObject { ["v"] = 1, ["client_id"] = clientId }.ToJsonString();

    /// <summary>The command that sets the profile card, or clears it when <paramref name="activity"/> is null.</summary>
    public static string SetActivity(PresenceActivity? activity, int pid, string nonce)
    {
        var args = new JsonObject { ["pid"] = pid };
        if (activity is not null)
        {
            var card = new JsonObject { ["details"] = activity.Details, ["state"] = activity.State };
            if (activity.StartUnix is { } start) card["timestamps"] = new JsonObject { ["start"] = start };
            args["activity"] = card;
        }
        return new JsonObject { ["cmd"] = "SET_ACTIVITY", ["args"] = args, ["nonce"] = nonce }.ToJsonString();
    }
}
