using System.Text;

namespace Mining.Reader.Templates;

/// <summary>
/// A set of harvested shapes, several samples per name allowed. Stored as one text file per
/// template (<c>&lt;name&gt;-&lt;n&gt;.glyph</c>: a "name: X" line, then rows of '#' and '.').
/// Templates are harvested from the user's own screenshots at the 2160 px reference height and are
/// never committed: they live in <see cref="DefaultFolder"/> (and fixtures/templates for the tests).
/// </summary>
public sealed class TemplateSet
{
    private const string Extension = ".glyph";
    private const string NamePrefix = "name: ";

    private readonly List<GlyphTemplate> _templates = [];

    /// <summary>Distinct names in order of first appearance, and each template's index into it.</summary>
    private readonly List<string> _names = [];
    private readonly List<int> _nameIndex = [];

    /// <summary>%LOCALAPPDATA%\MiningOverlay\templates (with "digits" and "icons" below it).</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiningOverlay", "templates");

    public IReadOnlyList<GlyphTemplate> Templates => _templates;

    /// <summary>The distinct names that have at least one template.</summary>
    public IReadOnlySet<string> TrainedNames => _templates.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

    public void Add(GlyphTemplate t)
    {
        ArgumentNullException.ThrowIfNull(t);
        _templates.Add(t);
        var index = _names.IndexOf(t.Name);
        if (index < 0)
        {
            index = _names.Count;
            _names.Add(t.Name);
        }
        _nameIndex.Add(index);
    }

    /// <summary>Every *.glyph file in <paramref name="folder"/>; an empty set when the folder does not exist.</summary>
    public static TemplateSet Load(string folder)
    {
        var set = new TemplateSet();
        if (!Directory.Exists(folder)) return set;
        foreach (var file in Directory.EnumerateFiles(folder, "*" + Extension).Order(StringComparer.OrdinalIgnoreCase))
            set.Add(Parse(file));
        return set;
    }

