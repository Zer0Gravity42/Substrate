using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Mining.Core.Account;

namespace Mining.App.Services;

/// <summary>
/// The optional Discord link. Signed out, it does nothing at all and the app tracks everything on this PC as before. Signed in,
/// it keeps a copy of the career files (refinery ledger, stats, career) online under the Discord account: after sign-in, at
/// most hourly when they changed, and on close. A save found online at sign-in is merged in at the next start (see
/// <see cref="CloudRestore"/>), and until then nothing is uploaded, so the online copy is never replaced by a smaller one.
/// Every upload joins this PC's files with what is online for the same reason.
/// </summary>
public sealed class AccountService
{
    public enum SignIn { Done, NotSetUp, Denied, TimedOut, PortBusy, Failed, Busy }

    public enum Upload { Sent, Unchanged, SignedOut, WaitingForRestart, TooLarge, Failed }

    /// <summary>Waits for the browser to come back (the real one is <see cref="DiscordLoopback.WaitAsync"/>).</summary>
    public delegate Task<DiscordLoopback.Result> LoopbackWait(int port, TimeSpan timeout, string state, CancellationToken ct);

    public static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan SaveInterval = TimeSpan.FromHours(1);

    private readonly AccountStore _store;
    private readonly IAccountApi _api;
    private readonly CloudRestore.Files _files;
    private readonly string _avatarFolder;
    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly Action<string> _openUrl;
    private readonly Func<string?> _installId;
    private readonly Func<DateTime> _clock;
    private readonly LoopbackWait _wait;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private AccountFile? _account;
    private string? _lastSentHash;
    private DateTime _lastSaveTry = DateTime.MinValue;
    private string _status = "";

    public AccountService(AccountStore store, IAccountApi api, CloudRestore.Files files, string avatarFolder, HttpClient http,
        string clientId, Action<string> openUrl, Func<string?> installId, Func<DateTime>? utcClock = null, LoopbackWait? wait = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _avatarFolder = avatarFolder ?? throw new ArgumentNullException(nameof(avatarFolder));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clientId = clientId ?? "";
        _openUrl = openUrl ?? throw new ArgumentNullException(nameof(openUrl));
        _installId = installId ?? (() => null);
        _clock = utcClock ?? (() => DateTime.UtcNow);
        _wait = wait ?? DiscordLoopback.WaitAsync;
        _account = _store.Load();
        AvatarPath = _account is null ? null : ExistingAvatar(_account.Profile);
    }

    /// <summary>This build has a Discord application id, so sign-in can be offered.</summary>
    public bool Available => _clientId.Length > 0;

    public bool SignedIn => _account is not null;

    public DiscordProfile? Profile => _account?.Profile;

    /// <summary>The profile picture on this PC, or null (not fetched yet, offline, or signed out).</summary>
    public string? AvatarPath { get; private set; }

    /// <summary>The UTC day the career was last saved online from this PC.</summary>
    public string? LastSaveDay => _account?.LastSaveDay;

    /// <summary>A save from online waits to be merged in at the next start.</summary>
    public bool RestoreWaiting => CloudRestore.IsPending(_files.Pending);

    /// <summary>Why the account file could not be used at start-up, or null.</summary>
    public string? LoadProblem => _store.LoadProblem;

    /// <summary>A short line for the Settings card.</summary>
    public string Status
    {
        get => _status;
        private set { _status = value; Changed?.Invoke(); }
    }

    /// <summary>Raised (any thread) when the sign-in, the picture or the status changes.</summary>
    public event Action? Changed;

    /// <summary>
    /// Told a short plain name for each thing that happens (signIn, signInFailed, signInCancelled, saveOk, saveFailed, saveTooLarge,
    /// signedOut, unlinked), so the anonymous stats can count how the link is doing. It never carries an account detail.
    /// </summary>
    public Action<string>? Event { get; set; }

    private void Tell(string name)
    {
        try { Event?.Invoke(name); }
        catch (Exception) { /* counting must never break the link */ }
    }

