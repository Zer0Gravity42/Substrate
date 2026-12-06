using System.Globalization;
using System.Text.RegularExpressions;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.Reader.Panel;

/// <summary>
/// Reads the close-up scan panel by template matching, from frames already normalised to the
/// 2160 px reference height (wrap it in <see cref="Frames.ScaleAwarePanelReader"/>).
/// <list type="bullet">
/// <item>The panel is found by its content (<see cref="PanelLocator"/>: a two-word header line with
/// a long rule under it) and is a panel only when the header reads "SCAN RESULTS" with every letter
/// confident (or, with two readers, when OCR reads it so); otherwise <see cref="Read"/> returns null.</item>
/// <item>HUD scale: measured, not searched. The header's cap height against <see cref="ReferenceCapHeight"/>
/// gives the scale (<see cref="LastScale"/>; the Gatac Hyun draws its panel at about 0.77, the Argo at 0.92-1.0).
/// One locator pass covers scales <see cref="SearchMinScale"/>-<see cref="SearchMaxScale"/>; a panel outside
/// <see cref="MinScale"/>-<see cref="MaxScale"/> (read by templates alone: outside <see cref="TemplateOnlyMinScale"/>-
/// <see cref="TemplateOnlyMaxScale"/>), or partly off-screen (its rule meeting the frame's side, a line
/// it uses touching the frame edge, the frame ending right under its last row), reads Unclear; these gates run before
/// any line is read. Lines are read on at most <see cref="TemplatePingReader.DefaultMaxThreads"/> threads. Template
/// matching is size-free (<see cref="PanelMatcher"/>); away from 0.9-1.1 the wider ladder margin applies.</item>
/// <item>Lines are told apart by what they say: "MASS:", "RESISTANCE:", "INSTABILITY:",
/// "COMPOSITION ... SCU", then the composition rows (percent, name, quality) under it.</item>
/// <item>A panel is read in full or not at all. While the character set lacks any of
/// <see cref="RequiredCharacters"/>, or when the mass, the SCU total or any row has a doubtful
/// glyph or does not have its expected shape, the reading is Unclear: no SCU and no rows (so
/// <see cref="PanelValidator"/> rejects it and the pipeline shows no SCU and raises no alert), with
/// <see cref="PanelReading.MinConfidence"/> the weakest glyph. A glyph is never guessed.</item>
/// <item>A number whose glyphs do not fit it is Unclear, never a clean wrong value: a step of more than
/// <see cref="MaxDigitStep"/> pitches or an over-wide digit inside it, or an edge off its column by more
/// than <see cref="EdgeAlign"/> pitches (mass against the other values' column, percents against the
/// COMPOSITION column, qualities against the other rows' right edge). A digit whose runner-up is a
/// look-alike in the template set (another digit anywhere; a letter in a number) must win by
/// <see cref="PanelMatcher.LookalikeMargin"/>; letters keep the normal margin, names being confined
/// to the closed vocabulary.</item>
/// <item>A mass that does not fit the SCU total (<see cref="PanelValidator.MassFitsScu"/>) is a misread: Unclear.</item>
/// <item>Template-only (v1) row names are matched only against the closed vocabulary (catalog ore names, alone or with
/// "(RAW)" or "(ORE)", the catalog's panel aliases such as "RAW ICE", and "INERT MATERIALS"); a name outside it is kept as read, so the row is
/// unknown and the validator rejects the panel. A partly read name is never snapped to an ore, and a
/// name that another could be misread as through untrained letters (<see cref="UnsafeNames"/>) is Unclear.</item>
/// <item>Resistance and instability are informative only: null when they do not read cleanly (the
/// Argo prints a module-modified resistance in green, which is not panel ink).</item>
/// <item>The badge is read by the fill colour of its box (<see cref="BadgeReader"/>); with two readers its text adds
/// <see cref="Badge.Medium"/>.</item>
/// </list>
/// <para>
/// Two readers (constructed with an OCR source): every number shown (mass, SCU, percents, qualities, resistance,
/// instability) must read the same from the templates and from OCR on its own field, one OCR call per panel
/// (<see cref="OcrPanelText"/>). Commas, white space, the "SCU" suffix and OCR's rendering of '%' (also 'X') are
/// ignored, and OCR's 'ø', 'S' and 'B' in a number are its 0, 5 and 8 (<see cref="OcrDigit"/>; the templates must still read
/// the digits themselves); any other difference is <see cref="ReadersDisagree"/>, no OCR text <see cref="OcrEmpty"/>. Row names come
/// from OCR matched to the vocabulary (<see cref="PanelNames.Match"/>), cross-checked against the template letters:
/// a fully confident template name that is another vocabulary name, or a confident template letter at a position
/// where the OCR name differs, is Unclear. Labels and the header may be recognised by OCR when the templates do not
/// read them. The two-reader constructors take the harvested set and the font-synthesised panel set
/// (<see cref="FontGlyphSynth.Panel"/>, may be empty) apart: while OCR reads, the templates are their union (the
/// untrained-letter guard too); while OCR is unavailable the panel is read by a v1 reader over the harvested set
/// alone, so the reading is exactly v1's (its Unclear reason prefixed with <see cref="OcrUnavailable"/>) and no
/// synthetic template ever decides a value without OCR. The app passes an empty synthetic set (the synthetic set
/// is off until it changes a decision on labelled data: Task 5b measured 0 more correct rows for +28 ms median
/// per panel and about 3 s at start-up).
/// </para>
/// </summary>
public sealed partial class TemplatePanelReader : IPanelReader
{
    /// <summary>The same floor and margins as the ping reader.</summary>
    public const double ConfidenceFloor = TemplatePingReader.ConfidenceFloor;
    public const double AmbiguityMargin = TemplatePingReader.AmbiguityMargin;

    /// <summary>The header text, spaces removed.</summary>
    public const string HeaderText = "SCANRESULTS";

    /// <summary>Header cap height at HUD scale 1.0 on the 2160 px reference (Argo MOLE: 12-13 px measured).</summary>
    public const double ReferenceCapHeight = 13;

    /// <summary>
    /// Panels are read from HUD scale 0.6 to 1.5; outside, Unclear. At the default FOV (85) the Argo draws its panel at
    /// about 1.38 (header cap height 18 px, measured live 2026-12-04).
    /// </summary>
    public const double MinScale = 0.6;
    public const double MaxScale = 1.5;

    /// <summary>
    /// Read by templates alone (no second reader), a panel is read only from HUD scale 0.9 to 1.1, where the harvested
    /// templates were cut (Argo 0.92-1.0); outside, Unclear (final review I2). With two readers the 0.6-1.3 range applies.
    /// </summary>
    public const double TemplateOnlyMinScale = 0.9;
    public const double TemplateOnlyMaxScale = 1.1;

    /// <summary>The locator looks this far beyond the read range, so a panel just outside it reads Unclear rather than vanish.</summary>
    public const double SearchMinScale = 0.45;
    public const double SearchMaxScale = 1.7;

    /// <summary>Header lines whose template reading is within this many edits of SCANRESULTS are shown to OCR to confirm.</summary>
    public const int HeaderOcrEdits = 5;

    /// <summary>Reason: OCR read a number other than the templates' one.</summary>
    public const string ReadersDisagree = "readers disagree";

    /// <summary>Reason: OCR read nothing where the templates read a number.</summary>
    public const string OcrEmpty = "ocr empty";

    /// <summary>
    /// For a HUD font that Windows text recognition cannot read (the Gatac Hyun's: measured 2026-12-04 on 10 labelled
    /// panels, OCR read '710' as 'no', '1111' as '1m' and often nothing, so no Gatac panel ever passed): OCR may abstain.
    /// Its empty or non-numeric text then lets the templates' confident read stand, and a row name the templates read
    /// whole from the vocabulary stands when OCR's name matches nothing. OCR still vetoes any clean number that differs.
    /// Abstaining is allowed only at <see cref="TemplateOnlyMinScale"/>-<see cref="TemplateOnlyMaxScale"/>, where the
    /// templates may read alone. Off by default (the Argo reader keeps both readers agreeing).
    /// </summary>
    public bool OcrMayAbstain { get; init; }

