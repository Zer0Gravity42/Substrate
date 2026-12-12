using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Templates;

namespace Mining.Reader.Ping;

/// <summary>
/// Reads ping tags by template matching, from frames already normalised to the 2160 px reference
/// height (wrap it in <see cref="Frames.ScaleAwarePingReader"/>).
/// <list type="bullet">
/// <item>A number is accepted from a tag
/// whose icon is the rock pin, with every glyph at or above <see cref="ConfidenceFloor"/> and clear of
/// every other character by <see cref="MarginFor"/>, no leading zero and commas in thousands places.
/// While the digit set is incomplete (see <see cref="MissingCharacters"/>) the number must also pass the
/// interim uniqueness check (<see cref="HasValidUntrainedAlternative"/>); without a comma template no number
/// is accepted at all. Anything else is Unclear with the characters read ('?' for a doubtful glyph): a digit is never
/// guessed.</item>
/// <item>A heat or EM icon is a Ship; so are two or more tags chained on one line, each gap under two
/// tag heights (Backup A), whatever their icons. That includes the targeted-ship strip (IR, EM and CS
/// boxes with small violet icons, <see cref="TagCandidate.ShipStrip"/>): two or more strip tags chained
/// are a Ship, while a lone one reads nothing. A ship group's numbers are ignored, so the digit-set
/// gate never applies to it. A welded tag with an unknown icon (<see cref="TagCandidate.Welded"/>: its icon may be
/// hidden by the label welded to it) never joins a ship group, and a rock tag beside one is refused
/// (<see cref="BesideHiddenIconTag"/>). That refusal holds frame-wide: before a Number is returned, every ladder step
/// (1.0, x0.9, x1.1, x0.7, whatever order the remembered factor gives) has been checked for it, and if any step refuses a
/// rock for it no number of the frame is returned and the factor is not remembered. (A step where weld recovery
/// failed could otherwise read the same rock, and once remembered be tried first on every later frame.)</item>
/// <item>Every tag reading carries <see cref="PingReading.TextBounds"/>, the digits' box, for a second reader.</item>
/// <item>A tag whose icon matches no template is Unclear with <see cref="PingReading.UnknownIcon"/> set
/// (for the unknown-tag capture, Backup B), provided its text is shaped like a tag number: four or
/// more digit glyphs with commas every three, at least half of them read as digits. Shorter or ungrouped text beside an
/// icon-like shape, or text none of whose glyphs reads as a digit (chat, menus, rock labels), is HUD clutter and is dropped.</item>
/// <item>HUD-scale ladder: when no tag reads confidently at the remembered factor, the frame is
/// retried at the other steps (<see cref="ScaleTracker.Steps"/>: 1.0, x0.9, x1.1, x0.7) and the winner is remembered by <see cref="Scales"/>;
/// a switch to a factor other than 1.0 is reported to <see cref="ReaderHealth"/>. Ladder steps need
/// the wider <see cref="LadderAmbiguityMargin"/>.</item>
/// <item>Speed (Task 6a), none of which changes a reading: a step's distinct glyph cells are matched on several threads,
/// the finder runs once per ladder step per frame with the other steps found in the background, and glyph matches are
/// kept across frames (a match depends only on the cell's pixels and the fixed template set). Each can be switched off
/// for the equivalence tests.</item>
/// </list>
/// </summary>
public sealed partial class TemplatePingReader : IPingReader
{
    /// <summary>Minimum template similarity (Pearson correlation) for a glyph or icon to count.</summary>
    public const double ConfidenceFloor = 0.85;

    /// <summary>
    /// A glyph whose best template beats the best template of another character by less than this is
    /// ambiguous and read as '?'. Seen on unlabelled purple-HUD captures: an untrained 3 and a 5 / 6
    /// pair scored within 0.01-0.05 of each other at or above the floor.
    /// </summary>
    public const double AmbiguityMargin = 0.04;

    /// <summary>The ambiguity margin on ladder steps other than 1.0, where the frame scale is already a guess.</summary>
    public const double LadderAmbiguityMargin = 0.06;

    /// <summary>
    /// A glyph whose runner-up is one of <see cref="FontOnlyDigits"/> (a digit with font templates only, no harvested one)
    /// must lead it by at least this much, whatever the step, or it reads '?' (final review I1). A font template scores
    /// lower against a real glyph than a harvested template does, so a real 9 can lead its own font 9 when read as a
    /// harvested 8. Measured (ReaderEval ping-margins, 33 labelled tag glyphs of harvested digits): a real glyph's best
    /// font template of its own digit scores at most 0.041 below its best harvested one (the "font handicap"; on the Hyun
    /// the font scores higher), so a harvested digit that beats a font-only true digit, but would lose to a harvested
    /// template of it, leads by less than that. 0.06 is above the largest handicap with room to spare and below the
    /// smallest lead of a correct read over a font-only runner-up (0.061, a 0 over a font 9 in 2,000): no labelled read is
    /// lost. No harvested digit, left out in turn, was misread with its font template as runner-up.
    /// </summary>
    public const double FontOnlyRunnerUpMargin = 0.06;

