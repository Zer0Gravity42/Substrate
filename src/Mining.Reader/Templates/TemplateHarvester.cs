using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;

namespace Mining.Reader.Templates;

/// <summary>
/// Cuts templates out of a labelled screenshot already normalised to the reference height, using
/// the same glyph splitting and icon finding as <see cref="TemplatePingReader"/>.
/// </summary>
public static class TemplateHarvester
{
    /// <summary>
    /// Splits the longest text line inside <paramref name="region"/> into glyphs and pairs them with the
    /// characters of <paramref name="text"/> left to right. Throws when the counts differ. The line is looked for at
    /// the HUD-scale ladder's steps in turn (<see cref="ScaleTracker.Steps"/>): the first step whose longest line has as
    /// many glyphs as the text gives it (else the first step's longest line, for the error), so tags drawn larger (the
    /// Argo FOV-85 tags, digits 17-19 px, of which x0.9 may find only a 17 px part) can be harvested as well. Text that
    /// harvested before is found at 1.0, as before.
    /// </summary>
    public static IReadOnlyList<GlyphTemplate> HarvestText(Frame f, PixelRect region, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        var analysis = PingTagFinder.Analyse(Crop(f, region));
        var longest = ScaleTracker.Steps
            .Select(step => PingTagFinder.FindLines(analysis, step).OrderByDescending(l => l.Glyphs.Count).FirstOrDefault())
            .OfType<TextLine>()
            .ToList();
        var line = longest.FirstOrDefault(l => l.Glyphs.Count == text.Length) ?? longest.FirstOrDefault()
            ?? throw new InvalidOperationException("no text line of digit-height glyphs in the region");
        if (line.Glyphs.Count != text.Length)
            throw new InvalidOperationException(
                $"the region splits into {line.Glyphs.Count} glyphs but \"{text}\" has {text.Length} characters; refusing to guess the pairing");
        return line.Glyphs.Select((g, i) => new GlyphTemplate(text[i].ToString(), g.Cell)).ToList();
    }

    /// <summary>
    /// The icon of the single tag whose centre lies inside <paramref name="region"/> (the whole frame is
    /// searched, since the box check looks just outside the tag). Throws unless exactly one is found.
    /// </summary>
    public static GlyphTemplate HarvestIcon(Frame f, PixelRect region, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(f))
            .Where(t => Contains(region, t.Bounds.X + t.Bounds.Width / 2, t.Bounds.Y + t.Bounds.Height / 2))
            .ToList();
        if (tags.Count != 1)
            throw new InvalidOperationException($"found {tags.Count} tags with an icon in the region; expected exactly one");
        return new GlyphTemplate(name, tags[0].Icon);
    }

    private static bool Contains(PixelRect r, int x, int y) => x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;

    /// <summary>The part of <paramref name="f"/> inside <paramref name="r"/> (clipped to the frame).</summary>
    public static Frame Crop(Frame f, PixelRect r)
    {
        ArgumentNullException.ThrowIfNull(f);
        var x0 = Math.Clamp(r.X, 0, f.Width);
        var y0 = Math.Clamp(r.Y, 0, f.Height);
        var x1 = Math.Clamp(r.X + r.Width, x0, f.Width);
        var y1 = Math.Clamp(r.Y + r.Height, y0, f.Height);
        var w = x1 - x0;
        var h = y1 - y0;
        if (w == 0 || h == 0) throw new ArgumentException($"region {r} is outside the {f.Width}x{f.Height} frame", nameof(r));
        var bgra = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            Array.Copy(f.Bgra, ((y0 + y) * f.Width + x0) * 4, bgra, y * w * 4, w * 4);
        return new Frame(w, h, bgra);
    }
}
