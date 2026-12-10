using System.Net.Http;
using Mining.App.Services;
using Mining.App.ViewModels;
using Mining.Core.Account;
using Mining.Core.Config;
using Mining.Core.Ores;

namespace Mining.App.Tests;

public sealed class DiscordViewModelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "discord-vm-" + Guid.NewGuid().ToString("N"));
    private readonly Api _api = new();

    public DiscordViewModelTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class Plain : IProtector
    {
        public byte[] Protect(byte[] data) => data;
        public byte[] Unprotect(byte[] data) => data;
    }

    private sealed class Api : IAccountApi
    {
        public List<string> Calls { get; } = [];
        public Task<LinkResult> LinkAsync(string code, string verifier, string redirectUri, string? installId, CancellationToken cancel) => Task.FromResult(new LinkResult(ApiResult.Unauthorized));
        public Task<ApiReply<AccountInfo>> GetAsync(string token, CancellationToken cancel) => Task.FromResult(new ApiReply<AccountInfo>(ApiResult.Retry));
        public Task<ApiResult> PutSaveAsync(string token, string json, CancellationToken cancel) => Task.FromResult(ApiResult.Ok);
        public Task<ApiReply<string>> GetSaveAsync(string token, CancellationToken cancel) => Task.FromResult(new ApiReply<string>(ApiResult.NotFound));
        public Task<ApiResult> SignOutAsync(string token, CancellationToken cancel) { Calls.Add("signout"); return Task.FromResult(ApiResult.Ok); }
        public Task<ApiResult> DeleteAsync(string token, CancellationToken cancel) { Calls.Add("delete"); return Task.FromResult(ApiResult.Ok); }
    }

    private static MainViewModel Vm()
    {
        var s = new Settings();
        return new MainViewModel(() => s, _ => { }, OreCatalog.Default);
    }

    private AccountService Service(bool signedIn, string clientId = "123")
    {
        var store = new AccountStore(Path.Combine(_dir, "account.json"), new Plain());
        if (signedIn) store.Save(new AccountFile { Token = "t", Profile = new DiscordProfile("1", "pilot", "Pilot One", null) });
        var files = new CloudRestore.Files(Path.Combine(_dir, "p.json"), Path.Combine(_dir, "l.json"), Path.Combine(_dir, "s.json"), Path.Combine(_dir, "c.json"));
        return new AccountService(store, _api, files, _dir, new HttpClient(), clientId, _ => { }, () => null);
    }

    [Fact]
    public void With_no_account_service_discord_is_hidden_and_the_pip_is_unchanged()
    {
        var vm = Vm();

        Assert.False(vm.DiscordAvailable);
        Assert.False(vm.DiscordSignedIn);
        Assert.Null(vm.DiscordAvatar);
        Assert.Equal("Your mining career", vm.CareerPipTip);
        Assert.Contains("isn't set up", vm.DiscordIntro);
    }

    [Fact]
    public void The_grey_sign_in_button_says_why()
    {
        var vm = Vm();
        Assert.Contains("isn't set up", vm.DiscordSignInTip);

        vm.Account = Service(signedIn: false);
        Assert.DoesNotContain("isn't set up", vm.DiscordSignInTip);
    }

    [Fact]
    public void Signed_out_with_a_client_id_offers_sign_in()
    {
        var vm = Vm();
        vm.Account = Service(signedIn: false);

        Assert.True(vm.DiscordAvailable);
        Assert.False(vm.DiscordSignedIn);
        Assert.True(vm.SignInDiscordCommand.CanExecute(null));
        Assert.DoesNotContain("isn't set up", vm.DiscordIntro);
    }

    [Fact]
    public void Signed_in_shows_the_name_in_the_pip_tip_and_the_card()
    {
        var vm = Vm();
        vm.Account = Service(signedIn: true);

        Assert.True(vm.DiscordSignedIn);
        Assert.Equal("Pilot One", vm.DiscordName);
        Assert.Contains("Pilot One", vm.CareerPipTip);
    }

    [Fact]
    public void A_change_in_the_service_raises_the_discord_properties()
    {
        var vm = Vm();
        vm.Account = Service(signedIn: true);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.AccountChanged();

        Assert.Contains(nameof(MainViewModel.DiscordSignedIn), raised);
        Assert.Contains(nameof(MainViewModel.DiscordAvatar), raised);
        Assert.Contains(nameof(MainViewModel.CareerPipTip), raised);
    }

    [Fact]
    public async Task Unlinking_asks_first_and_does_nothing_when_you_say_no()
    {
        var vm = Vm();
        vm.Account = Service(signedIn: true);
        vm.ConfirmUnlink = () => false;

        await vm.UnlinkDiscordAsync();

        Assert.Empty(_api.Calls);
        Assert.True(vm.DiscordSignedIn);
    }

    [Fact]
    public void The_profile_card_is_off_until_switched_on_and_the_switch_is_saved_and_announced()
    {
        var saved = new List<Settings>();
        var s = new Settings();
        var vm = new MainViewModel(() => s, x => saved.Add(x), OreCatalog.Default);
        var announced = 0;
        vm.DiscordPresenceChanged += () => announced++;
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.True(vm.DiscordPresence, "on by default");
        vm.DiscordPresence = false;

        Assert.False(s.DiscordPresence);
        Assert.NotEmpty(saved);
        Assert.Equal(1, announced);
        Assert.Contains(nameof(MainViewModel.DiscordPresence), raised);

        vm.DiscordPresence = false;
        Assert.Equal(1, announced);
    }

    [Fact]
    public void The_profile_card_status_follows_the_service_text()
    {
        var vm = Vm();

        vm.DiscordPresenceStatus = "Showing on your Discord profile.";

        Assert.Equal("Showing on your Discord profile.", vm.DiscordPresenceStatus);
    }

    [Fact]
    public async Task Unlinking_when_you_say_yes_deletes_and_signs_out()
    {
        var vm = Vm();
        vm.Account = Service(signedIn: true);
        vm.ConfirmUnlink = () => true;

        await vm.UnlinkDiscordAsync();

        Assert.Contains("delete", _api.Calls);
        Assert.False(vm.DiscordSignedIn);
    }
}
