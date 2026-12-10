using System.Text;
using System.Text.Json.Nodes;
using Mining.Core.Account;

namespace Mining.Core.Tests;

public sealed class PresenceTests
{
    private static readonly DateTime T0 = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    // ---- the wire format --------------------------------------------------------------------------------------------

    [Fact]
    public void A_frame_is_an_opcode_a_length_and_the_json_all_little_endian()
    {
        var frame = PresenceFrames.Encode(1, """{"a":1}""");

        Assert.Equal(new byte[] { 1, 0, 0, 0, 7, 0, 0, 0 }, frame[..8]);
        Assert.Equal("""{"a":1}""", Encoding.UTF8.GetString(frame[8..]));
    }

    [Fact]
    public void A_frame_reads_back_as_it_was_written()
    {
        var frame = PresenceFrames.Encode(4, """{"nonce":"x"}""");

        Assert.True(PresenceFrames.TryDecode(frame, out var opcode, out var json, out var used));
        Assert.Equal(4, opcode);
        Assert.Equal("""{"nonce":"x"}""", json);
        Assert.Equal(frame.Length, used);
    }

    [Fact]
    public void A_half_frame_is_not_read()
    {
        var frame = PresenceFrames.Encode(1, "{}");

        Assert.False(PresenceFrames.TryDecode(frame[..5], out _, out _, out _));
        Assert.False(PresenceFrames.TryDecode(frame[..9], out _, out _, out _));
    }

    [Fact]
    public void An_absurd_length_is_refused_rather_than_waited_for()
    {
        var bad = new byte[] { 1, 0, 0, 0, 0xff, 0xff, 0xff, 0x7f };

        Assert.False(PresenceFrames.TryDecode(bad, out _, out _, out _));
    }

    // ---- what the profile says --------------------------------------------------------------------------------------

    [Fact]
    public void With_the_game_running_the_card_says_mining_the_system_the_rank_and_when_it_started()
    {
        var activity = PresenceText.For(new PresenceState(true, "Stanton", 7, "Journeyman", T0))!;

        Assert.Equal("Mining in Stanton", activity.Details);
        Assert.Equal("Rank 7: Journeyman", activity.State);
        Assert.Equal(new DateTimeOffset(T0).ToUnixTimeSeconds(), activity.StartUnix);
    }

    [Fact]
    public void With_no_system_known_the_card_just_says_mining()
    {
        Assert.Equal("Mining", PresenceText.For(new PresenceState(true, null, 1, "Trainee", T0))!.Details);
        Assert.Equal("Mining", PresenceText.For(new PresenceState(true, "  ", 1, "Trainee", T0))!.Details);
    }

    [Fact]
    public void With_the_game_closed_there_is_no_card()
    {
        Assert.Null(PresenceText.For(new PresenceState(false, "Stanton", 7, "Journeyman", T0)));
        Assert.Null(PresenceText.For(null));
    }

    [Fact]
    public void Long_text_is_cut_to_what_discord_takes()
    {
        var activity = PresenceText.For(new PresenceState(true, new string('x', 400), 7, new string('y', 400), T0))!;

        Assert.True(activity.Details.Length <= 128);
        Assert.True(activity.State.Length <= 128);
    }

    [Fact]
    public void The_command_carries_the_activity_the_process_id_and_a_nonce()
    {
        var activity = PresenceText.For(new PresenceState(true, "Pyro", 3, "Prospector", T0))!;

        var json = JsonNode.Parse(PresenceFrames.SetActivity(activity, 4242, "n-1"))!;

        Assert.Equal("SET_ACTIVITY", json["cmd"]!.GetValue<string>());
        Assert.Equal("n-1", json["nonce"]!.GetValue<string>());
        Assert.Equal(4242, json["args"]!["pid"]!.GetValue<int>());
        Assert.Equal("Mining in Pyro", json["args"]!["activity"]!["details"]!.GetValue<string>());
        Assert.Equal("Rank 3: Prospector", json["args"]!["activity"]!["state"]!.GetValue<string>());
        Assert.Equal(activity.StartUnix, json["args"]!["activity"]!["timestamps"]!["start"]!.GetValue<long>());
    }

    [Fact]
    public void Clearing_sends_the_command_with_no_activity()
    {
        var json = JsonNode.Parse(PresenceFrames.SetActivity(null, 4242, "n-2"))!;

        Assert.Equal("SET_ACTIVITY", json["cmd"]!.GetValue<string>());
        Assert.Null(json["args"]!["activity"]);
    }

    // ---- the service ------------------------------------------------------------------------------------------------

