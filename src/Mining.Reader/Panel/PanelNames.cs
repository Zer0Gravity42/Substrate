using Mining.Core.Ores;

namespace Mining.Reader.Panel;

/// <summary>
/// The closed vocabulary of composition-row names and the fuzzy match of OCR text to it. OCR reads names well but
/// mangles letters (measured: SAVRILIUM as "SAVRIUUM" and "SAVRtLtUM", BEXALITE as "BEXAUTE", INERT MATERIALS as
/// "NERTMATERiALS"), so a name is accepted when it is within <see cref="MaxEdits"/> edits of one vocabulary name and
/// every other name is at least <see cref="MinLead"/> edits further away (a unique best). Anything else is refused.
/// </summary>
public static class PanelNames
{
    /// <summary>The most edits (insert, delete, substitute) between the OCR text and the name it is taken as.</summary>
    public const int MaxEdits = 2;

    /// <summary>The runner-up name must be at least this many edits further than the best: a unique best, never a coin toss.</summary>
    public const int MinLead = 2;

    /// <summary>
    /// The vocabulary: catalog ore names alone or with " (RAW)" or " (ORE)", the catalog's panel aliases (such as
    /// "RAW ICE"), and "INERT MATERIALS", in capitals. Keyed by the name with its spaces removed; the value is the name
    /// as printed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Vocabulary(OreCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var names = new List<string> { "INERT MATERIALS" };
        foreach (var ore in catalog.Ores)
        {
            var name = ore.Name.ToUpperInvariant();
            names.Add(name);
            names.Add(name + " (RAW)");
            names.Add(name + " (ORE)");
        }
        foreach (var (alias, ore) in OreCatalog.PanelAliases)
            if (catalog.Find(ore) is not null)
                names.Add(alias.ToUpperInvariant());
        var vocabulary = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in names) vocabulary.TryAdd(Compact(n), n);
        return vocabulary;
    }

    /// <summary>Upper case with every white space removed; every other character kept (OCR junk counts as an edit).</summary>
    public static string Compact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
    }

    /// <summary>
    /// The vocabulary name (as printed) the OCR text stands for, or null with <paramref name="why"/>: empty text, no
    /// name within <see cref="MaxEdits"/>, or a runner-up within <see cref="MinLead"/> edits of the best ("ambiguous").
    /// <para>
    /// <paramref name="templateLetters"/> (the template reader's letters, spaces removed, '?' where doubtful) never
    /// overrule OCR: they can only drop a contender (a name less than <see cref="MinLead"/> edits behind the best), and
    /// the name left must be one of OCR's best (at the best distance). A contender is dropped only when it has the
    /// template letters' length and a confident template letter differs from it at a position where the contender's own
    /// letter is trained (<paramref name="trained"/>; an untrained letter could have been read as any trained one). So
    /// an exact tie (GOLX between GOLD and GOLI) is broken by the templates, OCR's best (TARANITE, one edit from
    /// LARANITE) is kept when the templates agree with it, and the templates' pick differing from OCR's best is refused.
    /// </para>
    /// </summary>
    public static string? Match(string? ocr, IReadOnlyDictionary<string, string> vocabulary, out string? why,
        string? templateLetters = null, Func<char, bool>? trained = null)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        var text = Compact(ocr ?? "");
        if (text.Length == 0)
        {
            why = "OCR read no name";
            return null;
        }
        var scored = vocabulary.Keys.Select(k => (Key: k, D: Distance(text, k))).OrderBy(x => x.D).ToList();
        var bestDistance = scored[0].D;
        if (bestDistance > MaxEdits)
        {
            why = $"OCR name '{ocr}' is not within {MaxEdits} edits of any ore name";
            return null;
        }
        var contenders = scored.Where(x => x.D < bestDistance + MinLead).ToList();
        if (contenders.Count > 1 && templateLetters is not null)
        {
            bool Contradicts(string name) => name.Length == templateLetters.Length
                && name.Where((ch, i) => templateLetters[i] != '?' && templateLetters[i] != ch && (trained?.Invoke(ch) ?? true)).Any();
            contenders = contenders.Where(c => !Contradicts(c.Key)).ToList();
        }
        if (contenders.Count != 1 || contenders[0].D != bestDistance)
        {
            var runnerUp = scored.Count > 1 ? scored[1].D : int.MaxValue;
            why = $"OCR name '{ocr}' is ambiguous ({vocabulary[scored[0].Key]} at {bestDistance} edits, another at {runnerUp}; template letters '{templateLetters}')";
            return null;
        }
        why = null;
        return vocabulary[contenders[0].Key];
    }

    /// <summary>
    /// How the template letters (spaces removed, '?' where doubtful) line up with a name: a cheapest alignment (a '?'
    /// matches any letter for free; substituting, inserting or dropping a letter costs one), then the name's letters
    /// matched by an equal confident template letter (Confirmed), and the confident template letters that are not
    /// matched by an equal letter (Contradicted: substituted, or extra letters from a glyph cut in two). Only name letters
    /// before <paramref name="confirmedWithin"/> count as confirmed (the ore name without its "(ORE)" / "(RAW)" suffix).
    /// </summary>
    public static (int Confirmed, int Contradicted) Agreement(string templateLetters, string name, int? confirmedWithin = null)
    {
        ArgumentNullException.ThrowIfNull(templateLetters);
        ArgumentNullException.ThrowIfNull(name);
        int n = templateLetters.Length, m = name.Length;
        var cost = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) cost[i, 0] = i;
        for (var j = 0; j <= m; j++) cost[0, j] = j;
        for (var i = 1; i <= n; i++)
            for (var j = 1; j <= m; j++)
            {
                var same = templateLetters[i - 1] == '?' || templateLetters[i - 1] == name[j - 1];
                cost[i, j] = Math.Min(Math.Min(cost[i - 1, j] + 1, cost[i, j - 1] + 1), cost[i - 1, j - 1] + (same ? 0 : 1));
            }
        int confirmed = 0, contradicted = 0, a = n, b = m;
        while (a > 0 || b > 0)
        {
            if (a > 0 && b > 0)
            {
                var t = templateLetters[a - 1];
                var same = t == '?' || t == name[b - 1];
                if (cost[a, b] == cost[a - 1, b - 1] + (same ? 0 : 1))
                {
                    if (t != '?') { if (t != name[b - 1]) contradicted++; else if (b - 1 < (confirmedWithin ?? m)) confirmed++; }
                    a--; b--;
                    continue;
                }
            }
            if (a > 0 && cost[a, b] == cost[a - 1, b] + 1)
            {
                if (templateLetters[a - 1] != '?') contradicted++;
                a--;
                continue;
            }
            b--;
        }
        return (confirmed, contradicted);
    }

    /// <summary>A window name must be at least this long (spaces removed) to stand for a whole name.</summary>
    public const int MinWindow = 6;

    /// <summary>
    /// The vocabulary name a clipped name stands for. The panel clips a long name at the quality's column and can show
    /// only part of it ("ANTAINIUM (RAW" for QUANTAINIUM (RAW), "HEPHAESTANITE (F" cut by the quality), so the text is
    /// matched against every stretch of every name: at most one edit from a stretch of one name, every other name at
    /// least <see cref="MinLead"/> edits further, and at least <see cref="MinWindow"/> letters read. Null otherwise.
    /// </summary>
    public static string? MatchWindow(string? text, IReadOnlyDictionary<string, string> vocabulary, out string? why)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        var t = Compact(text ?? "");
        if (t.Length < MinWindow)
        {
            why = $"'{text}' is too short to stand for a clipped name";
            return null;
        }
        var scored = vocabulary.Keys.Select(k => (Key: k, D: WindowDistance(t, k))).OrderBy(x => x.D).ThenBy(x => x.Key.Length).ToList();
        var best = scored[0].D;
        // the same name with and without its suffix both hold a stretch: count names, not suffixes
        string Stem(string k) => k.IndexOf('(') is var i and > 0 ? k[..i] : k;
        var rivals = scored.Where(x => x.D < best + MinLead && Stem(x.Key) != Stem(scored[0].Key)).ToList();
        if (best > 1 || rivals.Count > 0)
        {
            why = $"'{text}' is no clear stretch of one name ({vocabulary[scored[0].Key]} at {best} edits{(rivals.Count > 0 ? $", {vocabulary[rivals[0].Key]} at {rivals[0].D}" : "")})";
            return null;
        }
        // Of one name's forms, the one stretch that fits best; when the text stops before its suffix says RAW or ORE,
        // the bare name (the same ore either way).
        var tied = scored.Where(x => x.D == best).Select(x => x.Key).ToList();
        var stem = Stem(scored[0].Key);
        why = null;
        return tied.Count == 1 ? vocabulary[tied[0]] : vocabulary.TryGetValue(stem, out var bare) ? bare : vocabulary[tied[0]];
    }

    /// <summary>Edits between a text and the closest stretch of a name (a stretch may start and end anywhere in it).</summary>
    public static int WindowDistance(string text, string name)
    {
        var prev = new int[name.Length + 1];
        var cur = new int[name.Length + 1];
        for (var i = 1; i <= text.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= name.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (text[i - 1] == name[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev.Min();
    }

    /// <summary>Levenshtein distance (insert, delete, substitute each 1).</summary>
    public static int Distance(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (previous, current) = (current, previous);
        }
        return previous[b.Length];
    }
}