    public async Task<SignIn> SignInAsync(CancellationToken ct)
    {
        if (!Available) return SignIn.NotSetUp;
        if (!await _busy.WaitAsync(0, ct).ConfigureAwait(false)) return SignIn.Busy;
        try
        {
            var (verifier, challenge) = Pkce.Create();
            var state = Pkce.RandomState();
            Status = "Waiting for Discord in your browser...";
            var waiting = _wait(DiscordSettings.RedirectPort, SignInTimeout, state, ct);
            _openUrl(DiscordAuthUrl.Build(_clientId, DiscordSettings.RedirectUri, challenge, state).AbsoluteUri);
            var answer = await waiting.ConfigureAwait(false);
            switch (answer.Outcome)
            {
                case DiscordLoopback.Outcome.Denied: Status = "Sign-in was cancelled in Discord."; Tell("signInCancelled"); return SignIn.Denied;
                case DiscordLoopback.Outcome.TimedOut: Status = "Sign-in timed out. Try again."; return SignIn.TimedOut;
                case DiscordLoopback.Outcome.Cancelled: Status = ""; return SignIn.Failed;
                case DiscordLoopback.Outcome.PortBusy:
                    Status = $"Port {DiscordSettings.RedirectPort} is in use by another program, so Discord can't send you back. Close it and try again.";
                    return SignIn.PortBusy;
            }

            var link = await _api.LinkAsync(answer.Code!, verifier, DiscordSettings.RedirectUri, _installId(), ct).ConfigureAwait(false);
            if (link is not { Outcome: ApiResult.Ok, Token: { } token, Profile: { } profile })
            {
                Status = link.Outcome switch
                {
                    ApiResult.RateLimited => "Too many sign-ins today. Try again tomorrow.",
                    ApiResult.Paused => "Online saving is paused for now. Try again later.",
                    ApiResult.Retry => "Couldn't reach the server. Check your connection and try again.",
                    _ => "Discord didn't accept that sign-in. Try again.",
                };
                Tell("signInFailed");
                return SignIn.Failed;
            }

            _account = new AccountFile { Token = token, Profile = profile };
            _store.Save(_account);
            _lastSentHash = null;
            Status = $"Signed in as {profile.DisplayName}.";
            Tell("signIn");
            await FetchAvatarAsync(profile, ct).ConfigureAwait(false);
            // Fetches what is online first: staged for the next start if there is a save, uploaded from here if not.
            await SendAsync(token, ct).ConfigureAwait(false);
            return SignIn.Done;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = "Couldn't save the sign-in on this PC: " + e.Message;
            _account = null;
            return SignIn.Failed;
        }
        finally { _busy.Release(); }
    }

    /// <summary>Saves online now (Settings button, sign-in and close).</summary>
    public async Task<Upload> SaveNowAsync(CancellationToken ct)
    {
        if (_account is null) return Upload.SignedOut;
        await _busy.WaitAsync(ct).ConfigureAwait(false);
        try { return _account is { Token: var token } ? await SendAsync(token, ct).ConfigureAwait(false) : Upload.SignedOut; }
        finally { _busy.Release(); }
    }