    private sealed class FakePipe : IPresencePipe
    {
        public bool Available = true;
        public bool FailWrites;
        public List<(int Opcode, JsonNode Json)> Sent { get; } = [];
        public Queue<(int Opcode, string Json)> Incoming { get; } = new();
        public bool Disposed;

        public Task<bool> ConnectAsync(CancellationToken ct) => Task.FromResult(Available);

        public Task WriteAsync(byte[] frame, CancellationToken ct)
        {
            if (FailWrites) throw new IOException("pipe closed");
            Assert.True(PresenceFrames.TryDecode(frame, out var opcode, out var json, out _));
            Sent.Add((opcode, JsonNode.Parse(json)!));
            if (opcode == 0) Incoming.Enqueue((1, """{"cmd":"DISPATCH","evt":"READY"}"""));
            else if (opcode == 1) Incoming.Enqueue((1, """{"cmd":"SET_ACTIVITY"}"""));
            return Task.CompletedTask;
        }

        public Task<(int Opcode, string Json)?> ReadAsync(TimeSpan timeout, CancellationToken ct) =>
            Task.FromResult<(int, string)?>(Incoming.Count > 0 ? Incoming.Dequeue() : null);

        public void Dispose() => Disposed = true;
    }

    private sealed class Rig
    {
        public readonly List<FakePipe> Pipes = [];
        public DateTime Now = T0;
        public FakePipe Pipe => Pipes[^1];
        public DiscordPresence Service;
        public Rig(string clientId = "123456789", Action<FakePipe>? setup = null) =>
            Service = new DiscordPresence(clientId, () => { var p = new FakePipe(); setup?.Invoke(p); Pipes.Add(p); return p; }, () => Now, 777);

        public static PresenceState Playing(string system = "Stanton", int rank = 7) => new(true, system, rank, "Journeyman", T0);
        public IEnumerable<JsonNode> Activities => Pipe.Sent.Where(s => s.Opcode == 1).Select(s => s.Json);
    }

    [Fact]
    public async Task The_first_update_says_hello_with_the_client_id_then_sets_the_card()
    {
        var rig = new Rig();

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.Equal(0, rig.Pipe.Sent[0].Opcode);
        Assert.Equal("123456789", rig.Pipe.Sent[0].Json["client_id"]!.GetValue<string>());
        Assert.Equal(1, rig.Pipe.Sent[0].Json["v"]!.GetValue<int>());
        Assert.Equal("Mining in Stanton", rig.Activities.Single()["args"]!["activity"]!["details"]!.GetValue<string>());
        Assert.Equal("Showing on your Discord profile.", rig.Service.Status);
    }