    /// <summary>
    /// Digits whose only templates come from the fonts (two-reader mode: the digits with no harvested template). A glyph
    /// whose runner-up is one of them needs <see cref="FontOnlyRunnerUpMargin"/>. Empty by default (every template harvested).
    /// </summary>
    public IReadOnlyCollection<char> FontOnlyDigits
    {
        get => _fontOnly;
        init => _fontOnly = (value ?? throw new ArgumentNullException(nameof(value))).ToHashSet();
    }

    private readonly HashSet<char> _fontOnly = [];

    /// <summary>Tags closer than this many tag heights on one line are a ship pair.</summary>
    public const double ShipPairGap = 2.0;

    /// <summary>An unknown-icon tag needs at least this many digit glyphs (a number of 1,000 or more).</summary>
    public const int MinUnknownTagDigits = 4;

    /// <summary>Every character a tag number can contain.</summary>
    public static readonly IReadOnlyList<string> RequiredCharacters = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", ","];

    private readonly TemplateSet _digits;
    private readonly TemplateSet _icons;
    private readonly ReaderHealth? _health;
    private readonly bool _complete;
    private readonly bool _commaTrained;
    private readonly char[] _untrainedDigits;
    private readonly OreCatalog _catalog;

    public TemplatePingReader(TemplateSet digits, TemplateSet icons, ReaderHealth? health = null, OreCatalog? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(digits);
        ArgumentNullException.ThrowIfNull(icons);
        _digits = digits;
        _icons = icons;
        _health = health;

        var trained = digits.TrainedNames;
        MissingCharacters = RequiredCharacters.Where(c => !trained.Contains(c)).ToList();
        _complete = MissingCharacters.Count == 0;
        _commaTrained = trained.Contains(",");
        _untrainedDigits = MissingCharacters.Where(c => c != ",").Select(c => c[0]).ToArray();
        _catalog = catalog ?? OreCatalog.Default;
        if (IncompleteWarning is { } warning) health?.RecordWarning(warning);
    }

    /// <summary>Characters with no digit template; while a digit is missing numbers are uniqueness-checked, while the comma is missing none is returned.</summary>
    public IReadOnlyList<string> MissingCharacters { get; }

    /// <summary>"digit set incomplete: missing 3,4,9; interim reads are uniqueness-checked", or null when the set is complete.</summary>
    public string? IncompleteWarning => MissingCharacters.Count == 0 ? null
        : $"digit set incomplete: missing {string.Join(",", MissingCharacters)}" + (_commaTrained ? "; interim reads are uniqueness-checked" : "; no number can be read");

    /// <summary>The <see cref="PingReading.Reason"/> of a clean read refused by the uniqueness check.</summary>
    public const string PossibleUntrainedDigit = "possible untrained digit";

    /// <summary>The <see cref="PingReading.Reason"/> of a rock tag refused because a welded unknown-icon tag sits beside it.</summary>
    public const string BesideHiddenIconTag = "beside a tag whose icon may be hidden";

    /// <summary>Clean reads longer than this are refused while digits are untrained (ore numbers have at most 5 digits).</summary>
    public const int MaxInterimDigits = 7;

    public ScaleTracker Scales { get; } = new();

    /// <summary>Test seam: the tags to read at a ladder step (default <see cref="Candidates"/>).</summary>
    internal Func<PingTagFinder.Analysis, double, List<TagCandidate>>? CandidateSource { get; set; }

    /// <summary>Speed: distinct glyph cells of a ladder step are matched on several threads (the result is the same).</summary>
    internal bool ParallelMatching { get; set; } = true;

    /// <summary>Speed: the finder's tags for every ladder step are found once per frame, in the background.</summary>
    internal bool PrefetchFinder { get; set; } = true;

    /// <summary>Speed: glyph matches are kept across frames (a still scene's next read matches nothing again).</summary>
    internal bool KeepMatchesAcrossFrames { get; set; } = true;

    /// <summary>Glyph cells matched against the digit templates since the reader was made.</summary>
    internal int CellsMatched { get; private set; }

    /// <summary>Distinct glyph cells whose matches are kept for the next frame.</summary>
    internal int KeptMatches => _kept.Count;

    /// <summary>Most glyph matches kept across frames; past it the kept matches are dropped and built again.</summary>
    internal const int MaxKeptMatches = 4096;

    private readonly Matches _kept = new();

    /// <summary>The ambiguity margin for a ladder step.</summary>
    public static double MarginFor(double factor) => factor == 1.0 ? AmbiguityMargin : LadderAmbiguityMargin;

    /// <summary>How many looks in a row without a reading before the learned finder is tried (it costs about as much as the fixed one).</summary>
    public const int LearnedEvery = 5;

    /// <summary>How many looks the learned finder stays first in line after it read a tag (the fixed rule does not see this HUD).</summary>
    internal const int LearnedStays = 200;

