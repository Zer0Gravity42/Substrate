using Mining.Reader.Ocr;

namespace Mining.Reader.Tests;

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself when Windows text recognition (en-US) is not available on this PC,
/// or, with <see cref="Screen"/> set, when that capture is absent from fixtures/screens (git-ignored). xUnit v2 has no
/// runtime skip, so the check runs when the test is discovered.
/// </summary>
public sealed class OcrFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> WhyNoOcr = new(() =>
    {
        using var reader = new OcrTextReader();
        return reader.Available ? null : $"Windows text recognition unavailable: {reader.Warning}";
    });

    public OcrFactAttribute()
    {
        if (WhyNoOcr.Value is { } reason)
        {
            Skip = reason;
        }
    }

    /// <summary>A capture file name in fixtures/screens the test needs; the test skips when it is absent.</summary>
    public string? Screen
    {
        get => _screen;
        set
        {
            _screen = value;
            if (Skip is null && value is not null)
            {
                var dir = FixtureFactAttribute.ScreensDirectory();
                if (dir is null || !File.Exists(Path.Combine(dir, value)))
                {
                    Skip = $"fixture {value} absent from fixtures/screens";
                }
            }
        }
    }

    private string? _screen;
}