    [Fact]
    public async Task The_same_card_is_not_sent_twice()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        rig.Now = rig.Now.AddMinutes(5);

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.Single(rig.Activities);
    }

    [Fact]
    public async Task A_changed_card_waits_for_the_rate_limit_then_goes()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing("Stanton"), CancellationToken.None);

        rig.Now = rig.Now.AddSeconds(5);
        await rig.Service.UpdateAsync(true, Rig.Playing("Pyro"), CancellationToken.None);
        Assert.Single(rig.Activities);

        rig.Now = rig.Now.AddSeconds(20);
        await rig.Service.UpdateAsync(true, Rig.Playing("Pyro"), CancellationToken.None);
        Assert.Equal(2, rig.Activities.Count());
        Assert.Equal("Mining in Pyro", rig.Activities.Last()["args"]!["activity"]!["details"]!.GetValue<string>());
    }

    [Fact]
    public async Task When_the_game_closes_the_card_is_cleared()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        rig.Now = rig.Now.AddMinutes(1);

        await rig.Service.UpdateAsync(true, new PresenceState(false, null, 7, "Journeyman", null), CancellationToken.None);

        Assert.Null(rig.Activities.Last()["args"]!["activity"]);
    }

    [Fact]
    public async Task Switched_off_it_never_connects()
    {
        var rig = new Rig();

        await rig.Service.UpdateAsync(false, Rig.Playing(), CancellationToken.None);

        Assert.Empty(rig.Pipes);
        Assert.Equal("Off", rig.Service.Status);
    }

    [Fact]
    public async Task Switched_off_after_showing_it_clears_the_card_and_lets_go_of_discord()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        rig.Now = rig.Now.AddMinutes(1);

        await rig.Service.UpdateAsync(false, Rig.Playing(), CancellationToken.None);

        Assert.Null(rig.Activities.Last()["args"]!["activity"]);
        Assert.True(rig.Pipe.Disposed);
    }

    [Fact]
    public async Task With_no_client_id_in_this_build_it_never_connects_and_says_so()
    {
        var rig = new Rig(clientId: "");

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.Empty(rig.Pipes);
        Assert.Contains("isn't set up", rig.Service.Status);
    }

    [Fact]
    public async Task With_discord_not_running_it_says_so_and_tries_again_later_not_every_time()
    {
        var rig = new Rig(setup: p => p.Available = false);

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        Assert.Equal("Discord isn't running.", rig.Service.Status);
        Assert.Single(rig.Pipes);

        rig.Now = rig.Now.AddSeconds(10);
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        Assert.Single(rig.Pipes);

        rig.Now = rig.Now.AddSeconds(40);
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        Assert.Equal(2, rig.Pipes.Count);
    }

    [Fact]
    public async Task A_broken_pipe_drops_the_connection_and_the_card_is_set_again_on_a_new_one()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing("Stanton"), CancellationToken.None);
        rig.Pipe.FailWrites = true;
        rig.Now = rig.Now.AddMinutes(1);

        await rig.Service.UpdateAsync(true, Rig.Playing("Pyro"), CancellationToken.None);
        Assert.True(rig.Pipes[0].Disposed);

        rig.Now = rig.Now.AddMinutes(1);
        await rig.Service.UpdateAsync(true, Rig.Playing("Pyro"), CancellationToken.None);

        Assert.Equal(2, rig.Pipes.Count);
        Assert.Equal("Mining in Pyro", rig.Activities.Last()["args"]!["activity"]!["details"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_close_from_discord_drops_the_connection()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        rig.Pipe.Incoming.Enqueue((2, """{"code":4000,"message":"bye"}"""));
        rig.Now = rig.Now.AddMinutes(1);

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.True(rig.Pipes[0].Disposed);
    }

    [Fact]
    public async Task A_ping_from_discord_is_answered_with_the_same_payload()
    {
        var rig = new Rig();
        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);
        rig.Pipe.Incoming.Enqueue((3, """{"ping":1}"""));
        rig.Now = rig.Now.AddMinutes(1);

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.Contains(rig.Pipe.Sent, s => s.Opcode == 4 && s.Json["ping"]!.GetValue<int>() == 1);
    }

    [Fact]
    public async Task Discord_refusing_the_hello_means_it_is_not_showing()
    {
        var rig = new Rig(setup: p => p.Incoming.Enqueue((1, """{"evt":"ERROR","data":{"code":4000,"message":"Invalid Client ID"}}""")));

        await rig.Service.UpdateAsync(true, Rig.Playing(), CancellationToken.None);

        Assert.Empty(rig.Activities);
        Assert.Contains("didn't accept", rig.Service.Status);
    }

    // ---- the real pipe, against a stand-in Discord on a pipe name of its own ---------------------------------------------

    [Fact]
    public async Task The_real_pipe_talks_to_a_server_end_and_the_service_sets_a_card_over_it()
    {
        var prefix = "substrate-test-" + Guid.NewGuid().ToString("N")[..8] + "-";
        using var server = new System.IO.Pipes.NamedPipeServerStream(prefix + "0", System.IO.Pipes.PipeDirection.InOut, 1,
            System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous);
        var received = new List<(int Opcode, string Json)>();
        var standIn = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            var buffer = new byte[8192];
            var have = 0;
            while (received.Count < 2)
            {
                var n = await server.ReadAsync(buffer.AsMemory(have));
                if (n == 0) break;
                have += n;
                while (PresenceFrames.TryDecode(buffer.AsSpan(0, have), out var opcode, out var json, out var used))
                {
                    received.Add((opcode, json));
                    Buffer.BlockCopy(buffer, used, buffer, 0, have - used);
                    have -= used;
                    var answer = opcode == 0 ? """{"evt":"READY"}""" : """{"cmd":"SET_ACTIVITY"}""";
                    await server.WriteAsync(PresenceFrames.Encode(1, answer));
                    await server.FlushAsync();
                }
            }
        });

        var service = new DiscordPresence("55", () => new DiscordPipe(prefix), () => T0, 99);
        await service.UpdateAsync(true, new PresenceState(true, "Nyx", 2, "Rookie", T0), CancellationToken.None);
        await standIn.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("Showing on your Discord profile.", service.Status);
        Assert.Equal(0, received[0].Opcode);
        Assert.Contains("\"client_id\":\"55\"", received[0].Json);
        Assert.Contains("Mining in Nyx", received[1].Json);
    }

    [Fact]
    public async Task The_real_pipe_with_no_discord_there_is_just_not_connected()
    {
        using var pipe = new DiscordPipe("substrate-test-nothing-" + Guid.NewGuid().ToString("N")[..8] + "-");

        Assert.False(await pipe.ConnectAsync(CancellationToken.None));
    }
}