    /// <summary>Looks without a reading between tries of the learned finder (1: every look, for evaluations of unrelated frames).</summary>
    public int LearnedFinderEvery { get; set; } = LearnedEvery;

    private int _looksSinceLearned = LearnedEvery - 1; // the first look tries it
    private int _learnedStays;

    /// <summary>True once the learned finder has read a tag the fixed one could not, and for <see cref="LearnedStays"/> looks after.</summary>
    public bool LearnedFinderInUse => _learnedStays > 0;

    public IReadOnlyList<PingReading> Read(Frame f)
    {
        ArgumentNullException.ThrowIfNull(f);
        Scales.Observe(f.Height);
        // Ladder steps mostly find the same glyph cells again, and a still scene shows the same cells frame after frame:
        // each distinct cell is matched once (TemplateSet.Best depends on the cell's pixels and the fixed set alone).
        var matches = KeepMatchesAcrossFrames ? _kept : new Matches();
        var ladder = Scales.Ladder();
        try
        {
            // The fixed finder takes tags drawn in light, barely tinted digits (the Argo and Hyun HUDs). When it settles on a
            // reading, that is the answer. When it does not (no tag, or none it could read), the learned finder looks for
            // small bright shapes whatever their colour (any other HUD), at once while it has been the one reading lately and
            // otherwise every few looks, so a view with no tag costs little.
            var (reads, settled) = Pass(PingTagFinder.Analyse(f), ladder, matches);
            if (_learnedStays > 0) _learnedStays--;
            if (settled) { _looksSinceLearned = 0; return reads; }
            if (_learnedStays == 0 && ++_looksSinceLearned < LearnedFinderEvery) return reads;
            _looksSinceLearned = 0;
            var (learnedReads, learnedSettled) = Pass(PingTagFinder.AnalyseLearned(f), ladder, matches);
            if (!learnedSettled) return reads;
            _learnedStays = LearnedStays;
            return learnedReads;
        }
        finally
        {
            if (_kept.Count > MaxKeptMatches) _kept.Clear();
        }
    }

    /// <summary>One run down the scale ladder over one analysis; <c>Settled</c> is false when no step gave a confident or refused reading.</summary>
    private (IReadOnlyList<PingReading> Reads, bool Settled) Pass(PingTagFinder.Analysis analysis, IReadOnlyList<double> ladder, Matches matches)
    {
        // A finder worker the previous frame did not need may still be running: it finishes first, so this reader never
        // has more than MaxThreads threads at work (it only ever lags by a few ms; the next read is a tick later).
        _lastWorker.Wait();
        EnterThread(); // the read thread itself
        var finder = new FinderSteps(this, analysis, ladder, PrefetchFinder, CandidateSource);
        _lastWorker = finder.Worker;
        try
        {
            IReadOnlyList<PingReading>? first = null;
            // A rock tag refused beside a hidden-icon tag at any step refuses every number of the frame: another step
            // where weld recovery failed (the welded tag gone) must not turn the same rock into a confident Number.
            var besideHidden = false;
            for (var i = 0; i < ladder.Count; i++)
            {
                var factor = ladder[i];
                var (reads, confident) = Interpret(finder.Candidates(factor), factor, matches, finder);
                besideHidden |= reads.Any(r => r.Reason == BesideHiddenIconTag);
                first ??= reads;
                if (!confident) continue;

                // About to return a Number: the steps not visited yet must not hold the refusal either. Which step comes
                // first depends on the remembered factor, so without this a step that misses the welded tag, once
                // remembered, would read the rock on every later frame without ever looking at the step that refuses it.
                if (!besideHidden && reads.Any(r => r.Kind == PingReadKind.Number))
                    besideHidden = ladder.Skip(i + 1).Any(other => RockBesideHiddenIconAt(analysis, other, finder));
                if (besideHidden)
                    return (RefuseNumbers(reads), true); // and the factor is not remembered: it read a refused frame

                if (factor != Scales.Factor)
                {
                    Scales.Remember(factor);
                    if (factor != 1.0) _health?.RecordScaleLadderHit(factor);
                }
                return (reads, true);
            }
            return (first ?? [], false);
        }
        finally
        {
            ExitThread();
        }
    }

    private Task _lastWorker = Task.CompletedTask;
    private int _activeThreads;
    private int _peakThreads;

    /// <summary>The most threads this reader has had working at once (the read thread, the finder worker, matching helpers).</summary>
    internal int PeakThreads => Volatile.Read(ref _peakThreads);

    private void EnterThread()
    {
        var now = Interlocked.Increment(ref _activeThreads);
        int peak;
        while (now > (peak = Volatile.Read(ref _peakThreads)) && Interlocked.CompareExchange(ref _peakThreads, now, peak) != peak) { }
    }

    private void ExitThread() => Interlocked.Decrement(ref _activeThreads);