    /// <summary>
    /// A lower floor for the templates while a second reader is there to confirm (null: the strict
    /// <see cref="ConfidenceFloor"/> always). Measured 2026-12-04 on a Gatac panel the templates were not trained on: its
    /// glyphs match their templates at 0.75-0.90 (R 0.77, 8 0.80, 0 0.82), under the 0.85 floor, so every number read
    /// '?' although Windows text recognition read most of them right. At this floor a number counts only when OCR's text
    /// says the very same digits (the look-alike margin is then OCR's to give); when OCR abstains the templates stand
    /// alone and must meet the strict floor and the look-alike margin as before.
    /// </summary>
    public double? OcrConfirmedFloor { get; init; }

    /// <summary>Reason prefix: OCR unavailable, the panel read by templates alone over the harvested set (v1).</summary>
    public const string OcrUnavailable = "ocr unavailable";

    /// <summary>With two readers, at least this share of an OCR-matched name's letters (the ore name, its "(ORE)"/"(RAW)" suffix not counted) must be confirmed by confident template letters (aligned; none may contradict), or the row is Unclear: OCR alone never names an ore.</summary>
    public const double MinNameConfirmed = 0.5;

    /// <summary>The first composition row lies within this many cap heights below the COMPOSITION line (measured 3.9-4.4).</summary>
    public const double FirstRowGap = 6.0;

    /// <summary>Each further row lies within this many cap heights below the previous one (measured 1.5-1.9).</summary>
    public const double NextRowGap = 2.5;

    /// <summary>A gap wider than this many cap heights separates a label from its value (measured: label to value 4-10 H, within a number at most 0.45 H).</summary>
    public const double FieldGap = 0.8;

    /// <summary>When COMPOSITION does not read, the badge is looked for this many cap heights under the rule (measured: badge 9-10 H, COMPOSITION 13-14 H under it).</summary>
    public const double BadgeDepth = 12.5;

