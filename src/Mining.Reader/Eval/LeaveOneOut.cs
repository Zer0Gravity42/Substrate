using System.Globalization;
using Mining.Core.Pipeline;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.Reader.Eval;

/// <summary>One held-out tag: what its glyphs read as with templates from every other labelled tag only.</summary>
/// <param name="Untrained">Characters of the tag with no template among the other tags.</param>
public sealed record LeaveOneOutResult(string Name, string Expected, string Read, int Correct, int Doubtful, int Wrong, string Untrained);

/// <summary>
/// Leave-one-tag-out check of the digit templates: each labelled number tag is read with templates
/// harvested (here, on the fly) from the other labelled tags only. Unlike the self-trained gate this
/// shows how glyphs fare on a tag the templates never saw; "wrong" counts glyphs read as a different
/// character above the floor and margin, the case the digit-set completeness rule guards against.
/// </summary>
public static class LeaveOneOut
{
    /// <param name="cases">Frames already normalised to the reference height, with their labels.</param>
    public static IReadOnlyList<LeaveOneOutResult> Run(IReadOnlyList<(string Name, Frame Frame, Expected Expected)> cases, TemplateSet icons)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(icons);

        // One sample per labelled frame whose single number tag is found with a rock icon and the right glyph count.
        var samples = new List<(string Name, string Text, IReadOnlyList<TagGlyph> Glyphs)>();
        foreach (var (name, frame, expected) in cases)
        {
            var numbers = expected.Pings.Where(p => p.Number is not null).ToList();
            if (numbers.Count != 1) continue;
            var text = numbers[0].Number!.Value.ToString("#,0", CultureInfo.InvariantCulture);
            var tags = PingTagFinder.FindTags(PingTagFinder.Analyse(frame))
                .Where(t => TagIconClassifier.Classify(t.Icon, icons, TemplatePingReader.ConfidenceFloor).Icon == TagIcon.Rock)
                .ToList();
            if (tags.Count == 1 && tags[0].Text.Glyphs.Count == text.Length)
                samples.Add((name, text, tags[0].Text.Glyphs));
        }

        var results = new List<LeaveOneOutResult>();
        for (var i = 0; i < samples.Count; i++)
        {
            var set = new TemplateSet();
            for (var j = 0; j < samples.Count; j++)
                if (j != i)
                    for (var k = 0; k < samples[j].Glyphs.Count; k++)
                        set.Add(new GlyphTemplate(samples[j].Text[k].ToString(), samples[j].Glyphs[k].Cell));

            var (name, text, glyphs) = samples[i];
            var read = new char[text.Length];
            int correct = 0, doubtful = 0, wrong = 0;
            for (var k = 0; k < glyphs.Count; k++)
            {
                var best = set.Best(glyphs[k].Cell, out var score, out var runnerUp);
                var c = best is null || score < TemplatePingReader.ConfidenceFloor || score - runnerUp < TemplatePingReader.AmbiguityMargin
                    ? '?' : best.Name[0];
                read[k] = c;
                if (c == '?') doubtful++;
                else if (c == text[k]) correct++;
                else wrong++;
            }
            var untrained = string.Concat(text.Distinct().Where(ch => !set.TrainedNames.Contains(ch.ToString())));
            results.Add(new LeaveOneOutResult(name, text, new string(read), correct, doubtful, wrong, untrained));
        }
        return results;
    }
}