    /// <summary>
    /// The finder's results for one frame, per ladder step: the finder (<see cref="PingTagFinder.FindTags"/>, or the
    /// <see cref="CandidateSource"/> seam) runs at most once per step and is shared by the ladder and the hidden-icon
    /// look-ahead. With <c>prefetch</c>, ONE background worker finds, in turn, the first step's ship-strip boxes and the
    /// tags of every later step while the read thread reads the first step: whichever way the frame goes, the other steps
    /// are needed (an unconfident step goes on down the ladder; a Number looks ahead), and the finder only reads the
    /// analysis. A result the read thread needs before the worker reaches it is computed by the read thread (each job runs
    /// once: a <see cref="Lazy{T}"/>). Without prefetch, every call runs the finder there and then (the pre-6a reader).
    /// </summary>
    private sealed class FinderSteps
    {
        private const int TagsJob = 0, StripsJob = 1, SourceJob = 2;

        private readonly PingTagFinder.Analysis _analysis;
        private readonly bool _prefetch;
        private readonly Func<PingTagFinder.Analysis, double, List<TagCandidate>>? _source;
        private readonly Dictionary<(int Kind, double Factor), Lazy<IReadOnlyList<TagCandidate>>> _jobs = [];
        private volatile bool _working;

        public FinderSteps(TemplatePingReader owner, PingTagFinder.Analysis analysis, IReadOnlyList<double> ladder, bool prefetch,
            Func<PingTagFinder.Analysis, double, List<TagCandidate>>? source)
        {
            _analysis = analysis;
            _prefetch = prefetch;
            _source = source;
            if (!prefetch || ladder.Count < 2 || owner.MaxThreads < 2) return; // no thread to spare: found on demand

            var queue = new List<Lazy<IReadOnlyList<TagCandidate>>>();
            if (source is null) queue.Add(Job(StripsJob, ladder[0]));
            foreach (var factor in ladder.Skip(1))
                queue.Add(Job(source is null ? TagsJob : SourceJob, factor));
            _working = true;
            owner.EnterThread(); // counted from now, so matching never takes its thread
            Worker = Task.Run(() =>
            {
                using var lowered = ReaderThreads.Lowered(); // reader work only (final review I4)
                try
                {
                    foreach (var job in queue)
                        _ = job.Value; // a job the read thread took first is simply waited for
                }
                catch (Exception)
                {
                    // Cached in the Lazy: the read thread gets the same exception when it asks for that result.
                }
                finally
                {
                    _working = false;
                    owner.ExitThread();
                }
            });
        }

        /// <summary>The background worker, or a completed task when there is none.</summary>
        public Task Worker { get; } = Task.CompletedTask;

        /// <summary>Whether the background worker is still finding (it counts against the reader's thread cap).</summary>
        public bool Working => _working;

        /// <summary>The step's tags, ship-strip boxes excluded (what the hidden-icon look-ahead reads).</summary>
        public IReadOnlyList<TagCandidate> Tags(double factor)
        {
            if (_source is not null)
                return (_prefetch ? Job(SourceJob, factor).Value : _source(_analysis, factor)).Where(t => !t.ShipStrip).ToList();
            return _prefetch ? Job(TagsJob, factor).Value : PingTagFinder.FindTags(_analysis, factor);
        }

        /// <summary>The step's tags and ship-strip boxes (what the step is read from).</summary>
        public IReadOnlyList<TagCandidate> Candidates(double factor)
        {
            if (_source is not null)
                return _prefetch ? Job(SourceJob, factor).Value : _source(_analysis, factor);
            return _prefetch ? Combine(Job(TagsJob, factor).Value, Job(StripsJob, factor).Value) : TemplatePingReader.Candidates(_analysis, factor);
        }

        private Lazy<IReadOnlyList<TagCandidate>> Job(int kind, double factor)
        {
            lock (_jobs)
            {
                if (_jobs.TryGetValue((kind, factor), out var job)) return job;
                var analysis = _analysis;
                var source = _source;
                Func<IReadOnlyList<TagCandidate>> find = kind switch
                {
                    TagsJob => () => PingTagFinder.FindTags(analysis, factor),
                    StripsJob => () => PingTagFinder.FindShipStripTags(analysis, factor),
                    _ => () => source!(analysis, factor),
                };
                return _jobs[(kind, factor)] = new Lazy<IReadOnlyList<TagCandidate>>(find, LazyThreadSafetyMode.ExecutionAndPublication);
            }
        }
    }