    /// <summary>The regular save: at most once per <see cref="SaveInterval"/>, and only when the files changed since the last one.</summary>
    public async Task<Upload> SaveIfDueAsync(CancellationToken ct)
    {
        if (_account is null) return Upload.SignedOut;
        if (_clock() - _lastSaveTry < SaveInterval) return Upload.Unchanged;
        return await SaveNowAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Forgets the sign-in on this PC and revokes its token. The online copy and this PC's files stay.</summary>
    public async Task SignOutAsync(CancellationToken ct)
    {
        await _busy.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_account is { Token: var token })
            {
                try { await _api.SignOutAsync(token, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
            }
            Forget("Signed out. Your career stays on this PC.");
        }
        finally { _busy.Release(); }
    }

    /// <summary>Deletes everything stored online for this Discord account, then signs out. False when the server could not do it.</summary>
    public async Task<bool> UnlinkAsync(CancellationToken ct)
    {
        await _busy.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_account is not { Token: var token }) return true;
            var result = await _api.DeleteAsync(token, ct).ConfigureAwait(false);
            if (result is not (ApiResult.Ok or ApiResult.Unauthorized or ApiResult.NotFound))
            {
                Status = "Couldn't reach the server to delete your online data. Nothing was changed. Try again later.";
                return false;
            }
            DeleteAvatars();
            Forget("Unlinked. Everything stored online for your Discord account was deleted.");
            Tell("unlinked");
            return true;
        }
        finally { _busy.Release(); }
    }

    /// <summary>Fetches the picture if this PC does not have it yet (start-up while signed in).</summary>
    public async Task LoadAvatarAsync(CancellationToken ct)
    {
        if (_account?.Profile is { } profile && AvatarPath is null) await FetchAvatarAsync(profile, ct).ConfigureAwait(false);
    }

    private async Task<Upload> SendAsync(string token, CancellationToken ct)
    {
        if (RestoreWaiting) return Upload.WaitingForRestart;

        LocalState local;
        try { local = CloudRestore.ReadLocal(_files); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Upload.Failed; }
        var hash = Hash(local);
        if (hash == _lastSentHash) return Upload.Unchanged;
        _lastSaveTry = _clock();

        var online = await _api.GetSaveAsync(token, ct).ConfigureAwait(false);
        if (online.Outcome == ApiResult.Unauthorized) { Forget("You were signed out (the sign-in was removed on the server)."); return Upload.SignedOut; }
        if (online.Outcome is not (ApiResult.Ok or ApiResult.NotFound)) { Status = "Couldn't reach the server. The career will be saved online later."; return Upload.Failed; }
        if (online.Outcome == ApiResult.Ok && (online.Value is null || CloudSave.Parse(online.Value) is null))
        {
            Status = "The career saved online is from a newer Substrate or is damaged, so it was not replaced. Update Substrate.";
            return Upload.Failed;
        }
        // This PC has not taken in what is online yet (first save after signing in): take it in at the next start, and send nothing
        // until then, so this PC's files never go up without it.
        if (_account is { CloudChecked: false } fresh && online is { Outcome: ApiResult.Ok, Value: { } cloudJson })
        {
            CloudRestore.Stage(_files.Pending, cloudJson);
            fresh.CloudChecked = true;
            SaveAccount(fresh);
            Status = "Signed in. Your online career will be added the next time Substrate starts.";
            return Upload.WaitingForRestart;
        }

        var json = CloudRestore.UploadJson(local, online.Outcome == ApiResult.Ok ? online.Value : null, _clock().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        if (Encoding.UTF8.GetByteCount(json) > CloudSave.MaxBytes) { Status = "The career is too big to save online."; return Upload.TooLarge; }

        var put = await _api.PutSaveAsync(token, json, ct).ConfigureAwait(false);
        switch (put)
        {
            case ApiResult.Ok:
                _lastSentHash = hash;
                if (_account is { } account)
                {
                    account.LastSaveDay = _clock().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                    account.CloudChecked = true;
                    SaveAccount(account);
                }
                Status = $"Saved online at {_clock().ToLocalTime():HH:mm}.";
                Tell("saveOk");
                return Upload.Sent;
            case ApiResult.Unauthorized:
                Forget("You were signed out (the sign-in was removed on the server).");
                Tell("signedOut");
                return Upload.SignedOut;
            case ApiResult.TooLarge:
                Status = "The career is too big to save online.";
                Tell("saveTooLarge");
                return Upload.TooLarge;
            default:
                Status = "Couldn't save online just now. It will try again later.";
                Tell("saveFailed");
                return Upload.Failed;
        }
    }

    private void SaveAccount(AccountFile account)
    {
        try { _store.Save(account); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void Forget(string status)
    {
        _account = null;
        _lastSentHash = null;
        AvatarPath = null;
        try { _store.Clear(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Status = status;
    }

    private string AvatarFile(DiscordProfile profile) =>
        Path.Combine(_avatarFolder, $"discord-{Safe(profile.Id)}-{Safe(profile.Avatar ?? "default")}.png");

    private string? ExistingAvatar(DiscordProfile profile) => File.Exists(AvatarFile(profile)) ? AvatarFile(profile) : null;

    private async Task FetchAvatarAsync(DiscordProfile profile, CancellationToken ct)
    {
        var path = AvatarFile(profile);
        if (!File.Exists(path))
        {
            try
            {
                var bytes = await _http.GetByteArrayAsync(profile.AvatarUrl(128), ct).ConfigureAwait(false);
                Directory.CreateDirectory(_avatarFolder);
                var tmp = path + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException) { return; }
        }
        AvatarPath = path;
        Changed?.Invoke();
    }

    private void DeleteAvatars()
    {
        try
        {
            if (!Directory.Exists(_avatarFolder)) return;
            foreach (var file in Directory.EnumerateFiles(_avatarFolder, "discord-*.png")) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static string Safe(string text) => new(text.Where(char.IsLetterOrDigit).Take(64).ToArray());

    private static string Hash(LocalState local) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{local.Ledger}\u0001{local.Stats}\u0001{local.Career}")));
}
