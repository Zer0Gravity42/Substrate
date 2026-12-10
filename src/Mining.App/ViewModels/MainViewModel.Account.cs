using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mining.App.Services;

namespace Mining.App.ViewModels;

/// <summary>
/// The optional Discord link: the Settings card, the career panel's sign-in button and the picture in the career pip. With no
/// account service, or none set up in this build, all of it stays hidden or disabled and the pip shows the rank number as before.
/// </summary>
public sealed partial class MainViewModel
{
    private AccountService? _account;
    private string? _avatarLoadedFrom;
    private ImageSource? _avatar;
    private ICommand? _signInDiscordCommand, _signOutDiscordCommand, _unlinkDiscordCommand, _saveDiscordNowCommand;

    /// <summary>The account service (set by the host). The host also calls <see cref="AccountChanged"/> on the UI thread when it changes.</summary>
    public AccountService? Account
    {
        get => _account;
        set { _account = value; AccountChanged(); }
    }

    /// <summary>Asks before unlinking; the window sets it to a yes/no box. Without one, nothing is deleted.</summary>
    public Func<bool>? ConfirmUnlink { get; set; }

    public bool DiscordAvailable => _account?.Available == true;

    public bool DiscordSignedIn => _account?.SignedIn == true;

    public string DiscordName => _account?.Profile?.DisplayName ?? "";

    /// <summary>The Discord picture for the pip and the panel, or null.</summary>
    public ImageSource? DiscordAvatar
    {
        get
        {
            var path = DiscordSignedIn ? _account!.AvatarPath : null;
            if (path != _avatarLoadedFrom)
            {
                _avatarLoadedFrom = path;
                _avatar = path is null ? null : LoadImage(path);
            }
            return _avatar;
        }
    }

    public string CareerPipTip => DiscordSignedIn ? $"Your mining career, signed in as {DiscordName}" : "Your mining career";

    public string DiscordIntro => DiscordAvailable
        ? "Sign in with Discord to keep your career online. Switch PCs or reinstall and it comes back. Substrate stores your Discord name, picture and ID with your refinery orders, stats and career. Without signing in, everything stays on this PC as now."
        : "Discord sign-in isn't set up in this build. Your career is kept on this PC.";

    public string DiscordStatus => _account?.Status ?? "";

    /// <summary>The line under "Your career" in the career panel.</summary>
    public string DiscordPanelLine => DiscordSignedIn ? $"Signed in as {DiscordName}"
        : DiscordAvailable ? "Sign in to keep it online" : "Kept on this PC";

    public string DiscordSavedLine => _account switch
    {
        { SignedIn: true, RestoreWaiting: true } => "Your online career will be added the next time Substrate starts.",
        { SignedIn: true, LastSaveDay: { } day } => $"Last saved online: {day}",
        { SignedIn: true } => "Not saved online yet.",
        _ => "",
    };

    public ICommand SignInDiscordCommand => _signInDiscordCommand ??= new RelayCommand(() => _ = SignInDiscordAsync());

    public ICommand SignOutDiscordCommand => _signOutDiscordCommand ??= new RelayCommand(() => _ = RunAccount(a => a.SignOutAsync(CancellationToken.None)));

    public ICommand UnlinkDiscordCommand => _unlinkDiscordCommand ??= new RelayCommand(() => _ = UnlinkDiscordAsync());

    public ICommand SaveDiscordNowCommand => _saveDiscordNowCommand ??= new RelayCommand(() => _ = RunAccount(a => a.SaveNowAsync(CancellationToken.None)));

    public Task SignInDiscordAsync() => RunAccount(a => a.SignInAsync(CancellationToken.None));

    public async Task UnlinkDiscordAsync()
    {
        if (_account is not { SignedIn: true } account) return;
        if (ConfirmUnlink?.Invoke() != true) return;
        await account.UnlinkAsync(CancellationToken.None);
        AccountChanged();
    }

    /// <summary>The service changed (sign-in, picture, status): refreshes everything that shows it.</summary>
    public void AccountChanged()
    {
        Raise(nameof(Account));
        Raise(nameof(DiscordAvailable));
        Raise(nameof(DiscordSignedIn));
        Raise(nameof(DiscordName));
        Raise(nameof(DiscordAvatar));
        Raise(nameof(CareerPipTip));
        Raise(nameof(DiscordIntro));
        Raise(nameof(DiscordStatus));
        Raise(nameof(DiscordSavedLine));
        Raise(nameof(DiscordPanelLine));
    }

    private async Task RunAccount(Func<AccountService, Task> action)
    {
        if (_account is not { } account) return;
        try { await action(account); }
        catch (OperationCanceledException) { }
        AccountChanged();
    }

    private static ImageSource? LoadImage(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.DecodePixelWidth = 96;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException or ArgumentException or InvalidOperationException) { return null; }
    }
}