    /// <summary>
    /// Whether the refusal (<see cref="BesideHiddenIconTag"/>) could fire at ladder step <paramref name="factor"/>: a
    /// rock-icon tag a ship-pair gap from a welded tag whose icon is unknown. A superset of the condition
    /// <see cref="Interpret"/> applies (it ignores ship chaining and glyph reading), checked on the finder's tags alone:
    /// no glyph is matched, and frames with no welded tag at that step cost one FindTags call.
    /// </summary>
    private bool RockBesideHiddenIconAt(PingTagFinder.Analysis analysis, double factor, FinderSteps finder)
    {
        var tags = finder.Tags(factor).ToList();
        var hidden = tags.Where(t => t.Welded && TagIconClassifier.Classify(t.Icon, _icons, ConfidenceFloor).Icon == TagIcon.Unknown).ToList();
        if (hidden.Count == 0) return false;
        return tags.Any(a => !hidden.Contains(a)
            && hidden.Any(b => IsShipPair(a.Bounds, b.Bounds) || IsShipPair(b.Bounds, a.Bounds))
            && TagIconClassifier.Classify(a.Icon, _icons, ConfidenceFloor).Icon == TagIcon.Rock);
    }
    /// <summary>Every Number of the frame as Unclear (<see cref="BesideHiddenIconTag"/>); Ships and Unclear readings unchanged.</summary>
    private static List<PingReading> RefuseNumbers(IReadOnlyList<PingReading> reads) =>
        reads.Select(r => r.Kind == PingReadKind.Number ? r with { Kind = PingReadKind.Unclear, Number = null, Reason = BesideHiddenIconTag } : r).ToList();

    /// <summary>The tags, plus ship-strip boxes that overlap none of them.</summary>
    internal static List<TagCandidate> Candidates(PingTagFinder.Analysis analysis, double factor) =>
        Combine(PingTagFinder.FindTags(analysis, factor), PingTagFinder.FindShipStripTags(analysis, factor));

    /// <summary>The tags, then the ship-strip boxes that overlap none of them, in the finder's order.</summary>
    private static List<TagCandidate> Combine(IReadOnlyList<TagCandidate> found, IReadOnlyList<TagCandidate> strips)
    {
        var tags = found.ToList();
        var regular = tags.Count;
        foreach (var strip in strips)
        {
            if (!tags.Take(regular).Any(t => Overlaps(t.Bounds, strip.Bounds)))
                tags.Add(strip);
        }
        return tags;
    }

