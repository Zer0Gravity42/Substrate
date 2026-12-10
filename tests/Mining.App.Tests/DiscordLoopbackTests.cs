using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using Mining.App.Services;

namespace Mining.App.Tests;

public class DiscordLoopbackTests
{
    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static async Task<HttpResponseMessage> GetAsync(string url)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        return await http.GetAsync(url);
    }

    [Fact]
    public async Task The_code_and_state_come_back_and_the_browser_gets_a_close_this_tab_page()
    {
        var port = FreePort();
        var wait = DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(10), "state-1", CancellationToken.None);
        await Task.Delay(150);

        var reply = await GetAsync($"http://127.0.0.1:{port}/callback?code=abc123&state=state-1");
        var result = await wait;

        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Contains("close this tab", await reply.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(DiscordLoopback.Outcome.Code, result.Outcome);
        Assert.Equal("abc123", result.Code);
    }

    [Fact]
    public async Task A_wrong_state_is_refused_and_the_listener_keeps_waiting_for_the_right_one()
    {
        var port = FreePort();
        var wait = DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(10), "right", CancellationToken.None);
        await Task.Delay(150);

        var bad = await GetAsync($"http://127.0.0.1:{port}/callback?code=evil&state=wrong");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.False(wait.IsCompleted);

        await GetAsync($"http://127.0.0.1:{port}/callback?code=good&state=right");
        var result = await wait;
        Assert.Equal("good", result.Code);
    }

    [Fact]
    public async Task Other_paths_are_ignored()
    {
        var port = FreePort();
        var wait = DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(10), "s", CancellationToken.None);
        await Task.Delay(150);

        var other = await GetAsync($"http://127.0.0.1:{port}/favicon.ico");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.False(wait.IsCompleted);

        await GetAsync($"http://127.0.0.1:{port}/callback?code=c&state=s");
        Assert.Equal("c", (await wait).Code);
    }

    [Fact]
    public async Task Saying_no_in_discord_ends_the_wait_as_denied()
    {
        var port = FreePort();
        var wait = DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(10), "s", CancellationToken.None);
        await Task.Delay(150);

        await GetAsync($"http://127.0.0.1:{port}/callback?error=access_denied&state=s");
        var result = await wait;

        Assert.Equal(DiscordLoopback.Outcome.Denied, result.Outcome);
        Assert.Null(result.Code);
    }

    [Fact]
    public async Task No_answer_in_time_ends_the_wait_as_timed_out()
    {
        var result = await DiscordLoopback.WaitAsync(FreePort(), TimeSpan.FromMilliseconds(300), "s", CancellationToken.None);
        Assert.Equal(DiscordLoopback.Outcome.TimedOut, result.Outcome);
    }

    [Fact]
    public async Task Cancelling_ends_the_wait_and_frees_the_port()
    {
        var port = FreePort();
        using var cts = new CancellationTokenSource();
        var wait = DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(30), "s", cts.Token);
        await Task.Delay(150);
        cts.Cancel();

        Assert.Equal(DiscordLoopback.Outcome.Cancelled, (await wait).Outcome);

        var again = DiscordLoopback.WaitAsync(port, TimeSpan.FromMilliseconds(200), "s", CancellationToken.None);
        Assert.Equal(DiscordLoopback.Outcome.TimedOut, (await again).Outcome);
    }

    [Fact]
    public async Task A_port_already_in_use_is_reported_not_thrown()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            var port = ((IPEndPoint)holder.LocalEndpoint).Port;
            var result = await DiscordLoopback.WaitAsync(port, TimeSpan.FromSeconds(2), "s", CancellationToken.None);
            Assert.Equal(DiscordLoopback.Outcome.PortBusy, result.Outcome);
        }
        finally { holder.Stop(); }
    }
}
