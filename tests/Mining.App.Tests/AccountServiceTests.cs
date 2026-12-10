using System.Net;
using System.Net.Http;
using Mining.App.Services;
using Mining.Core.Account;

namespace Mining.App.Tests;

public sealed class AccountServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "account-svc-" + Guid.NewGuid().ToString("N"));
    private readonly CloudRestore.Files _files;
    private readonly FakeApi _api = new();
    private readonly List<string> _opened = [];
    private DiscordLoopback.Result _browserAnswer = new(DiscordLoopback.Outcome.Code, "the-code");
    private DateTime _now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private static readonly DiscordProfile Pilot = new("80351110224678912", "pilot", "Pilot One", "abc");

    public AccountServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _files = new CloudRestore.Files(Path.Combine(_dir, "restore-pending.json"), Path.Combine(_dir, "refinery-ledger.json"),
            Path.Combine(_dir, "stats.json"), Path.Combine(_dir, "career.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class PlainProtector : IProtector
    {
        public byte[] Protect(byte[] data) => data.Reverse().ToArray();
        public byte[] Unprotect(byte[] data) => data.Reverse().ToArray();
    }

    private sealed class FakeApi : IAccountApi
    {
        public LinkResult Link = new(ApiResult.Ok, "tok-1", Pilot);
        public ApiReply<string> Save = new(ApiResult.NotFound);
        public ApiResult PutResult = ApiResult.Ok;
        public ApiResult DeleteResult = ApiResult.Ok;
        public List<string> Puts { get; } = [];
        public List<string> Calls { get; } = [];
        public string? LinkedInstall;

        public Task<LinkResult> LinkAsync(string code, string verifier, string redirectUri, string? installId, CancellationToken cancel)
        {
            Calls.Add($"link {code} {redirectUri}");
            LinkedInstall = installId;
            return Task.FromResult(Link);
        }

        public Task<ApiReply<AccountInfo>> GetAsync(string token, CancellationToken cancel) => Task.FromResult(new ApiReply<AccountInfo>(ApiResult.Ok, new AccountInfo(Pilot, null, null)));

        public Task<ApiResult> PutSaveAsync(string token, string json, CancellationToken cancel)
        {
            Calls.Add("put " + token);
            Puts.Add(json);
            return Task.FromResult(PutResult);
        }

        public Task<ApiReply<string>> GetSaveAsync(string token, CancellationToken cancel)
        {
            Calls.Add("get-save " + token);
            return Task.FromResult(Save);
        }

        public Task<ApiResult> SignOutAsync(string token, CancellationToken cancel)
        {
            Calls.Add("signout " + token);
            return Task.FromResult(ApiResult.Ok);
        }

        public Task<ApiResult> DeleteAsync(string token, CancellationToken cancel)
        {
            Calls.Add("delete " + token);
            return Task.FromResult(DeleteResult);
        }
    }

    private sealed class Pictures : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([0x89, 0x50, 0x4e, 0x47]) });
        }
    }

    private readonly Pictures _pictures = new();

    private AccountService Make(string clientId = "123456") => new(
        new AccountStore(Path.Combine(_dir, "account.json"), new PlainProtector()), _api, _files, _dir,
        new HttpClient(_pictures), clientId, url => _opened.Add(url), () => "0123456789abcdef0123456789abcdef", () => _now,
        (port, timeout, state, ct) => Task.FromResult(_browserAnswer));

    [Fact]
    public void With_no_client_id_sign_in_is_not_offered()
    {
        var svc = Make(clientId: "");
        Assert.False(svc.Available);
        Assert.False(svc.SignedIn);
    }

    [Fact]
    public async Task With_no_client_id_sign_in_does_nothing()
    {
        var svc = Make(clientId: "");
        Assert.Equal(AccountService.SignIn.NotSetUp, await svc.SignInAsync(CancellationToken.None));
        Assert.Empty(_opened);
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task Signing_in_opens_discord_links_the_code_and_keeps_the_profile()
    {
        var svc = Make();

        Assert.Equal(AccountService.SignIn.Done, await svc.SignInAsync(CancellationToken.None));

        Assert.Single(_opened);
        Assert.StartsWith("https://discord.com/oauth2/authorize", _opened[0]);
        Assert.Contains("client_id=123456", _opened[0]);
        Assert.Contains($"link the-code {DiscordSettings.RedirectUri}", _api.Calls);
        Assert.Equal("0123456789abcdef0123456789abcdef", _api.LinkedInstall);
        Assert.True(svc.SignedIn);
        Assert.Equal("Pilot One", svc.Profile!.DisplayName);
        Assert.True(Make().SignedIn, "the sign-in is kept for the next start");
        Assert.DoesNotContain("tok-1", File.ReadAllText(Path.Combine(_dir, "account.json")));
    }

    [Fact]
    public async Task Signing_in_fetches_the_picture_once()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);

        Assert.NotNull(svc.AvatarPath);
        Assert.True(File.Exists(svc.AvatarPath));
        Assert.Equal(1, _pictures.Calls);

        var again = Make();
        await again.LoadAvatarAsync(CancellationToken.None);
        Assert.Equal(svc.AvatarPath, again.AvatarPath);
        Assert.Equal(1, _pictures.Calls);
    }

    [Fact]
    public async Task Saying_no_in_discord_leaves_you_signed_out()
    {
        _browserAnswer = new(DiscordLoopback.Outcome.Denied, null);
        var svc = Make();

        Assert.Equal(AccountService.SignIn.Denied, await svc.SignInAsync(CancellationToken.None));
        Assert.False(svc.SignedIn);
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task A_refused_link_leaves_you_signed_out()
    {
        _api.Link = new LinkResult(ApiResult.Unauthorized);
        var svc = Make();

        Assert.Equal(AccountService.SignIn.Failed, await svc.SignInAsync(CancellationToken.None));
        Assert.False(svc.SignedIn);
    }

    [Fact]
    public async Task With_no_online_save_signing_in_uploads_this_pcs_career()
    {
        File.WriteAllText(_files.Ledger, """[{"id":"local-1:a"}]""");
        var svc = Make();

        await svc.SignInAsync(CancellationToken.None);

        Assert.Single(_api.Puts);
        Assert.Contains("local-1:a", _api.Puts[0]);
        Assert.False(svc.RestoreWaiting);
    }

    [Fact]
    public async Task With_an_online_save_signing_in_stages_it_for_the_next_start_and_uploads_nothing_yet()
    {
        _api.Save = new ApiReply<string>(ApiResult.Ok, CloudSave.Build("""[{"id":"cloud-1:a"}]""", null, null, "2026-12-01"));
        var svc = Make();

        await svc.SignInAsync(CancellationToken.None);

        Assert.True(svc.RestoreWaiting);
        Assert.Empty(_api.Puts);
        Assert.Equal(AccountService.Upload.WaitingForRestart, await svc.SaveNowAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Saving_joins_what_is_online_so_another_pcs_orders_stay()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.Puts.Clear();
        File.WriteAllText(_files.Ledger, """[{"id":"local-1:a"}]""");
        _api.Save = new ApiReply<string>(ApiResult.Ok, CloudSave.Build("""[{"id":"other-pc:a"}]""", null, null, "2026-12-01"));

        Assert.Equal(AccountService.Upload.Sent, await svc.SaveNowAsync(CancellationToken.None));

        Assert.Contains("local-1:a", _api.Puts.Single());
        Assert.Contains("other-pc:a", _api.Puts.Single());
    }

    [Fact]
    public async Task When_the_online_save_cannot_be_read_nothing_is_sent_over_it()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.Puts.Clear();
        _api.Save = new ApiReply<string>(ApiResult.Retry);
        File.WriteAllText(_files.Ledger, """[{"id":"changed:a"}]""");

        Assert.Equal(AccountService.Upload.Failed, await svc.SaveNowAsync(CancellationToken.None));
        Assert.Empty(_api.Puts);
    }

    [Fact]
    public async Task The_hourly_save_sends_only_when_something_changed_and_an_hour_has_passed()
    {
        File.WriteAllText(_files.Ledger, "[]");
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.Puts.Clear();

        _now = _now.AddMinutes(70);
        await svc.SaveIfDueAsync(CancellationToken.None);
        Assert.Empty(_api.Puts);

        File.WriteAllText(_files.Ledger, """[{"id":"new:a"}]""");
        _now = _now.AddMinutes(10);
        await svc.SaveIfDueAsync(CancellationToken.None);
        Assert.Single(_api.Puts);

        File.WriteAllText(_files.Ledger, """[{"id":"newer:a"}]""");
        _now = _now.AddMinutes(10);
        await svc.SaveIfDueAsync(CancellationToken.None);
        Assert.Single(_api.Puts);
    }

    [Fact]
    public async Task A_token_the_server_no_longer_knows_signs_you_out_here()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.Save = new ApiReply<string>(ApiResult.Unauthorized);
        File.WriteAllText(_files.Ledger, """[{"id":"changed:a"}]""");

        await svc.SaveNowAsync(CancellationToken.None);

        Assert.False(svc.SignedIn);
        Assert.False(File.Exists(Path.Combine(_dir, "account.json")));
    }

    [Fact]
    public async Task Signing_out_revokes_the_token_and_forgets_it_but_keeps_local_data()
    {
        File.WriteAllText(_files.Ledger, "[]");
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);

        await svc.SignOutAsync(CancellationToken.None);

        Assert.Contains("signout tok-1", _api.Calls);
        Assert.False(svc.SignedIn);
        Assert.False(File.Exists(Path.Combine(_dir, "account.json")));
        Assert.True(File.Exists(_files.Ledger));
    }

    [Fact]
    public async Task Unlinking_deletes_online_and_signs_out()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);

        Assert.True(await svc.UnlinkAsync(CancellationToken.None));

        Assert.Contains("delete tok-1", _api.Calls);
        Assert.False(svc.SignedIn);
        Assert.Null(svc.AvatarPath);
    }

    [Fact]
    public async Task An_unlink_the_server_could_not_do_keeps_you_signed_in()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.DeleteResult = ApiResult.Retry;

        Assert.False(await svc.UnlinkAsync(CancellationToken.None));
        Assert.True(svc.SignedIn);
    }

    [Fact]
    public async Task Signed_out_saving_does_nothing()
    {
        Assert.Equal(AccountService.Upload.SignedOut, await Make().SaveNowAsync(CancellationToken.None));
        Assert.Empty(_api.Calls);
    }

    [Fact]
    public async Task An_online_save_this_build_cannot_read_is_never_sent_over()
    {
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        _api.Puts.Clear();
        _api.Save = new ApiReply<string>(ApiResult.Ok, """{"version":2,"day":"2026-12-10","ledger":[]}""");
        File.WriteAllText(_files.Ledger, """[{"id":"changed:a"}]""");

        Assert.Equal(AccountService.Upload.Failed, await svc.SaveNowAsync(CancellationToken.None));
        Assert.Empty(_api.Puts);
    }

    [Fact]
    public async Task If_the_online_check_at_sign_in_failed_it_is_tried_again_before_the_first_upload()
    {
        _api.Save = new ApiReply<string>(ApiResult.Retry);
        var svc = Make();
        await svc.SignInAsync(CancellationToken.None);
        Assert.Empty(_api.Puts);
        Assert.False(svc.RestoreWaiting);

        _api.Save = new ApiReply<string>(ApiResult.Ok, CloudSave.Build("""[{"id":"cloud-1:a"}]""", null, null, "2026-12-01"));
        File.WriteAllText(_files.Ledger, """[{"id":"local-1:a"}]""");
        var after = Make();

        Assert.Equal(AccountService.Upload.WaitingForRestart, await after.SaveNowAsync(CancellationToken.None));
        Assert.True(after.RestoreWaiting);
        Assert.Empty(_api.Puts);
    }

    [Fact]
    public async Task Once_a_restore_was_staged_and_applied_the_next_start_uploads()
    {
        _api.Save = new ApiReply<string>(ApiResult.Ok, CloudSave.Build("""[{"id":"cloud-1:a"}]""", null, null, "2026-12-01"));
        await Make().SignInAsync(CancellationToken.None);
        Assert.Equal(CloudRestore.Outcome.Applied, CloudRestore.ApplyPending(_files));

        var next = Make();
        Assert.Equal(AccountService.Upload.Sent, await next.SaveNowAsync(CancellationToken.None));
        Assert.Contains("cloud-1:a", _api.Puts.Single());
    }

    private readonly List<string> _events = [];

    private AccountService MakeCounting(string clientId = "123456")
    {
        var svc = Make(clientId);
        svc.Event = _events.Add;
        return svc;
    }

    [Fact]
    public async Task Link_events_are_reported_by_name_for_the_stats_counters()
    {
        File.WriteAllText(_files.Ledger, "[]");
        var svc = MakeCounting();

        await svc.SignInAsync(CancellationToken.None);
        Assert.Contains("signIn", _events);
        Assert.Contains("saveOk", _events);

        File.WriteAllText(_files.Ledger, """[{"id":"x:a"}]""");
        _api.PutResult = ApiResult.Retry;
        await svc.SaveNowAsync(CancellationToken.None);
        Assert.Contains("saveFailed", _events);

        _api.PutResult = ApiResult.TooLarge;
        File.WriteAllText(_files.Ledger, """[{"id":"y:a"}]""");
        await svc.SaveNowAsync(CancellationToken.None);
        Assert.Contains("saveTooLarge", _events);

        await svc.UnlinkAsync(CancellationToken.None);
        Assert.Contains("unlinked", _events);
    }

    [Fact]
    public async Task A_refused_sign_in_and_a_denied_one_are_counted_too()
    {
        _api.Link = new LinkResult(ApiResult.Unauthorized);
        var svc = MakeCounting();
        await svc.SignInAsync(CancellationToken.None);
        Assert.Contains("signInFailed", _events);

        _events.Clear();
        _browserAnswer = new(DiscordLoopback.Outcome.Denied, null);
        await svc.SignInAsync(CancellationToken.None);
        Assert.Contains("signInCancelled", _events);
    }

    [Fact]
    public async Task No_event_carries_anything_but_a_plain_name()
    {
        var svc = MakeCounting();
        await svc.SignInAsync(CancellationToken.None);

        Assert.All(_events, e => Assert.Matches("^[A-Za-z]{3,30}$", e));
    }
}