    private static bool Overlaps(PixelRect a, PixelRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    private sealed record Read1(TagCandidate Tag, TagIcon Icon, double IconScore, string Raw, double GlyphScore, bool AllConfident, bool IsTag)
    {
        /// <summary>
        /// A welded line whose icon matched nothing: it is a tag on its text shape alone, and the label welded to it
        /// may be what hides its icon (044156). It is no evidence of a ship, so it never joins a ship group.
        /// </summary>
        public bool HiddenIcon => Tag.Welded && Icon == TagIcon.Unknown;
    }

    /// <returns>The readings, and whether any tag read confidently (a Ship, or a rock tag with every glyph clear).</returns>
    private (List<PingReading> Reads, bool Confident) Interpret(IReadOnlyList<TagCandidate> tags, double factor, Matches matches, FinderSteps finder)
    {
        if (ParallelMatching) MatchCells(tags, matches, finder);
        var ordered = tags.OrderBy(t => t.Bounds.X).Select(t => Assess(t, factor, matches)).ToList();
        var paired = new bool[ordered.Count];
        var reads = new List<PingReading>();
        var confident = false;

        // Backup A: two or more tags chained on one line, each gap under ShipPairGap tag heights, are one ship
        // (a contact can show heat, EM and other signatures side by side), whatever their icons.
        for (var i = 0; i < ordered.Count; i++)
        {
            if (paired[i] || ordered[i].HiddenIcon) continue;
            var chain = new List<int> { i };
            var last = i;
            for (var j = i + 1; j < ordered.Count; j++)
            {
                if (paired[j] || ordered[j].HiddenIcon || !IsShipPair(ordered[last].Tag.Bounds, ordered[j].Tag.Bounds)) continue;
                if (chain.Any(k => !MayChain(ordered[k], ordered[j]))) continue;
                chain.Add(j);
                last = j;
            }
            // At least one member must be a tag in its own right, or two must be ship-strip tags (the
            // targeted-ship strip), so stray HUD shapes never chain into a ship. The members' numbers are ignored.
            if (chain.Count < 2 || !(chain.Any(k => ordered[k].IsTag) || chain.Count(k => ordered[k].Tag.ShipStrip) >= 2)) continue;

            foreach (var k in chain) paired[k] = true;
            var members = chain.Select(k => ordered[k]).ToList();
            var x0 = members.Min(m => m.Tag.Bounds.X);
            var y0 = members.Min(m => m.Tag.Bounds.Y);
            var x1 = members.Max(m => m.Tag.Bounds.X + m.Tag.Bounds.Width);
            var y1 = members.Max(m => m.Tag.Bounds.Y + m.Tag.Bounds.Height);
            reads.Add(new PingReading(PingReadKind.Ship, new PixelRect(x0, y0, x1 - x0, y1 - y0),
                Raw: string.Join(" ", members.Select(m => m.Raw).Where(r => r.Length > 0)), UnknownIcon: members.Any(m => !m.Tag.ShipStrip && m.Icon == TagIcon.Unknown))); // a strip box's icon is never classified
            confident = true;
        }

        for (var i = 0; i < ordered.Count; i++)
        {
            if (paired[i] || !ordered[i].IsTag) continue;
            var a = ordered[i];
            // A rock tag a ship-pair gap from a hidden-icon tag may be one signature of a ship whose other tag cannot
            // be told: it is refused (never a number, never a ship).
            if (a.Icon == TagIcon.Rock && ordered.Where((b, k) => k != i && b.HiddenIcon)
                    .Any(b => IsShipPair(a.Tag.Bounds, b.Tag.Bounds) || IsShipPair(b.Tag.Bounds, a.Tag.Bounds)))
            {
                reads.Add(new PingReading(PingReadKind.Unclear, a.Tag.Bounds, Raw: a.Raw,
                    Confidence: Math.Max(0, Math.Min(a.IconScore, a.GlyphScore)), Reason: BesideHiddenIconTag, TextBounds: a.Tag.Text.Bounds));
                continue;
            }
            reads.Add(ReadSingle(a));
            confident |= a.Icon is TagIcon.Heat or TagIcon.Em || (a.Icon == TagIcon.Rock && a.AllConfident);
        }
        return (reads, confident);
    }

    /// <summary>
    /// Regular tags chain with each other whatever their icons (two or more adjacent tags are a ship). A
    /// ship-strip tag chains only with another strip tag or a heat / EM tag, never with a rock-pin or
    /// unknown-icon tag, so a strip box can never turn a rock tag beside it into a Ship.
    /// </summary>
    private static bool MayChain(Read1 a, Read1 b)
    {
        static bool StripCompatible(Read1 x) => x.Tag.ShipStrip || x.Icon is TagIcon.Heat or TagIcon.Em;
        return (!a.Tag.ShipStrip && !b.Tag.ShipStrip) || (StripCompatible(a) && StripCompatible(b));
    }

    private Read1 Assess(TagCandidate tag, double factor, Matches matches)
    {
        // A ship-strip tag is never a tag on its own: it only joins a ship group, whose numbers are ignored, and
        // chaining looks only at ShipStrip, icon and bounds. Its glyphs are not matched (about half the matching
        // time on a frame with the targeted-ship strip); its Raw is empty.
        if (tag.ShipStrip)
            return new Read1(tag, TagIcon.Unknown, 0, "", 0, AllConfident: false, IsTag: false);
        var (raw, glyphScore, allConfident) = ReadText(tag, factor, matches);
        var (icon, iconScore) = TagIconClassifier.Classify(tag.Icon, _icons, ConfidenceFloor);
        // An unknown icon is kept only beside text shaped like a tag number with at least half its glyphs read as digits:
        // chat lines, menus and rock labels fall into that shape now and then, and of their letters only the odd l or i
        // reads as a 1 (a tester's chat line read "?????11").
        return new Read1(tag, icon, iconScore, raw, glyphScore, allConfident,
            icon != TagIcon.Unknown || (IsTagShaped(tag) && MostlyDigits(tag, raw)));
    }

    /// <summary>At least half of the tag's digit-shaped glyphs were read as digits (not '?').</summary>
    private static bool MostlyDigits(TagCandidate tag, string raw)
    {
        var glyphs = tag.Text.Glyphs.Count(g => !g.IsComma);
        return glyphs > 0 && 2 * raw.Count(char.IsAsciiDigit) >= glyphs;
    }

    /// <summary>Four or more digit glyphs with a comma every three digits, judged by glyph shape and place, not by reading.</summary>
    internal static bool IsTagShaped(TagCandidate tag)
    {
        var pattern = string.Concat(tag.Text.Glyphs.Select(g => g.IsComma ? ',' : 'd'));
        return tag.Text.Glyphs.Count(g => !g.IsComma) >= MinUnknownTagDigits && GroupedShape().IsMatch(pattern);
    }

    /// <summary>Same line (vertical centres within half a tag height) and a gap under <see cref="ShipPairGap"/> tag heights.</summary>
    internal static bool IsShipPair(PixelRect a, PixelRect b)
    {
        var tagHeight = Math.Max(a.Height, b.Height);
        var centreA = a.Y + a.Height / 2.0;
        var centreB = b.Y + b.Height / 2.0;
        if (Math.Abs(centreA - centreB) > tagHeight / 2.0) return false;
        var gap = b.X - (a.X + a.Width);
        return gap >= 0 && gap < ShipPairGap * tagHeight;
    }

    private PingReading ReadSingle(Read1 a)
    {
        var confidence = Math.Max(0, Math.Min(a.IconScore, a.GlyphScore));

        if (a.Icon is TagIcon.Heat or TagIcon.Em)
            return new PingReading(PingReadKind.Ship, a.Tag.Bounds, Raw: a.Raw, Confidence: a.IconScore);

        if (_commaTrained && a.Icon == TagIcon.Rock && a.AllConfident && ThousandsFormat().IsMatch(a.Raw)
            && int.TryParse(a.Raw.Replace(",", "", StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            if (_complete || !HasValidUntrainedAlternative(n, _untrainedDigits, _catalog))
                return new PingReading(PingReadKind.Number, a.Tag.Bounds, n, a.Raw, confidence, TextBounds: a.Tag.Text.Bounds);
            return new PingReading(PingReadKind.Unclear, a.Tag.Bounds, Raw: a.Raw, Confidence: confidence, Reason: PossibleUntrainedDigit,
                TextBounds: a.Tag.Text.Bounds);
        }

        return new PingReading(PingReadKind.Unclear, a.Tag.Bounds, Raw: a.Raw, Confidence: confidence, UnknownIcon: a.Icon == TagIcon.Unknown,
            TextBounds: a.Tag.Text.Bounds);
    }

    /// <summary>
    /// The interim uniqueness check, used while some digits have no template. A clean read N could still
    /// hide untrained digits misread as trained ones: the true number would then be N with one or more
    /// digit positions holding an untrained digit instead. This tries every non-empty subset of positions
    /// with every untrained digit at each (a leading position never becomes 0). If any such alternative
    /// is an ore signature x count in the catalog or a non-zero multiple of 2,000, the read is ambiguous
    /// and this returns true. A read longer than <see cref="MaxInterimDigits"/> digits (far beyond any
    /// signature x count) is refused outright. With no untrained digit it returns false.
    /// <para>
    /// This closes every path to a wrong ore from a true number that is in the catalog (or a salvage
    /// multiple): its misread is always one of the alternatives tried. Measured on the default catalog
    /// (26 ores, up to 12 rocks, 307 ore numbers):
    /// with 3, 4 and 9 untrained, 79 ore numbers contain none of them and only 3 of those pass
    /// (7,080, 7,650, 7,680; 76 stay Unclear); with 4 and 9 untrained (a 3 harvested), 147 contain
    /// neither and 35 pass (112 stay Unclear). 228 / 160 ore numbers contain an untrained digit and can
    /// only be read once it is trained.
    /// </para>
    /// <para>
    /// Residual risk, not closed by this check: a true tag number that is NOT in the catalog (a new ore,
    /// more rocks than the catalog allows) whose untrained digits are all misread into an ore number that
    /// passes the check. Of the 50,274 non-catalog numbers from 1,000 to 51,600, 381 have such a misread
    /// with 3, 4 and 9 untrained and 1,995 with 4 and 9 untrained. Each needs every untrained glyph to clear
    /// the 0.85 floor and the ambiguity margin as a trained digit; leave-one-tag-out saw that once in 23
    /// glyphs (an untrained 8 read as 0 at 0.930, margin 0.044), and no stricter interim floor or margin
    /// separates it from correct reads (correct trained digits score as low as 0.899, margins as low as 0.020).
    /// </para>
    /// </summary>
    public static bool HasValidUntrainedAlternative(int number, IReadOnlyCollection<char> untrainedDigits, OreCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(untrainedDigits);
        ArgumentNullException.ThrowIfNull(catalog);
        if (untrainedDigits.Count == 0) return false;
        var text = number.ToString(CultureInfo.InvariantCulture);
        if (text.Length > MaxInterimDigits) return true;

        var ores = new HashSet<long>();
        foreach (var ore in catalog.Ores)
            for (var count = 1; count <= catalog.MaxRocksFor(ore.Rarity); count++)
                ores.Add((long)ore.Signature * count);

        // Per position: the digit read, then every untrained digit that differs (no leading 0).
        var options = text.Select((c, i) => new[] { c }.Concat(untrainedDigits.Where(u => u != c && !(i == 0 && u == '0'))).ToArray()).ToArray();
        var pick = new int[text.Length];
        while (true)
        {
            // Odometer over the choices; the all-zero pick (the read itself) is skipped by advancing first.
            var p = 0;
            while (p < pick.Length && ++pick[p] == options[p].Length)
                pick[p++] = 0;
            if (p == pick.Length) return false;

            long alternative = 0;
            for (var i = 0; i < text.Length; i++)
                alternative = alternative * 10 + (options[i][pick[i]] - '0');
            if ((alternative > 0 && alternative % 2000 == 0) || ores.Contains(alternative))
                return true;
        }
    }

    /// <summary>The characters read ('?' for any glyph under the floor or too close to another character) and the lowest glyph score.</summary>
    private (string Raw, double MinScore, bool AllConfident) ReadText(TagCandidate tag, double factor, Matches matches)
    {
        var margin = MarginFor(factor);
        var sb = new StringBuilder();
        var min = 1.0;
        var all = true;
        foreach (var g in tag.Text.Glyphs)
        {
            var key = new CellKey(g.Cell);
            if (!matches.TryGetValue(key, out var match))
            {
                matches[key] = match = (_digits.Best(g.Cell, out var s, out var r, out var rn), s, r, rn);
                CellsMatched++;
            }
            var (best, score, runnerUp, runnerUpName) = match;
            min = Math.Min(min, score);
            var fontOnlyRunnerUp = runnerUpName is { Length: 1 } ru && _fontOnly.Contains(ru[0]);
            if (best is null || score < ConfidenceFloor || score - runnerUp < margin || best.Name.Length != 1
                || (fontOnlyRunnerUp && score - runnerUp < FontOnlyRunnerUpMargin))
            {
                sb.Append('?');
                all = false;
            }
            else
            {
                sb.Append(best.Name);
            }
        }
        return (sb.ToString(), min, all && tag.Text.Glyphs.Count > 0);
    }

    /// <summary>
    /// The most threads one read may keep at work, matching and finding together: a quarter of the logical processors,
    /// 2 to 4 (4 on this 16-thread PC), with the rest left to the game. The total work is the same as on one thread, only
    /// sooner done.
    /// </summary>
    internal static readonly int DefaultMaxThreads = Math.Clamp(Environment.ProcessorCount / 4, 2, 4);

    /// <summary>The thread cap of this reader (<see cref="DefaultMaxThreads"/>; at least 1). Never changes a reading.</summary>
    internal int MaxThreads
    {
        get => _maxThreads;
        set => _maxThreads = Math.Max(1, value);
    }

    private int _maxThreads = DefaultMaxThreads;

    /// <summary>
    /// Matches every cell <see cref="ReadText"/> will look up for these tags (the glyphs of every tag but the ship-strip
    /// boxes, which <see cref="Assess"/> does not read) that has no match yet, on up to <see cref="MaxThreads"/> threads,
    /// one fewer while the finder's background worker still runs. <see cref="TemplateSet.Best(bool[,], out double, out double)"/>
    /// reads only the cell and the fixed set, so each result is the one ReadText would have computed itself; ReadText then
    /// finds them all already matched.
    /// </summary>
    private void MatchCells(IReadOnlyList<TagCandidate> tags, Matches matches, FinderSteps finder)
    {
        var todo = new List<CellKey>();
        var seen = new HashSet<CellKey>();
        foreach (var t in tags)
        {
            if (t.ShipStrip) continue;
            foreach (var g in t.Text.Glyphs)
            {
                var key = new CellKey(g.Cell);
                if (!matches.ContainsKey(key) && seen.Add(key)) todo.Add(key);
            }
        }
        var threads = MaxThreads - (finder.Working ? 1 : 0);
        if (todo.Count < 2 || threads < 2) return; // ReadText matches them on this thread

        var results = new (GlyphTemplate? Best, double Score, double RunnerUp, string? RunnerUpName)[todo.Count];
        // The read thread is counted per matching body here, like every helper thread, so the peak counts bodies at work.
        ExitThread();
        try
        {
            Parallel.For(0, todo.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, i =>
            {
                using var lowered = ReaderThreads.Lowered(); // reader work only (final review I4)
                EnterThread();
                try
                {
                    var best = _digits.Best(todo[i].Cell, out var score, out var runnerUp, out var runnerUpName);
                    results[i] = (best, score, runnerUp, runnerUpName);
                }
                finally
                {
                    ExitThread();
                }
            });
        }
        finally
        {
            EnterThread();
        }
        for (var i = 0; i < todo.Count; i++) matches[todo[i]] = results[i];
        CellsMatched += todo.Count;
    }

    /// <summary>Each distinct glyph cell's best digit template, score and runner-up (kept across frames, see <see cref="KeepMatchesAcrossFrames"/>).</summary>
    private sealed class Matches : Dictionary<CellKey, (GlyphTemplate? Best, double Score, double RunnerUp, string? RunnerUpName)>;

    /// <summary>A glyph cell compared by content (two cells with the same pixels match the same).</summary>
    private sealed class CellKey : IEquatable<CellKey>
    {
        private readonly bool[,] _cell;
        private readonly int _hash;

        public bool[,] Cell => _cell;

        public CellKey(bool[,] cell)
        {
            _cell = cell;
            var hash = new HashCode();
            hash.Add(cell.GetLength(0));
            hash.Add(cell.GetLength(1));
            foreach (var b in cell) hash.Add(b);
            _hash = hash.ToHashCode();
        }

        public bool Equals(CellKey? other)
        {
            if (other is null || other._hash != _hash) return false;
            var (a, b) = (_cell, other._cell);
            if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1)) return false;
            for (var y = 0; y < a.GetLength(0); y++)
                for (var x = 0; x < a.GetLength(1); x++)
                    if (a[y, x] != b[y, x]) return false;
            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as CellKey);

        public override int GetHashCode() => _hash;
    }

    /// <summary>No leading zero; numbers of 1,000 or more must carry their commas.</summary>
    [GeneratedRegex(@"^[1-9]\d{0,2}(,\d{3})*$", RegexOptions.CultureInvariant)]
    private static partial Regex ThousandsFormat();

    [GeneratedRegex(@"^d{1,3}(,d{3})+$", RegexOptions.CultureInvariant)]
    private static partial Regex GroupedShape();
}
