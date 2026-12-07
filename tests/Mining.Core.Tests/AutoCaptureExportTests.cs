using System.IO.Compression;
using Mining.Core.Training;

namespace Mining.Core.Tests;

public sealed class AutoCaptureExportTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 6, 21, 30, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AutoExport-" + Guid.NewGuid().ToString("N"));

    public AutoCaptureExportTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Auto => Path.Combine(_dir, "auto");

    private void Frame(string name, string text = "x")
    {
        Directory.CreateDirectory(Auto);
        File.WriteAllText(Path.Combine(Auto, name), text);
    }

    [Fact]
    public void The_auto_folder_is_inside_the_training_folder()
    {
        Assert.Equal(Path.Combine(@"C:\MiningTraining\raw", "auto"), AutoCaptureExport.AutoFolder(@"C:\MiningTraining\raw"));
    }

    [Fact]
    public void A_zip_holds_each_frame_with_its_sidecar_and_sits_beside_the_auto_folder()
    {
        Frame("gatac-fov86-0001.png");
        Frame("gatac-fov86-0001.json");
        Frame("argo-fov86-0002.png");
        Frame("argo-fov86-0002.json");
        Frame("notes.txt");

        var result = AutoCaptureExport.Zip(_dir, Now);

        Assert.True(result.Ok, result.Reason);
        Assert.Equal(2, result.Frames);
        Assert.Equal(Path.Combine(_dir, "auto-frames-20261206-2130.zip"), result.Path);
        using var zip = ZipFile.OpenRead(result.Path!);
        Assert.Equal(["argo-fov86-0002.json", "argo-fov86-0002.png", "gatac-fov86-0001.json", "gatac-fov86-0001.png"],
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_png_with_no_sidecar_is_still_sent()
    {
        Frame("argo-fov86-0001.png");
        var result = AutoCaptureExport.Zip(_dir, Now);
        Assert.True(result.Ok);
        Assert.Equal(1, result.Frames);
    }

    [Fact]
    public void No_frames_means_no_zip_and_says_so()
    {
        var result = AutoCaptureExport.Zip(_dir, Now);
        Assert.False(result.Ok);
        Assert.Contains("no frames", result.Reason);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Fact]
    public void A_second_zip_in_the_same_minute_never_overwrites_the_first()
    {
        Frame("argo-fov86-0001.png");
        var first = AutoCaptureExport.Zip(_dir, Now);
        var second = AutoCaptureExport.Zip(_dir, Now);
        Assert.NotEqual(first.Path, second.Path);
        Assert.True(File.Exists(first.Path));
        Assert.True(File.Exists(second.Path));
    }

    [Fact]
    public void An_earlier_zip_is_not_packed_into_the_next()
    {
        Frame("argo-fov86-0001.png");
        AutoCaptureExport.Zip(_dir, Now);
        var next = AutoCaptureExport.Zip(_dir, Now.AddMinutes(1));
        using var zip = ZipFile.OpenRead(next.Path!);
        Assert.Single(zip.Entries);
    }
}
