using Mining.App.Services;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class UploadServicesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "upload-services-tests-" + Guid.NewGuid().ToString("N"));

    public UploadServicesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void The_invite_code_round_trips_through_protection_and_is_not_stored_as_plain_text()
    {
        var protectedText = InviteCodeVault.Protect("  abc-123  ");
        Assert.NotNull(protectedText);
        Assert.DoesNotContain("abc-123", protectedText);
        Assert.Equal("abc-123", InviteCodeVault.Unprotect(protectedText));
    }

    [Fact]
    public void A_blank_or_unreadable_code_is_none()
    {
        Assert.Null(InviteCodeVault.Protect("   "));
        Assert.Null(InviteCodeVault.Unprotect(null));
        Assert.Null(InviteCodeVault.Unprotect("not protected data"));
    }

    [Fact]
    public void A_crop_keeps_exactly_the_pixels_inside_the_rectangle()
    {
        var width = 8;
        var height = 6;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i++) bgra[i] = (byte)(i % 251);
        var source = Path.Combine(_dir, "argo-fov86-0001.png");
        var dest = Path.Combine(_dir, "argo-fov86-0001-crop1.png");
        FramePng.Save(new Frame(width, height, bgra), source);

        Assert.True(FramePng.CropFile(source, new PixelRect(2, 1, 3, 2), dest));

        var back = FramePng.Read(dest);
        Assert.Equal(3, back.Width);
        Assert.Equal(2, back.Height);
        // The crop's first pixel is the source pixel at (2, 1).
        var expectedFirst = (1 * width + 2) * 4;
        Assert.Equal(bgra[expectedFirst], back.Bgra[0]);
        Assert.Equal(bgra[expectedFirst + 3], back.Bgra[3]);
    }

    [Fact]
    public void A_crop_with_nothing_inside_the_frame_is_refused()
    {
        var source = Path.Combine(_dir, "argo-fov86-0002.png");
        var dest = Path.Combine(_dir, "argo-fov86-0002-crop1.png");
        FramePng.Save(new Frame(4, 4, new byte[4 * 4 * 4]), source);
        Assert.False(FramePng.CropFile(source, new PixelRect(100, 100, 5, 5), dest));
        Assert.False(File.Exists(dest));
    }

    [Fact]
    public void A_missing_source_is_refused_not_thrown()
    {
        Assert.False(FramePng.CropFile(Path.Combine(_dir, "nope.png"), new PixelRect(0, 0, 2, 2), Path.Combine(_dir, "out.png")));
    }
}
