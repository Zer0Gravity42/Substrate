using System.Windows.Input;
using Mining.App.Services;
using Mining.Core.Training;

namespace Mining.App.ViewModels;

/// <summary>The "Help improve the reader" sending settings: the switch, the mode, the invite code and the status line.</summary>
public sealed partial class MainViewModel
{
    private string _uploadStatus = "Off";
    private string _uploadCodeDraft = "";

    /// <summary>Raised (UI thread) when the tester switches sending on without having agreed to the current text. The page shows the consent dialog and calls <see cref="AcceptUploadConsent"/> if they agree.</summary>
    public event Action? UploadConsentRequested;

    /// <summary>Set by the host: approves what is waiting now (Ask me first mode).</summary>
    public Action? SendUploadNow { get; set; }

    /// <summary>The sending line in plain words, from the upload service.</summary>
    public string UploadStatusText
    {
        get => _uploadStatus;
        set { _uploadStatus = value ?? ""; Raise(nameof(UploadStatusText)); }
    }

    /// <summary>Sending is on for this tester, and they have agreed to the current consent text.</summary>
    public bool SendFrames
    {
        get => _get().SendFrames && _get().SendFramesConsentVersion == UploadPolicy.ConsentVersion;
        set
        {
            if (value && _get().SendFramesConsentVersion != UploadPolicy.ConsentVersion)
            {
                // Not until they agree: the page asks, and AcceptUploadConsent turns it on.
                UploadConsentRequested?.Invoke();
                Raise(nameof(SendFrames));
                return;
            }
            Change(s => s.SendFrames = value);
            Raise(nameof(SendFrames), nameof(UploadCodeLine));
        }
    }

    /// <summary>The tester agreed to the consent text: records the version and turns sending on.</summary>
    public void AcceptUploadConsent()
    {
        Change(s =>
        {
            s.SendFramesConsentVersion = UploadPolicy.ConsentVersion;
            s.SendFrames = true;
        });
        Raise(nameof(SendFrames), nameof(UploadCodeLine));
    }

    /// <summary>Sending is on by default but the tester has not yet agreed to the current text, so the app should ask.</summary>
    public bool NeedsUploadConsent => _get().SendFrames && _get().SendFramesConsentVersion != UploadPolicy.ConsentVersion;

    /// <summary>The tester declined the consent text: sending goes off, and the app does not ask again.</summary>
    public void DeclineUploadConsent()
    {
        Change(s => s.SendFrames = false);
        Raise(nameof(SendFrames), nameof(UploadCodeLine));
    }

    public bool SendFramesAskFirst
    {
        get => _get().SendFramesMode == UploadMode.AskFirst;
        set
        {
            if (!value) return;
            Change(s => s.SendFramesMode = UploadMode.AskFirst);
            Raise(nameof(SendFramesAskFirst), nameof(SendFramesByItself));
        }
    }

    public bool SendFramesByItself
    {
        get => _get().SendFramesMode == UploadMode.SendByItself;
        set
        {
            if (!value) return;
            Change(s => s.SendFramesMode = UploadMode.SendByItself);
            Raise(nameof(SendFramesAskFirst), nameof(SendFramesByItself));
        }
    }

    public bool SendFramesHasCode => !string.IsNullOrEmpty(_get().SendFramesCodeProtected);

    /// <summary>The invite code as typed. It is only kept (protected) when "Save code" is pressed.</summary>
    public string UploadCodeDraft
    {
        get => _uploadCodeDraft;
        set => _uploadCodeDraft = value ?? "";
    }

    /// <summary>"Invite code saved" or "No invite code yet", with the consent state in brief.</summary>
    public string UploadCodeLine => SendFramesHasCode ? "Invite code saved on this PC" : "No invite code yet";

    public ICommand SaveUploadCodeCommand { get; }

    public ICommand SendUploadNowCommand { get; }

    private void SaveUploadCodeFromDraft()
    {
        var code = _uploadCodeDraft.Trim();
        if (code.Length == 0) return;
        var protectedCode = InviteCodeVault.Protect(code);
        Change(s => s.SendFramesCodeProtected = protectedCode);
        _uploadCodeDraft = "";
        Raise(nameof(SendFramesHasCode), nameof(UploadCodeLine), nameof(UploadCodeDraft));
    }
}