    /// <summary>
    /// Every character a panel number can contain. While any has no template no panel is read (any
    /// glyph could be an untrained digit). Letters are guarded per name instead: see
    /// <see cref="UnsafeNames"/>.
    /// </summary>
    public static IReadOnlyList<string> RequiredCharacters { get; } = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "%"];

    private static readonly string[] Labels = ["MASS:", "RESISTANCE:", "INSTABILITY:", "COMPOSITION"];

    /// <summary>
    /// The characters a panel shows, for the font-synthesised panel set (<see cref="FontGlyphSynth.Panel"/>): every
    /// <see cref="RequiredCharacters"/> entry, the header, the labels and every character of the closed vocabulary.
    /// </summary>
    public static string SyntheticCharacters(OreCatalog? catalog = null) =>
        new string(string.Concat(RequiredCharacters).Concat(HeaderText).Concat(string.Concat(Labels)).Concat("SCU")
            .Concat(PanelNames.Vocabulary(catalog ?? OreCatalog.Default).Keys.SelectMany(n => n))
            .Where(c => c != ' ').Distinct().Order().ToArray());

    private readonly PanelMatcher _matcher;
    /// <summary>The matcher over the digit, '.' and '%' templates alone (for the number columns, see <see cref="OcrConfirmedFloor"/>).</summary>
    private readonly Lazy<PanelMatcher> _numeric;
    private readonly ReaderHealth? _health;
    private readonly OreCatalog _catalog;
    private readonly IReadOnlyDictionary<string, string> _vocabulary;
    private readonly IPanelTextSource? _ocr;
    private readonly HashSet<char> _trainedLetters;
    /// <summary>With two readers: the v1 reader over the harvested set alone, which reads every panel while OCR is unavailable.</summary>
    private readonly TemplatePanelReader? _v1;
    private bool _ocrWarned;

    /// <summary>Template-only (v1) reader.</summary>
    public TemplatePanelReader(TemplateSet chars, ReaderHealth? health = null, OreCatalog? catalog = null, string? label = null)
        : this(chars, health, catalog, null, null, label)
    {
    }

    /// <summary>Two readers: templates and Windows OCR (one call per panel, see <see cref="OcrPanelText"/>).</summary>
    /// <param name="harvested">Templates harvested from labelled panels: all that is used while OCR is unavailable (v1).</param>
    /// <param name="synthetic">Font-synthesised panel templates (<see cref="FontGlyphSynth.Panel"/>), used with
    /// <paramref name="harvested"/> only while OCR reads; may be empty (the app's default).</param>
    public TemplatePanelReader(TemplateSet harvested, TemplateSet synthetic, ITextReader ocr, ReaderHealth? health = null, OreCatalog? catalog = null, string? label = null)
        : this(harvested, synthetic, new OcrPanelText(ocr ?? throw new ArgumentNullException(nameof(ocr))), health, catalog, label)
    {
    }

    /// <summary>Two readers: templates and any panel text source (see the <see cref="ITextReader"/> overload).</summary>
    public TemplatePanelReader(TemplateSet harvested, TemplateSet synthetic, IPanelTextSource ocr, ReaderHealth? health = null, OreCatalog? catalog = null, string? label = null)
        : this(Union(harvested, synthetic), health, catalog, ocr ?? throw new ArgumentNullException(nameof(ocr)), new TemplatePanelReader(harvested, null, catalog, label), label)
    {
    }

    private static TemplateSet Union(TemplateSet harvested, TemplateSet synthetic)
    {
        ArgumentNullException.ThrowIfNull(harvested);
        ArgumentNullException.ThrowIfNull(synthetic);
        var union = new TemplateSet();
        foreach (var t in harvested.Templates.Concat(synthetic.Templates)) union.Add(t);
        return union;
    }

    private TemplatePanelReader(TemplateSet chars, ReaderHealth? health, OreCatalog? catalog, IPanelTextSource? ocr, TemplatePanelReader? v1, string? label = null)
    {
        _label = label;
        ArgumentNullException.ThrowIfNull(chars);
        _matcher = new PanelMatcher(chars);
        _matcher.Lookalikes(); // derived once here, not on the first read
        _matcher.Best(new bool[1, 1], out _, out _); // prepares the templates once, before lines are read in parallel
        _numeric = new Lazy<PanelMatcher>(() =>
        {
            var digits = new TemplateSet();
            foreach (var t in chars.Templates.Where(t => t.Name.Length == 1 && NumberChars.Contains(t.Name[0], StringComparison.Ordinal))) digits.Add(t);
            var matcher = new PanelMatcher(digits);
            matcher.Best(new bool[1, 1], out _, out _);
            return matcher;
        }, LazyThreadSafetyMode.ExecutionAndPublication);
        _health = health;
        _catalog = catalog ?? OreCatalog.Default;
        _ocr = ocr;
        _v1 = v1;
        _vocabulary = PanelNames.Vocabulary(_catalog);
        var trained = chars.TrainedNames;
        _trainedLetters = trained.Where(t => t.Length == 1).Select(t => t[0]).ToHashSet();
        MissingCharacters = RequiredCharacters.Where(c => !trained.Contains(c)).ToList();
        UntrainedLetters = _vocabulary.Keys.SelectMany(n => n).Distinct().Select(c => c.ToString())
            .Where(c => !trained.Contains(c)).Order(StringComparer.Ordinal).ToList();
        UnsafeNames = FindUnsafe(_vocabulary.Keys.ToList(), trained);
        // The digit warning is recorded last: it is the one that stops every panel.
        if (LetterWarning is { } letters) health?.RecordWarning(letters);
        if (_ocr is { Available: false }) RecordOcrWarning();
        if (IncompleteWarning is { } warning) health?.RecordWarning(warning);
    }

    /// <summary>The template matcher (shared with the shape reader, which reads its fields with it).</summary>
    internal PanelMatcher Matcher => _matcher;

    /// <summary>The closed vocabulary of row names (spaces removed, to the name as printed).</summary>
    internal IReadOnlyDictionary<string, string> NameVocabulary => _vocabulary;

    /// <summary>Whether a letter has a harvested template.</summary>
    internal bool IsTrainedLetter(char c) => _trainedLetters.Contains(c);

    /// <summary>Whether this reader was built with a second (OCR) reader.</summary>
    public bool TwoReaders => _ocr is not null;

    /// <summary>
    /// With two readers and OCR unavailable: why, and that panels fall back to v1 (templates alone, the harvested set
    /// only). Null when OCR is available or the reader is template-only.
    /// </summary>
    public string? OcrWarning => _ocr is { Available: false } ocr
        ? $"panel OCR unavailable ({ocr.Warning ?? "no reason given"}): panels are read by templates alone (v1 rules)"
        : null;

    /// <summary>
    /// Records <see cref="OcrWarning"/> to the health once (at construction, or on the first read after OCR went away),
    /// with the harvested set's own letter and character warnings where they differ from the union's.
    /// </summary>
    private void RecordOcrWarning()
    {
        _ocrWarned = true;
        if (_health is null) return;
        if (_v1?.LetterWarning is { } letters && letters != LetterWarning) _health.RecordWarning(letters);
        if (OcrWarning is { } warning) _health.RecordWarning(warning);
        if (_v1?.IncompleteWarning is { } missing && missing != IncompleteWarning) _health.RecordWarning(missing);
    }

    /// <summary>
    /// Vocabulary names (spaces removed) that another vocabulary name could be misread as through its
    /// untrained letters: every untrained letter of the other name replaced by one or two trained
    /// characters (an untrained glyph can only read as trained characters, perhaps cut in two), the
    /// rest unchanged. A row read as one of these is Unclear, since the glyphs could not tell them apart.
    /// So an untrained letter may appear in a name only while no vocabulary name is reachable from it.
    /// </summary>
    public IReadOnlySet<string> UnsafeNames { get; }

    /// <summary>
    /// The characters of the vocabulary names (ore names, "(RAW)", "(ORE)", "INERT MATERIALS") with no
    /// template. A name holding one never reads (its glyph reads '?' or as another letter, giving a
    /// name the validator rejects, or an <see cref="UnsafeNames"/> name, which reads Unclear).
    /// </summary>
    public IReadOnlyList<string> UntrainedLetters { get; }

    /// <summary>"panel letter set incomplete: missing ...", or null when every vocabulary letter is trained.</summary>
    public string? LetterWarning => UntrainedLetters.Count == 0 ? null
        : $"{(_label is null ? "panel" : _label + " panel")} letter set incomplete: missing {string.Join(" ", UntrainedLetters)} (ore names with them cannot be read)";

    /// <summary>Which panel reader this is (Argo, Gatac), put first in its warnings so two readers' lines differ; null for one reader.</summary>
    private readonly string? _label;

    /// <summary>Digits, '.' or '%' with no template; while any is missing every panel reads Unclear.</summary>
    public IReadOnlyList<string> MissingCharacters { get; }

    /// <summary>"panel character set incomplete: missing ...", or null when complete.</summary>
    public string? IncompleteWarning => MissingCharacters.Count == 0 ? null
        : $"panel character set incomplete: missing {string.Join(" ", MissingCharacters)}";

    /// <summary>Debug: the lines of the last panel read, as read.</summary>
    public IReadOnlyList<PanelLineRead> LastLines { get; private set; } = [];

    /// <summary>Debug: why the last panel read Unclear, or null.</summary>
    public string? LastUnclearReason { get; private set; }

    /// <summary>The HUD scale measured on the last panel found (header cap height / <see cref="ReferenceCapHeight"/>), 0 when none.</summary>
    public double LastScale { get; private set; }

    /// <summary>Debug: what OCR read for each item of the last panel, or empty.</summary>
    public IReadOnlyList<string> LastOcr { get; private set; } = [];

    public PanelReading? Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        LastLines = [];
        LastUnclearReason = null;
        LastScale = 0;
        LastOcr = [];
        if (_ocr is { Available: false })
        {
            // v1 exactly: templates alone, the harvested set only.
            if (!_ocrWarned) RecordOcrWarning();
            var v1 = _v1!.Read(f);
            LastLines = _v1.LastLines;
            LastScale = _v1.LastScale;
            LastUnclearReason = _v1.LastUnclearReason is { } why ? $"{OcrUnavailable}, read by templates alone (v1): {why}" : null;
            return v1;
        }
        var analysis = PanelLocator.Analyse(f);
        foreach (var layout in PanelLocator.Find(analysis, SearchMinScale * ReferenceCapHeight, SearchMaxScale * ReferenceCapHeight))
        {
            var scale = layout.GlyphHeight / ReferenceCapHeight;
            var margin = scale is >= 0.9 and <= 1.1 ? AmbiguityMargin : TemplatePingReader.LadderAmbiguityMargin;
            var text = new PanelText(_matcher, _ocr is not null && OcrConfirmedFloor is { } confirmed ? Math.Min(confirmed, ConfidenceFloor) : ConfidenceFloor, margin);
            var header = text.Read(layout.Header);
            var byTemplates = header.AllConfident && header.Compact == HeaderText;
            var ocrMayConfirm = !byTemplates && _ocr is not null && PanelNames.Distance(header.Compact, HeaderText) <= HeaderOcrEdits;
            if (!byTemplates && !ocrMayConfirm) continue;
            LastScale = scale;
            if (ReadPanel(f, layout, text, header, scale, byTemplates) is { } reading) return reading;
        }
        return null;
    }

    /// <summary>A panel line's fields by its ink: piece runs split at gaps over <see cref="FieldGap"/> cap heights, as column ranges.</summary>
    public static List<(int X0, int X1)> GeometricFields(PanelLine line)
    {
        var fields = new List<(int X0, int X1)>();
        foreach (var g in line.Glyphs)
        {
            var x0 = g.Bounds.X;
            var x1 = g.Bounds.X + g.Bounds.Width - 1;
            if (fields.Count > 0 && x0 - fields[^1].X1 - 1 <= FieldGap * line.Height)
                fields[^1] = (fields[^1].X0, Math.Max(fields[^1].X1, x1));
            else
                fields.Add((x0, x1));
        }
        return fields;
    }

    private static bool Touches(Frame f, PanelLine line) => line.Glyphs.Any(g =>
        g.Bounds.X <= 0 || g.Bounds.Y <= 0 || g.Bounds.X + g.Bounds.Width >= f.Width || g.Bounds.Y + g.Bounds.Height >= f.Height);

    /// <summary>Test seam: called on each line thread as it starts reading a line (concurrency and priority checks).</summary>
    internal Action? LineReadStarted { get; set; }

    /// <summary>
    /// Why a found panel is refused before any of its lines is read, or null: a HUD scale outside
    /// <see cref="MinScale"/>-<see cref="MaxScale"/>, or (templates alone) outside
    /// <see cref="TemplateOnlyMinScale"/>-<see cref="TemplateOnlyMaxScale"/>; or its rule or header at the frame edge.
    /// </summary>
    private string? GateBeforeReading(Frame f, PanelLayout layout, double scale)
    {
        var h = layout.GlyphHeight;
        if (scale < MinScale || scale > MaxScale)
            return $"HUD scale {scale:0.00} (header cap height {h} px) is outside {MinScale}-{MaxScale}";
        if (_ocr is null && (scale < TemplateOnlyMinScale || scale > TemplateOnlyMaxScale))
            return $"HUD scale {scale:0.00} (header cap height {h} px) is outside {TemplateOnlyMinScale}-{TemplateOnlyMaxScale}, where templates alone may read (no second reader)";
        if (layout.Rule.X <= 1 || layout.Rule.X + layout.Rule.Width >= f.Width - 1 || Touches(f, layout.Header))
            return "panel partly off-screen: its header or rule meets the frame edge";
        return null;
    }

    private PanelReading? ReadPanel(Frame f, PanelLayout layout, PanelText text, PanelLineRead header, double scale, bool headerByTemplates)
    {
        var h = layout.GlyphHeight;
        // OCR unavailable never gets here (Read hands the panel to the v1 reader); should it go away mid-read, its call
        // fails or reads nothing, and every number is Unclear.
        var twoReaders = _ocr is not null;
        var mayAbstain = twoReaders && OcrMayAbstain && scale >= TemplateOnlyMinScale && scale <= TemplateOnlyMaxScale;
        // Templates read at a floor under the strict one: a number then stands only on OCR's agreement (see OcrConfirmedFloor).
        var confirmedByOcr = twoReaders && OcrConfirmedFloor is not null;

        // Gates that need no reading (the scale and the panel's own edges) come first, so a refused panel never pays for
        // the line read. Its badge is looked for BadgeDepth cap heights under the rule (no COMPOSITION line was read).
        if (GateBeforeReading(f, layout, scale) is { } refused)
        {
            LastLines = [header];
            if (!headerByTemplates) return null;
            LastUnclearReason = refused;
            var (gateBadge, gateBadgeBounds) = BadgeReader.Read(f, layout.Rule.X, layout.Rule.X + layout.Rule.Width, layout.Rule.Y + 2,
                layout.Rule.Y + (int)Math.Round(BadgeDepth * h), h);
            return new PanelReading(layout.Bounds, null, null, null, gateBadge, gateBadgeBounds, null, [], header.MinScore);
        }

        // Lines are independent: read them in parallel (template matching dominates the panel read time), on at most the
        // readers' thread cap and at the readers' priority, so a panel read never takes every core from the game.
        var lines = layout.Lines.AsParallel().AsOrdered()
            .WithDegreeOfParallelism(TemplatePingReader.DefaultMaxThreads)
            .Select(line =>
            {
                using var lowered = ReaderThreads.Lowered();
                LineReadStarted?.Invoke();
                return text.Read(line);
            })
            .ToList();
        LastLines = [header, .. lines];

        // A labelled line is one whose first field reads as the label; its value is the next one to three
        // fields that together read as the value's shape. Anything further along the line (HUD art or
        // scenery inside the panel box) is not part of the value. Every character used must be confident.
        PanelLineRead? Find(string label) => lines.FirstOrDefault(l => l.Fields(FieldGap) is [var first, ..]
            && first.All(c => !c.IsDoubtful) && string.Concat(first.Select(c => c.Char)) == label);
        var labelled = Labels.ToDictionary(l => l, Find);
        var byTemplates = labelled.Values.OfType<PanelLineRead>().ToHashSet();

        // Badge: by colour alone, across the rule, from under the rule down to the COMPOSITION line (or, when
        // that does not read, <see cref="BadgeDepth"/> cap heights), so it does not depend on reading text.
        var badgeTo = labelled["COMPOSITION"]?.Line.Top ?? layout.Rule.Y + (int)Math.Round(BadgeDepth * h);
        var (badge, badgeBounds) = BadgeReader.Read(f, layout.Rule.X, layout.Rule.X + layout.Rule.Width, layout.Rule.Y + 2, badgeTo, h);

        double? resistancePct = null, instabilityValue = null;
        PanelReading Unclear(string reason, double minScore)
        {
            LastUnclearReason = reason;
            return new PanelReading(layout.Bounds, null, resistancePct, instabilityValue, badge, badgeBounds, null, [], minScore);
        }

        // The second reader: every field of every line (and the header when the templates did not read it, and the
        // badge box) in one call.
        var fields = layout.Lines.Select(GeometricFields).ToList();
        var ocrFields = new List<string[]>();
        if (twoReaders)
        {
            var items = new List<PanelOcrItem>();
            if (!headerByTemplates) items.Add(new PanelOcrItem(layout.Header.Bounds));
            for (var i = 0; i < layout.Lines.Count; i++)
                foreach (var (x0, x1) in fields[i])
                    items.Add(new PanelOcrItem(new PixelRect(x0, layout.Lines[i].Bounds.Y, x1 - x0 + 1, layout.Lines[i].Bounds.Height)));
            if (badge != Badge.Unknown) items.Add(new PanelOcrItem(badgeBounds, KeepColour: true));
            IReadOnlyList<string> texts;
            try
            {
                texts = _ocr!.Read(f, items);
            }
            catch (Exception)
            {
                texts = [];
            }
            if (texts.Count != items.Count) texts = items.Select(_ => "").ToList();
            LastOcr = texts;
            var k = 0;
            if (!headerByTemplates && PanelNames.Compact(texts[k++]) != HeaderText) return null;
            for (var i = 0; i < layout.Lines.Count; i++)
            {
                ocrFields.Add(texts.Skip(k).Take(fields[i].Count).ToArray());
                k += fields[i].Count;
            }
            if (badge != Badge.Unknown) badge = BadgeReader.WithText(badge, texts[k]);

            // Labels the templates did not read, recognised by OCR (within one edit, unique among the labels).
            foreach (var label in Labels.Where(l => labelled[l] is null))
            {
                for (var i = 0; i < lines.Count; i++)
                {
                    if (labelled.Values.Contains(lines[i]) || ocrFields[i].Length == 0) continue;
                    var said = PanelNames.Compact(ocrFields[i][0]);
                    var distances = Labels.Select(l => PanelNames.Distance(said, l)).ToList();
                    var best = distances.Min();
                    if (best <= 1 && distances.Count(d => d == best) == 1 && Labels[distances.IndexOf(best)] == label)
                    {
                        labelled[label] = lines[i];
                        break;
                    }
                }
            }
        }
        else if (!headerByTemplates)
        {
            return null;
        }

        // The value columns of MASS, RESISTANCE and INSTABILITY hold numbers only, so a digit there never competes with a
        // look-alike letter (a 1 against an I, a 5 against an S, an 8 against a B): re-read from digit templates alone.
        // Only with OCR to confirm (a clean number is OCR's to agree with; OCR abstaining sends it back to the strict checks).
        if (confirmedByOcr)
        {
            var numericMargin = scale is >= 0.9 and <= 1.1 ? AmbiguityMargin : TemplatePingReader.LadderAmbiguityMargin;
            var numeric = new PanelText(_numeric.Value, OcrConfirmedFloor!.Value, numericMargin);
            foreach (var label in new[] { "MASS:", "RESISTANCE:", "INSTABILITY:" })
            {
                if (labelled[label] is not { } labelledLine) continue;
                var at = lines.IndexOf(labelledLine);
                if (at < 0 || fields[at].Count < 2) continue;
                var valueLeft = fields[at][1].X0;
                var swapped = numeric.Read(labelledLine.Line).Chars.Where(c => Left(c) >= valueLeft);
                var hybrid = new PanelLineRead(labelledLine.Line, [.. labelledLine.Chars.Where(c => Left(c) < valueLeft), .. swapped]);
                lines[at] = hybrid;
                labelled[label] = hybrid;
                if (byTemplates.Remove(labelledLine)) byTemplates.Add(hybrid);
            }
            LastLines = [header, .. lines];
        }

        var mass = labelled["MASS:"];
        var resistance = labelled["RESISTANCE:"];
        var instability = labelled["INSTABILITY:"];
        var composition = labelled["COMPOSITION"];
        var min = header.MinScore;
        // A value line cut by the frame edge may have lost digits at its end: Unclear, like a cut row.
        foreach (var (name, line) in new[] { ("MASS", mass), ("RESISTANCE", resistance), ("INSTABILITY", instability) })
            if (line is not null && Touches(f, line.Line))
                return Unclear($"panel partly off-screen: the {name} line meets the frame edge", min);

        // The geometric field (index into fields[line]) holding a character of a line, or -1.
        int FieldOf(PanelLineRead line, PanelChar c)
        {
            var i = lines.IndexOf(line);
            var x = Left(c);
            return i < 0 ? -1 : fields[i].FindIndex(r => x >= r.X0 && x <= r.X1);
        }

        // A number the templates read, checked by the second reader (null: accepted).
        string? Second(string templateText, string suffix, Func<string?> ocrText)
        {
            if (!twoReaders) return null;
            var said = ocrText();
            return Disagreement(templateText, said, suffix, mayAbstain) is { } why ? $"{why} (templates '{templateText}', OCR '{said}')" : null;
        }

        (double? Value, double Min, string? Why) Checked(PanelLineRead? line, Regex shape, string suffix, Spacing s)
        {
            var (value, valueMin, why, run) = Value(line, shape, suffix, s, line is not null && byTemplates.Contains(line), lookalikes: !confirmedByOcr);
            if (value is null || line is null) return (value, valueMin, why);
            var i = lines.IndexOf(line);
            string? OcrOf() => FieldOf(line, run[0]) is var fi and >= 0 && i < ocrFields.Count ? ocrFields[i][fi] : null;
            // OCR abstaining leaves the templates alone: the strict floor and the look-alike margin apply as before.
            if (confirmedByOcr && OcrAbstains(OcrOf(), suffix, run[^1].Char == '%') && Standalone(run, s) is { } alone)
                return (null, valueMin, alone);
            var said = Second(string.Concat(run.Select(c => c.Char)), suffix, OcrOf);
            // OCR missing glyphs of a number the templates read at the strict floor (measured: 22.70 as 2.70, 325 as 33) is no disagreement.
            if (said is not null && confirmedByOcr && mayAbstain && OcrLostGlyphs(string.Concat(run.Select(c => c.Char)), OcrOf(), suffix) && Standalone(run, s) is null)
                said = null;
            return said is null ? (value, valueMin, null) : (null, valueMin, ": " + said);
        }

        var spacing = new Spacing(lines, h, _matcher);
        resistancePct = Checked(resistance, ResistanceShape(), "", spacing).Value;
        instabilityValue = Checked(instability, DecimalShape(), "", spacing).Value;

        if (MissingCharacters.Count > 0) return Unclear(IncompleteWarning!, 0);

        if (mass is null) return Unclear("no MASS line read", Math.Min(min, lines.Select(l => l.MinScore).DefaultIfEmpty(0).Min()));
        var (massKg, massMin, massWhy) = Checked(mass, IntegerShape(), "", spacing);
        min = Math.Min(min, massMin);
        if (massKg is null) return Unclear($"mass reads '{mass.Spaced}'{massWhy}", min);
        // The values of MASS, RESISTANCE and INSTABILITY start at one column: a mass starting a pitch
        // late has lost its first digit. Resistance and instability glyphs mark the column even when
        // they do not read (the Argo draws a modified resistance in green).
        var column = new[] { resistance, instability }.Select(ValueStart).OfType<int>().ToList();
        if (column.Count == 0) return Unclear($"mass reads '{mass.Spaced}': no other value to check its column against", min);
        var massStart = ValueStart(mass)!.Value;
        if (column.Min(c => Math.Abs(massStart - c)) > EdgeAlign * spacing.Pitch)
            return Unclear($"mass reads '{mass.Spaced}': it starts at {massStart}, the value column at {string.Join("/", column)} (a first digit lost?)", min);

        if (composition is null) return Unclear("no COMPOSITION line read", Math.Min(min, lines.Select(l => l.MinScore).DefaultIfEmpty(0).Min()));
        var (scu, scuMin, scuWhy) = Checked(composition, DecimalShape(), "SCU", spacing);
        min = Math.Min(min, scuMin);
        if (scu is not { } totalScu) return Unclear($"composition reads '{composition.Spaced}'{scuWhy}", min);
        if (Touches(f, composition.Line)) return Unclear("panel partly off-screen: the COMPOSITION line meets the frame edge", min);
        if (!PanelValidator.MassFitsScu(massKg.Value, totalScu))
            return Unclear($"mass {massKg:0} kg does not fit {totalScu:0.00} SCU ({massKg / totalScu:0} kg per SCU, plausible {PanelValidator.MinKgPerScu}-{PanelValidator.MaxKgPerScu}): a misread", min);

        var rows = new List<CompositionRow>();
        var edges = new List<(int PercentLeft, int QualityRight, string Text)>();
        var previous = composition.Line;
        foreach (var line in lines.SkipWhile(l => l != composition).Skip(1))
        {
            var gap = (line.Line.Top - previous.Top) / (double)h;
            if (gap > (previous == composition.Line ? FirstRowGap : NextRowGap)) break;
            previous = line.Line;
            var n = rows.Count + 1;
            if (Touches(f, line.Line)) return Unclear($"panel partly off-screen: row {n} meets the frame edge", min);
            var row = twoReaders
                ? RowByTwoReaders(line, n, ocrFields[lines.IndexOf(line)], c => FieldOf(line, c), spacing, mayAbstain, confirmedByOcr)
                : RowByTemplates(line, n, spacing);
            min = Math.Min(min, row.Min);
            if (row.Why is not null) return Unclear(row.Why, min);
            rows.Add(row.Row!);
            edges.Add((row.PercentLeft, row.QualityRight, line.Spaced));
        }
        if (rows.Count == 0) return Unclear("no composition rows", min);
        if (f.Height - 1 - previous.Bottom < NextRowGap * h)
            return Unclear("panel partly off-screen: the frame ends under its last row (more rows may follow)", min);

        // Percents start at the COMPOSITION label's column and qualities end at one right-aligned column:
        // a percent starting a pitch late lost its first digit, a quality ending a pitch early its last.
        var compositionLeft = Left(composition.Chars[0]);
        for (var k = 0; k < edges.Count; k++)
        {
            var others = edges.Where((_, j) => j != k).ToList();
            var percentColumn = Median([compositionLeft, .. others.Select(e => e.PercentLeft)]);
            if (Math.Abs(edges[k].PercentLeft - percentColumn) > EdgeAlign * spacing.Pitch)
                return Unclear($"row {k + 1} reads '{edges[k].Text}': its percent starts at {edges[k].PercentLeft}, the percent column at {percentColumn:0} (a first digit lost?)", min);
            if (others.Count == 0)
                return Unclear($"row {k + 1} reads '{edges[k].Text}': one row only, no quality column to check it against", min);
            var qualityColumn = Median(others.Select(e => e.QualityRight).ToList());
            if (Math.Abs(edges[k].QualityRight - qualityColumn) > EdgeAlign * spacing.Pitch)
                return Unclear($"row {k + 1} reads '{edges[k].Text}': its quality ends at {edges[k].QualityRight}, the quality column at {qualityColumn:0} (a last digit lost?)", min);
        }

        return new PanelReading(layout.Bounds, massKg, resistancePct, instabilityValue, badge, badgeBounds, totalScu, rows, min);
    }

    internal sealed record RowRead(CompositionRow? Row, double Min, string? Why, int PercentLeft = 0, int QualityRight = 0);

    /// <summary>
    /// The v1 row: the whole line confident, percent, a vocabulary name and quality by templates alone.
    /// </summary>
    internal RowRead RowByTemplates(PanelLineRead line, int n, Spacing spacing)
    {
        var m = RowShape().Match(line.Compact);
        if (!line.AllConfident || !m.Success) return new RowRead(null, line.MinScore, $"row {n} reads '{line.Spaced}'");
        // Percent (with its '%') and quality: one glyph per pitch, so a lost glyph is never a clean wrong value.
        var spacingWhy = spacing.Check(line.Chars.Skip(m.Groups[1].Index).Take(m.Groups[1].Length + 1).ToList())
            ?? spacing.Check(line.Chars.Skip(m.Groups[3].Index).Take(m.Groups[3].Length).ToList());
        if (spacingWhy is not null) return new RowRead(null, line.MinScore, $"row {n} reads '{line.Spaced}'{spacingWhy}");
        var percent = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (UnsafeNames.Contains(m.Groups[2].Value))
            return new RowRead(null, line.MinScore, $"row {n} name '{m.Groups[2].Value}' could be another ore with an untrained letter");
        var name = NameAsPrinted(line, m.Groups[2].Index, m.Groups[2].Length);
        var quality = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        var bounds = Union(line.Chars.Select(c => c.Pixels));
        return new RowRead(new CompositionRow(percent, name, quality, bounds), line.MinScore, null,
            Left(line.Chars[0]), Right(line.Chars[m.Groups[3].Index + m.Groups[3].Length - 1]));
    }

    /// <summary>
    /// The two-reader row. Templates: the percent from the line's start through its '%', the quality as the line's last
    /// field, every glyph of both confident and of their shape; OCR on the same fields must say the same numbers. The
    /// name lies between: OCR's text there (the rest of the percent's field and the fields up to the quality's) matched
    /// to the vocabulary, and not contradicted by the template letters that read.
    /// </summary>
    private RowRead RowByTwoReaders(PanelLineRead line, int n, string[] ocr, Func<PanelChar, int> fieldOf, Spacing spacing, bool mayAbstain = false, bool confirmedByOcr = false)
    {
        var chars = line.Chars;
        var sign = -1;
        for (var i = 0; i < chars.Count && i < 8; i++)
            if (chars[i].Char == '%') { sign = i; break; }
        var lastField = ocr.Length - 1;
        if (sign < 0 || lastField < 1) return new RowRead(null, line.MinScore, $"row {n} reads '{line.Spaced}'");
        var percentChars = chars.Take(sign + 1).ToList();
        var qualityChars = chars.Where(c => fieldOf(c) == lastField).ToList();
        var nameChars = chars.Skip(sign + 1).Where(c => fieldOf(c) != lastField).ToList();
        var percentField = fieldOf(percentChars[0]);
        if (qualityChars.Count == 0 || nameChars.Count == 0 || percentField < 0 || percentField == lastField || percentChars.Any(c => fieldOf(c) != percentField))
            return new RowRead(null, line.MinScore, $"row {n} reads '{line.Spaced}'");
        var used = percentChars.Concat(qualityChars).ToList();
        var min = used.Min(c => c.Score);
        var percentText = string.Concat(percentChars.Select(c => c.Char));
        var qualityText = string.Concat(qualityChars.Select(c => c.Char));
        var pm = PercentShape().Match(percentText);
        if (!pm.Success || !QualityShape().IsMatch(qualityText) || used.Any(c => c.IsDoubtful))
            return new RowRead(null, min, $"row {n} reads '{line.Spaced}'");
        if ((spacing.Check(percentChars, !confirmedByOcr) ?? spacing.Check(qualityChars, !confirmedByOcr)) is { } spacingWhy)
            return new RowRead(null, min, $"row {n} reads '{line.Spaced}'{spacingWhy}");

        // OCR: the percent's field starts with the percent.
        var tokens = ocr[percentField].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var percentOcr = tokens.Length > 0 ? tokens[0] : "";
        if (confirmedByOcr && OcrAbstains(percentOcr, "", true) && Standalone(percentChars, spacing) is { } pAlone)
            return new RowRead(null, min, $"row {n} percent{pAlone}");
        // Inert materials always have quality 0, so a lone 0 (OCR cannot read a single glyph) is checked against the name below.
        var qualityAlone = confirmedByOcr && OcrAbstains(ocr[lastField], "", false) ? Standalone(qualityChars, spacing) : null;
        if (Disagreement(percentText, percentOcr, "", mayAbstain) is { } pWhy
            && !(confirmedByOcr && mayAbstain && OcrLostGlyphs(percentText, percentOcr, "") && Standalone(percentChars, spacing) is null))
            return new RowRead(null, min, $"row {n} percent: {pWhy} (templates '{percentText}', OCR '{percentOcr}')");
        if (Disagreement(qualityText, ocr[lastField], "", mayAbstain) is { } qWhy
            && !(confirmedByOcr && mayAbstain && OcrLostGlyphs(qualityText, ocr[lastField], "") && Standalone(qualityChars, spacing) is null))
            return new RowRead(null, min, $"row {n} quality: {qWhy} (templates '{qualityText}', OCR '{ocr[lastField]}')");

        var ocrName = string.Join(" ", tokens.Skip(1).Concat(ocr.Skip(percentField + 1).Take(lastField - percentField - 1)));
        // The template letters ('?' where doubtful) may only break OCR's exact tie or confirm OCR's best, never overrule it.
        var templateName = string.Concat(nameChars.Select(c => c.Char));
        var printed = PanelNames.Match(ocrName, _vocabulary, out var nameWhy, templateName, c => _trainedLetters.Contains(c));
        // OCR abstaining on the name: the templates' own name stands when every letter is confident and it is in the vocabulary.
        if (printed is null && mayAbstain && nameChars.All(c => !c.IsDoubtful && c.Score >= ConfidenceFloor) && _vocabulary.TryGetValue(templateName, out var abstained))
            printed = abstained;
        if (printed is null)
            return new RowRead(null, min, $"row {n} name: {nameWhy}");
        var printedCompact = PanelNames.Compact(printed);
        if (qualityAlone is not null && !(qualityText == "0" && printedCompact == "INERTMATERIALS"))
            return new RowRead(null, min, $"row {n} quality{qualityAlone}");

        // A name another could be misread as through untrained letters: the template letters could not tell them apart.
        if (UnsafeNames.Contains(printedCompact))
            return new RowRead(null, min, $"row {n} name: {printed} could be another ore with an untrained letter");

        // Two readers for the name too: enough confident template letters must confirm OCR's name, and none contradict it.
        if (nameChars.All(c => !c.IsDoubtful) && _vocabulary.TryGetValue(templateName, out var templatePrinted) && templateName != printedCompact)
            return new RowRead(null, min, $"row {n} name: OCR reads {printed} but the template letters read {templatePrinted}");
        var baseLength = printedCompact.IndexOf('(') is var open and > 0 ? open : printedCompact.Length;
        var (confirmed, contradicted) = PanelNames.Agreement(templateName, printedCompact, baseLength);
        if (contradicted > 0)
            return new RowRead(null, min, $"row {n} name: OCR reads {printed} but the template letters read '{templateName}'");
        var needed = (int)Math.Ceiling(MinNameConfirmed * baseLength);
        if (confirmed < needed)
            return new RowRead(null, min, $"row {n} name: only {confirmed} of the {baseLength} name letters of {printed} confirmed by the template letters '{templateName}' (need {needed})");

        var percent = double.Parse(pm.Groups[1].Value, CultureInfo.InvariantCulture);
        var quality = int.Parse(qualityText, CultureInfo.InvariantCulture);
        var bounds = Union(chars.Select(c => c.Pixels));
        return new RowRead(new CompositionRow(percent, printed, quality, bounds), min, null, Left(chars[0]), Right(qualityChars[^1]));
    }

    /// <summary>
    /// Null when OCR's text says the templates' number, else <see cref="ReadersDisagree"/> or <see cref="OcrEmpty"/>.
    /// Commas and white space are ignored; a trailing <paramref name="suffix"/> (any case) and, for a percent (template
    /// text ending in '%'), one trailing '%', 'X' or 'x' (OCR's percent sign) are dropped; the rest must equal the
    /// template text without its '%' exactly, after OCR's measured confusables in this font are mapped in OCR's text
    /// (<see cref="OcrDigit"/>: 'ø' to 0, 'S' to 5, 'B' to 8; user ruling, Task 6c). The mapping is per character, on OCR's
    /// side only, after the suffix and '%' are dropped, and only here (numbers): row names never pass through it. The
    /// template text is compared as read, so the templates must still read every digit themselves.
    /// </summary>
    /// <param name="mayAbstain">OCR's empty text, or text that is not a number (any character but digits and '.'), is an
    /// abstention, not a disagreement (see <see cref="OcrMayAbstain"/>).</param>
    public static string? Disagreement(string templateText, string? ocrText, string suffix, bool mayAbstain = false)
    {
        ArgumentNullException.ThrowIfNull(templateText);
        ArgumentNullException.ThrowIfNull(suffix);
        var o = string.Concat((ocrText ?? "").Where(c => c != ',' && !char.IsWhiteSpace(c)));
        if (o.Length == 0) return mayAbstain ? null : OcrEmpty;
        if (suffix.Length > 0 && o.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) o = o[..^suffix.Length];
        var percent = templateText.EndsWith('%');
        if (percent && o.Length > 0 && o[^1] is '%' or 'X' or 'x') o = o[..^1];
        o = string.Concat(o.Select(OcrDigit));
        if (mayAbstain && (o.Length == 0 || o.Any(c => !char.IsAsciiDigit(c) && c != '.'))) return null;
        return o == (percent ? templateText[..^1] : templateText) ? null : ReadersDisagree;
    }

    /// <summary>
    /// Whether OCR's text for a number abstains (empty, or not a number: any character but digits and '.' once the suffix,
    /// a percent sign and OCR's measured confusables are put aside): the same test <see cref="Disagreement"/> applies.
    /// </summary>
    internal static bool OcrAbstains(string? ocrText, string suffix, bool percent)
    {
        var o = string.Concat((ocrText ?? "").Where(c => c != ',' && !char.IsWhiteSpace(c)));
        if (o.Length == 0) return true;
        if (suffix.Length > 0 && o.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) o = o[..^suffix.Length];
        if (percent && o.Length > 0 && o[^1] is '%' or 'X' or 'x') o = o[..^1];
        o = string.Concat(o.Select(OcrDigit));
        return o.Length == 0 || o.Any(c => !char.IsAsciiDigit(c) && c != '.');
    }

    /// <summary>
    /// Whether OCR's number is the templates' with glyphs missing: after the same clean-up as <see cref="Disagreement"/>, a proper
    /// subsequence of it (OCR measured on the Gatac font: 22.70 as 2.70, 325 as 33). Dropping glyphs is OCR's usual fault, so
    /// when the templates meet the strict floor (and the column checks) it does not overrule them.
    /// </summary>
    internal static bool OcrLostGlyphs(string templateText, string? ocrText, string suffix)
    {
        var percent = templateText.EndsWith('%');
        var o = string.Concat((ocrText ?? "").Where(c => c != ',' && !char.IsWhiteSpace(c)));
        if (suffix.Length > 0 && o.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) o = o[..^suffix.Length];
        if (percent && o.Length > 0 && o[^1] is '%' or 'X' or 'x') o = o[..^1];
        o = string.Concat(o.Select(OcrDigit));
        var t = percent ? templateText[..^1] : templateText;
        if (o.Length == 0 || o.Length >= t.Length || o.Any(c => !char.IsAsciiDigit(c) && c != '.')) return false;
        var next = 0;
        foreach (var c in t)
            if (next < o.Length && c == o[next]) next++;
        return next == o.Length;
    }

    /// <summary>
    /// A number the templates read alone, OCR having abstained, at the floor under which they read for OCR to confirm:
    /// every glyph must meet the strict <see cref="ConfidenceFloor"/> and the look-alike margin. Null when it does, else why not.
    /// </summary>
    private static string? Standalone(IReadOnlyList<PanelChar> number, Spacing spacing) =>
        number.FirstOrDefault(c => c.Score < ConfidenceFloor) is { } weak
            ? $": '{weak.Char}' matches at {weak.Score:0.00}, under {ConfidenceFloor}, and OCR cannot confirm it"
            : spacing.Check(number);

    /// <summary>
    /// OCR's character in a panel number as the digit it stands for: 'ø' (U+00F8, the HUD font's slashed zero) is 0, 'S'
    /// is 5 and 'B' is 8 (measured on the Argo panels, Task 5b). Every other character is itself (so 'Ø', 'o', 'O', 's',
    /// 'b' and any other letter still disagree with a digit).
    /// </summary>
    public static char OcrDigit(char c) => c switch
    {
        'ø' => '0',
        'S' => '5',
        'B' => '8',
        _ => c,
    };

    /// <summary>
    /// The name as printed, with its word gaps, when it is in the closed vocabulary (spaces ignored for
    /// the match); otherwise the characters read, unchanged, which the validator rejects as unknown.
    /// </summary>
    private string NameAsPrinted(PanelLineRead line, int start, int length)
    {
        var chars = line.Chars.Skip(start).Take(length).ToList();
        var compact = string.Concat(chars.Select(c => c.Char));
        return _vocabulary.TryGetValue(compact, out var printed)
            ? printed
            : string.Concat(chars.Select((c, i) => (i > 0 && c.SpaceBefore ? " " : "") + c.Char));
    }

    private static HashSet<string> FindUnsafe(IReadOnlyList<string> names, IReadOnlySet<string> trained)
    {
        var unsafeNames = new HashSet<string>(StringComparer.Ordinal);
        var singles = trained.Where(t => t.Length == 1).ToList();
        var anyTrained = singles.Count == 0 ? "(?!)"
            : "[" + string.Concat(singles.Select(t => Regex.Escape(t).Replace("]", @"\]", StringComparison.Ordinal).Replace("-", @"\-", StringComparison.Ordinal))) + "]{1,2}";
        foreach (var n in names)
        {
            if (n.All(c => trained.Contains(c.ToString()))) continue;
            // n with each untrained character replaced by one or two trained ones.
            var reachable = new Regex("^" + string.Concat(n.Select(c => trained.Contains(c.ToString()) ? Regex.Escape(c.ToString()) : anyTrained)) + "$",
                RegexOptions.CultureInvariant);
            foreach (var m in names)
                if (m != n && reachable.IsMatch(m)) unsafeNames.Add(m);
        }
        return unsafeNames;
    }


    /// <summary>A number's next glyph starts at most this many digit pitches after the previous one (one glyph lost makes it about two).</summary>
    public const double MaxDigitStep = 1.5;

    /// <summary>A glyph starting within this many digit pitches of a number's last glyph belongs to the number (or its suffix): anything further is scenery.</summary>
    public const double ValueEndStep = 2.5;

    /// <summary>A digit is at most this many times the panel's median digit width (two digits read as one would be about twice).</summary>
    public const double MaxDigitWidth = 1.6;

    /// <summary>
    /// A number's first (or, right-aligned, last) glyph lies within this many digit pitches of its
    /// column, taken from the other values: a lost edge digit moves it a whole pitch (measured on the
    /// Argo panels: at most 3.5 px off the column, with pitches of 8-10 px).
    /// </summary>
    public const double EdgeAlign = 0.6;

    private const string NumberChars = "0123456789.%";

    internal static int Left(PanelChar c) => c.Pixels.Min(q => q.X);

    internal static int Right(PanelChar c) => c.Pixels.Max(q => q.X);

    private static double Median(IReadOnlyList<int> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2.0;
    }

    /// <summary>Where a labelled line's value starts: its first glyph past the label (read or not), or null.</summary>
    private static int? ValueStart(PanelLineRead? line) =>
        line?.Fields(FieldGap) is { Count: > 1 } fields ? Left(fields[1][0]) : null;

    private static int Width(PanelChar c) => c.Pixels.Max(q => q.X) - Left(c) + 1;

    /// <summary>
    /// The panel's digit spacing: the median step from one digit's left edge to the next within a
    /// field, and the median digit width, over every line read. A number's glyph count must fit its ink
    /// width: no step over <see cref="MaxDigitStep"/> pitches (a glyph lost between), no digit over
    /// <see cref="MaxDigitWidth"/> widths (two read as one).
    /// </summary>
    internal sealed class Spacing
    {
        private readonly PanelMatcher _matcher;

        public Spacing(IReadOnlyList<PanelLineRead> lines, int h, PanelMatcher matcher)
        {
            _matcher = matcher;
            var steps = new List<int>();
            var widths = new List<int>();
            foreach (var l in lines)
                for (var i = 0; i < l.Chars.Count; i++)
                {
                    var c = l.Chars[i];
                    if (!char.IsAsciiDigit(c.Char)) continue;
                    widths.Add(Width(c));
                    var p = i > 0 ? l.Chars[i - 1] : null;
                    if (p is not null && char.IsAsciiDigit(p.Char) && !c.SpaceBefore && c.GapBefore <= FieldGap * l.Line.Height)
                        steps.Add(Left(c) - Left(p));
                }
            Pitch = steps.Count > 0 ? steps.Order().ElementAt(steps.Count / 2) : h;
            DigitWidth = widths.Count > 0 ? widths.Order().ElementAt(widths.Count / 2) : h;
        }

        public double Pitch { get; }

        public double DigitWidth { get; }

        /// <summary>
        /// Null when the glyphs of a number fit its width and every digit wins by
        /// <see cref="PanelMatcher.LookalikeMargin"/> over a look-alike letter (a numeric field has no
        /// vocabulary to catch an O read as 0); otherwise why not (": ...").
        /// </summary>
        public string? Check(IReadOnlyList<PanelChar> number, bool lookalikes = true)
        {
            for (var i = 0; i < number.Count; i++)
            {
                var c = number[i];
                if (lookalikes && char.IsAsciiDigit(c.Char) && c.Lead < PanelMatcher.LookalikeMargin
                    && _matcher.NeedsLookalikeMargin(c.Char.ToString(), c.RunnerUp, numericField: true))
                    return $": '{c.Char}' leads its look-alike '{c.RunnerUp}' by only {c.Lead:0.000}";
                if (char.IsAsciiDigit(number[i].Char) && Width(number[i]) > MaxDigitWidth * DigitWidth)
                    return $": '{number[i].Char}' is {Width(number[i])} px wide, digits are {DigitWidth:0} (two glyphs read as one?)";
                if (i > 0 && Left(number[i]) - Left(number[i - 1]) > MaxDigitStep * Pitch)
                    return $": {Left(number[i]) - Left(number[i - 1])} px from '{number[i - 1].Char}' to '{number[i].Char}', digit pitch {Pitch:0} (a glyph lost?)";
            }
            return null;
        }
    }

    /// <summary>
    /// The value after a labelled line's label: the run of number characters (digits, '.', '%') that
    /// starts it, each within <see cref="ValueEndStep"/> pitches of the one before, then
    /// <paramref name="suffix"/> if one is expected. It must match <paramref name="shape"/>, pass the
    /// spacing check, and not run on: a glyph within <see cref="ValueEndStep"/> pitches after it that is
    /// not the suffix (an unread or extra glyph) makes the value null. Returns the weakest score of the
    /// label and the characters used (0 for no line), and why there is no value.
    /// </summary>
    private static (double? Value, double Min, string? Why, IReadOnlyList<PanelChar> Run) Value(PanelLineRead? line, Regex shape, string suffix, Spacing spacing, bool labelScore = true, bool lookalikes = true)
    {
        if (line is null) return (null, 0, null, []);
        var fields = line.Fields(FieldGap);
        var min = labelScore ? fields[0].Min(c => c.Score) : 1.0;
        var rest = fields.Skip(1).SelectMany(f => f).ToList();
        var run = new List<PanelChar>();
        var i = 0;
        for (; i < rest.Count; i++)
        {
            if (run.Count > 0 && Left(rest[i]) - Left(run[^1]) > ValueEndStep * spacing.Pitch) break;
            if (!NumberChars.Contains(rest[i].Char, StringComparison.Ordinal)) break;
            run.Add(rest[i]);
        }
        if (run.Count == 0) return (null, rest.Count > 0 ? Math.Min(min, rest[0].Score) : min, ": no number", run);
        min = Math.Min(min, run.Min(c => c.Score));

        var next = i < rest.Count ? rest[i] : null;
        if (suffix.Length > 0)
        {
            var after = rest.Skip(i).Take(suffix.Length).ToList();
            if (after.Count > 0) min = Math.Min(min, after.Min(c => c.Score));
            if (string.Concat(after.Select(c => c.Char)) != suffix) return (null, min, $": no '{suffix}' after the number", run);
            i += suffix.Length;
            next = i < rest.Count ? rest[i] : null;
            if (next is not null && Left(next) - Left(rest[i - 1]) <= ValueEndStep * spacing.Pitch)
                return (null, Math.Min(min, next.Score), $": '{next.Char}' right after '{suffix}'", run);
        }
        else if (next is not null && Left(next) - Left(run[^1]) <= ValueEndStep * spacing.Pitch)
        {
            return (null, Math.Min(min, next.Score), $": '{next.Char}' right after the number", run);
        }

        if (spacing.Check(run, lookalikes) is { } why) return (null, min, why, run);
        var m = shape.Match(string.Concat(run.Select(c => c.Char)));
        return m.Success ? (double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min, null, run) : (null, min, ": not a number of the expected shape", run);
    }

    private static PixelRect Union(IEnumerable<IReadOnlyList<(int X, int Y)>> pixels)
    {
        var all = pixels.SelectMany(p => p).ToList();
        var x0 = all.Min(q => q.X);
        var y0 = all.Min(q => q.Y);
        return new PixelRect(x0, y0, all.Max(q => q.X) - x0 + 1, all.Max(q => q.Y) - y0 + 1);
    }

    /// <summary>A whole number with no leading zero (mass in kg).</summary>
    [GeneratedRegex(@"^([1-9]\d{0,6})$", RegexOptions.CultureInvariant)]
    internal static partial Regex IntegerShape();

    [GeneratedRegex(@"^(\d{1,3})%$", RegexOptions.CultureInvariant)]
    internal static partial Regex ResistanceShape();

    [GeneratedRegex(@"^(\d{1,4}\.\d{2})$", RegexOptions.CultureInvariant)]
    internal static partial Regex DecimalShape();

    /// <summary>Percent with two decimals and '%', a name of capitals, spaces and parentheses, then the quality.</summary>
    [GeneratedRegex(@"^(\d{1,3}\.\d{2})%([A-Z()]+)(0|[1-9]\d{0,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex RowShape();

    /// <summary>A row percent with two decimals and its '%'.</summary>
    [GeneratedRegex(@"^(\d{1,3}\.\d{2})%$", RegexOptions.CultureInvariant)]
    private static partial Regex PercentShape();

    /// <summary>A row quality: 0 or a whole number with no leading zero.</summary>
    [GeneratedRegex(@"^(0|[1-9]\d{0,3})$", RegexOptions.CultureInvariant)]
    private static partial Regex QualityShape();
}