    /// <summary>Writes every template to <paramref name="folder"/>, replacing the *.glyph files there.</summary>
    public void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var old in Directory.EnumerateFiles(folder, "*" + Extension))
            File.Delete(old);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in _templates)
        {
            var key = FileKey(t.Name);
            counts[key] = counts.GetValueOrDefault(key) + 1;
            var sb = new StringBuilder();
            sb.Append(NamePrefix).Append(t.Name).Append('\n');
            for (var r = 0; r < t.Pixels.GetLength(0); r++)
            {
                for (var c = 0; c < t.Pixels.GetLength(1); c++)
                    sb.Append(t.Pixels[r, c] ? '#' : '.');
                sb.Append('\n');
            }
            File.WriteAllText(Path.Combine(folder, $"{key}-{counts[key]}{Extension}"), sb.ToString());
        }
    }

    /// <summary>The most similar template (Pearson correlation of the fitted masks, -1..1), or null when the set is empty.</summary>
    public GlyphTemplate? Best(bool[,] glyph, out double score) => Best(glyph, out score, out _);

    /// <param name="runnerUp">The best score among templates with a different name (-1 when there is none).</param>
    public GlyphTemplate? Best(bool[,] glyph, out double score, out double runnerUp) =>
        Best(glyph, out score, out runnerUp, out _, prefilter: _templates.Count >= PrefilterFrom);

    /// <param name="runnerUpName">The name scoring <paramref name="runnerUp"/> (null when there is none).</param>
    public GlyphTemplate? Best(bool[,] glyph, out double score, out double runnerUp, out string? runnerUpName) =>
        Best(glyph, out score, out runnerUp, out runnerUpName, prefilter: _templates.Count >= PrefilterFrom);

    internal GlyphTemplate? Best(bool[,] glyph, out double score, out double runnerUp, bool prefilter) =>
        Best(glyph, out score, out runnerUp, out _, prefilter);

    /// <summary>Sets this small are scored whole: preparing the bound costs more than it saves (the result is the same).</summary>
    internal const int PrefilterFrom = 64;

    /// <summary>
    /// With <paramref name="prefilter"/>, templates are scored in order of a cheap upper bound on their score
    /// (<see cref="GlyphTemplate.UpperBound"/>), and scoring stops once the bound falls under the runner-up so far: a
    /// template skipped then scores under the final runner-up, so it can change neither the best nor the runner-up
    /// (nor which template is returned). The result is the same, to the bit, as scoring every template.
    /// </summary>
    internal GlyphTemplate? Best(bool[,] glyph, out double score, out double runnerUp, out string? runnerUpName, bool prefilter)
    {
        ArgumentNullException.ThrowIfNull(glyph);
        score = 0;
        runnerUp = -1;
        runnerUpName = null;
        if (_templates.Count == 0) return null;

        var normalized = GlyphTemplate.Normalize(glyph);
        var probe = prefilter ? new GlyphTemplate.Probe(normalized) : new GlyphTemplate.Shape(normalized);
        var count = _templates.Count;
        var scores = new double[count];
        var scored = new bool[count];
        if (probe is not GlyphTemplate.Probe bounded)
        {
            for (var i = 0; i < count; i++)
            {
                scores[i] = GlyphTemplate.Similarity(probe, _templates[i].Matching);
                scored[i] = true;
            }
        }
        else
        {
            var order = new int[count];
            var bounds = new double[count];
            for (var i = 0; i < count; i++)
            {
                order[i] = i;
                bounds[i] = -GlyphTemplate.UpperBound(bounded, _templates[i].Matching);
            }
            Array.Sort(bounds, order); // highest bound first
            var nameBest = new double[_names.Count];
            Array.Fill(nameBest, double.NegativeInfinity);
            var second = double.NegativeInfinity; // the runner-up name's score so far
            for (var j = 0; j < count; j++)
            {
                if (-bounds[j] < second) break;
                var i = order[j];
                scores[i] = GlyphTemplate.Similarity(probe, _templates[i].Matching);
                scored[i] = true;
                ref var named = ref nameBest[_nameIndex[i]];
                if (scores[i] <= named) continue;
                named = scores[i];
                double first = double.NegativeInfinity;
                second = double.NegativeInfinity;
                foreach (var s in nameBest)
                {
                    if (s > first) (first, second) = (s, first);
                    else if (s > second) second = s;
                }
            }
        }

        // Per name, its first template with the highest score; names ranked by score, ties by first appearance.
        var best = new int[_names.Count];
        Array.Fill(best, -1);
        for (var i = 0; i < count; i++)
        {
            if (!scored[i]) continue;
            ref var b = ref best[_nameIndex[i]];
            if (b < 0 || scores[i] > scores[b]) b = i;
        }
        int top = -1, next = -1;
        foreach (var i in best)
        {
            if (i < 0) continue;
            if (top < 0 || scores[i] > scores[top]) (top, next) = (i, top);
            else if (next < 0 || scores[i] > scores[next]) next = i;
        }
        score = scores[top];
        if (next >= 0)
        {
            runnerUp = scores[next];
            runnerUpName = _templates[next].Name;
        }
        return _templates[top];
    }

    private static string FileKey(string name) => name switch
    {
        "," => "comma",
        "." => "dot",
        _ => string.Concat(name.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')),
    };

    private static GlyphTemplate Parse(string file)
    {
        var lines = File.ReadAllLines(file).Where(l => l.Length > 0).ToList();
        if (lines.Count < 2 || !lines[0].StartsWith(NamePrefix, StringComparison.Ordinal))
            throw new InvalidDataException($"{file}: expected a \"{NamePrefix}\" line and at least one row");
        var name = lines[0][NamePrefix.Length..];
        var rows = lines.Skip(1).ToList();
        var width = rows[0].Length;
        var pixels = new bool[rows.Count, width];
        for (var r = 0; r < rows.Count; r++)
        {
            if (rows[r].Length != width)
                throw new InvalidDataException($"{file}: row {r + 1} is {rows[r].Length} wide, expected {width}");
            for (var c = 0; c < width; c++)
                pixels[r, c] = rows[r][c] == '#';
        }
        return new GlyphTemplate(name, pixels);
    }
}
