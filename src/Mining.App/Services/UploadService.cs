using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Mining.Core.Config;
using Mining.Core.Training;

namespace Mining.App.Services;

/// <summary>
/// Sends the tester's hard frames to the developer's upload Worker, on its own background task (never the read thread).
/// Every <see cref="Interval"/> it asks <see cref="UploadPolicy"/> whether it may send, then sends what
/// <see cref="UploadQueue"/> offers, one capture at a time, saving the state after each. A refusal, a pause or a daily limit
/// stops the pass; network trouble backs off (30 s, doubling to an hour). "Ask me first" sends only after
/// <see cref="SendNow"/>. <see cref="Status"/> is the one plain-words line the Settings page shows.
/// </summary>
public sealed class UploadService : IDisposable
{
    /// <summary>The upload Worker. Its address is public; <see cref="InstallToken"/> tells installs apart.</summary>
    public static readonly Uri Worker = new("https://substrate-upload.lukewwhited.workers.dev/");

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    /// <summary>
    /// An anonymous id for this install, sent in place of an invite code: a hash of the PC and Windows user names, so
    /// nothing readable leaves the PC and nothing has to be saved. The same install always gets the same token.
    /// </summary>
    public static string InstallToken()
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("substrate-install|" + Environment.MachineName + "|" + Environment.UserName));
        return Convert.ToHexString(bytes)[..32].ToLowerInvariant();
    }

    private static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(1);

    private readonly HttpClient _http;
    private readonly Func<Settings> _settings;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly object _statusLock = new();
    private readonly string _session = "s-" + Guid.NewGuid().ToString("N")[..10];
    private Task? _loop;
    private volatile bool _approved;
    private DateTime _retryAt = DateTime.MinValue;
    private TimeSpan _backoff = FirstBackoff;
    private string _status = "Off";

    /// <summary>The http client is the app's shared one; its timeout bounds each PUT.</summary>
    public UploadService(HttpClient http, Func<Settings> settings)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>The Settings page's line: "Off", "Nothing waiting", "Sent 3 crops at 14:05", or why nothing is going.</summary>
    public string Status
    {
        get { lock (_statusLock) return _status; }
        private set
        {
            bool changed;
            lock (_statusLock) { changed = _status != value; _status = value; }
            if (changed) StatusChanged?.Invoke();
        }
    }

    /// <summary>Raised on a background thread when <see cref="Status"/> changes; the caller posts it to the UI.</summary>
    public event Action? StatusChanged;

    public void Start()
    {
        if (_loop is null) _loop = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>"Send now" in Ask me first mode: approves what is waiting and runs a pass straight away.</summary>
    public void SendNow()
    {
        _approved = true;
        try { _wake.Release(); }
        catch (SemaphoreFullException) { /* a pass is already due */ }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PassAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Status = "Stopped by an error: " + ex.Message;
            }

            try
            {
                await Task.WhenAny(Task.Delay(Interval, ct), _wake.WaitAsync(ct)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One pass: the gate, then whatever is waiting. Internal so a test can drive it without the timer.</summary>
    internal async Task PassAsync(CancellationToken ct)
    {
        var s = _settings();
        var now = DateTime.UtcNow;
        var gate = UploadPolicy.Decide(s.SendFramesMode, s.SendFrames, _approved);
        if (!gate.Send)
        {
            if (!s.SendFrames) _approved = false;
            Status = gate.Why == "sending is off" ? "Off" : "Waiting for your approval";
            return;
        }
        if (now < _retryAt) return;

        var code = InstallToken();

        var auto = AutoCaptureExport.AutoFolder(s.TrainingFolder);
        var outbox = Path.Combine(auto, "outbox");
        var statePath = Path.Combine(s.TrainingFolder, UploadState.FileName);
        var state = UploadState.Load(statePath);
        var items = UploadQueue.Scan(auto, now, state);
        if (items.Count == 0)
        {
            _approved = false;
            Status = "Nothing waiting";
            return;
        }

        var transport = new FrameUploader(_http, Worker, code);
        var today = DateOnly.FromDateTime(now);
        var sent = 0;
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            var result = await UploadRunner.SendAsync(item, transport, state, outbox, FramePng.CropFile, _session, now, today, deleteOriginals: true, ct)
                .ConfigureAwait(false);
            state.Save(statePath);
            sent += result.Sent;

            if (result.Stopped is not { } stop)
            {
                _backoff = FirstBackoff;
                continue;
            }
            switch (stop.Outcome)
            {
                case UploadOutcome.Refused:
                    _approved = false;
                    Status = "The server did not accept this install. Your frames stay here.";
                    return;
                case UploadOutcome.Paused:
                    _approved = false;
                    Status = "The developer paused uploads. Your frames stay here until then.";
                    return;
                case UploadOutcome.RateLimited:
                    _retryAt = now + (stop.RetryAfter ?? MaxBackoff);
                    Status = "Daily limit reached. Sending again later.";
                    return;
                case UploadOutcome.Retry:
                    _retryAt = now + _backoff;
                    Status = "No answer from the server. Trying again soon.";
                    _backoff = TimeSpan.FromTicks(Math.Min(_backoff.Ticks * 2, MaxBackoff.Ticks));
                    return;
                default:
                    continue; // Rejected: this capture stays here; carry on with the rest.
            }
        }

        _approved = false;
        Status = sent > 0 ? $"Sent {sent} crop{(sent == 1 ? "" : "s")} at {DateTime.Now:HH:mm}" : "Nothing new to send";
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _wake.Dispose();
    }
}
