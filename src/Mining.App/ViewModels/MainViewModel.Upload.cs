using System.Windows.Input;
using Mining.Core.Training;

namespace Mining.App.ViewModels;

/// <summary>The "Send mining data to the developer" switch (on the Scan page), the sending mode and the status line.</summary>
public sealed partial class MainViewModel
{
    private string _uploadStatus = "Off";

    /// <summary>Set by the host: approves what is waiting now (Ask me first mode).</summary>
    public Action? SendUploadNow { get; set; }

    /// <summary>The sending line in plain words, from the upload service.</summary>
    public string UploadStatusText
    {
        get => _uploadStatus;
        set { _uploadStatus = value ?? ""; Raise(nameof(UploadStatusText)); }
    }

    /// <summary>"Send mining data to the developer to improve the app": on by default; the tester switches it off.</summary>
    public bool SendFrames
    {
        get => _get().SendFrames;
        set { Change(s => s.SendFrames = value); Raise(); }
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

    public ICommand SendUploadNowCommand { get; }
}
