using System.Net;
using System.Text;

namespace Mining.App.Services;

/// <summary>
/// The one-shot listener Discord's sign-in page sends the player back to (<c>http://127.0.0.1:port/callback</c>). It waits for one
/// request that carries the right state, answers it with a short "close this tab" page, and stops. A request with the wrong state
/// or another path is turned away and the wait goes on. It only listens on the loopback address.
/// </summary>
public static class DiscordLoopback
{
    public enum Outcome { Code, Denied, TimedOut, Cancelled, PortBusy }

    public readonly record struct Result(Outcome Outcome, string? Code);

    private const string Done = "<!doctype html><meta charset=\"utf-8\"><title>Substrate</title><body style=\"font-family:Segoe UI,sans-serif;background:#16181d;color:#e8e8e8;display:grid;place-items:center;height:100vh;margin:0\"><p>You can close this tab and go back to Substrate.</p></body>";
    private const string Refused = "<!doctype html><meta charset=\"utf-8\"><title>Substrate</title><body style=\"font-family:Segoe UI,sans-serif\"><p>That sign-in did not match the one Substrate started. Try again from the app.</p></body>";

    /// <summary>Waits for Discord to send the player back. Never throws: a busy port, a timeout and a cancel are all outcomes.</summary>
    public static async Task<Result> WaitAsync(int port, TimeSpan timeout, string expectedState, CancellationToken ct)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        try { listener.Start(); }
        catch (HttpListenerException) { return new Result(Outcome.PortBusy, null); }

        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        using var stop = linked.Token.Register(() => { try { listener.Close(); } catch (ObjectDisposedException) { } });
        try
        {
            while (true)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync().ConfigureAwait(false); }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    return new Result(ct.IsCancellationRequested ? Outcome.Cancelled : Outcome.TimedOut, null);
                }

                var request = context.Request;
                if (!string.Equals(request.Url?.AbsolutePath, "/callback", StringComparison.Ordinal))
                {
                    Reply(context, 404, "Not found");
                    continue;
                }

                var query = request.QueryString;
                if (!string.Equals(query["state"], expectedState, StringComparison.Ordinal))
                {
                    Reply(context, 400, Refused);
                    continue;
                }

                if (!string.IsNullOrEmpty(query["error"]))
                {
                    Reply(context, 200, Done);
                    return new Result(Outcome.Denied, null);
                }

                if (string.IsNullOrEmpty(query["code"]))
                {
                    Reply(context, 400, Refused);
                    continue;
                }

                Reply(context, 200, Done);
                return new Result(Outcome.Code, query["code"]);
            }
        }
        finally
        {
            try { listener.Close(); } catch (ObjectDisposedException) { }
        }
    }

    private static void Reply(HttpListenerContext context, int status, string body)
    {
        try
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Response.StatusCode = status;
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            context.Response.OutputStream.Write(bytes, 0, bytes.Length);
            context.Response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { }
    }
}
