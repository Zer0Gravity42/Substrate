using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Reader.Ping;

/// <summary>
/// Asks the <paramref name="primary"/> reader first (the plate tag reader, which looks in one small region and is fast);
/// when it finds nothing at all (no marker of its kind on screen), the <paramref name="fallback"/> reader looks at the
/// whole frame. Any reading from the primary, even an Unclear one, is final: a marker that was found but not read is not
/// read a second time by a slower method on the same pixels.
/// </summary>
public sealed class FallbackPingReader(IPingReader primary, IPingReader fallback) : IPingReader
{
    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        var first = primary.Read(f);
        return first.Count > 0 ? first : fallback.Read(f);
    }
}
