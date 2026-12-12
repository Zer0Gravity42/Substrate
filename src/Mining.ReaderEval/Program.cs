using System.Globalization;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader;
using Mining.Reader.Eval;
using Mining.Reader.Frames;
using Mining.Reader.Panel;
using Mining.ReaderEval;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

// ReaderEval <folder> [--resample 2160,1440,1080] [--templates <folder>]: scores the screen readers
// against every <name>.png that has a <name>.expected.json beside it, at the native height and then
// again at each resample height. Exit code 0 only when every gate passed.
//
// ReaderEval harvest <png> <x> <y> <w> <h> <text> [--screen-height <px>] [--templates <folder>]:
// normalises the screenshot to the 2160 px reference, cuts the region (given in the PNG's own
// pixels), splits its text line into glyphs and saves one digit template per character of <text>
// (the counts must match). <text> "icon:rock" (or icon:heat, icon:em) saves the region's tag icon.
//
// ReaderEval harvest-panel <name.panel.txt>... [--panel-templates <folder>]: harvests panel character
// templates from labelled panels (one transcription per located panel line, header first, "-" to
// skip; see PanelHarvester) and saves them, replacing the folder's templates.
//
// ReaderEval panel-dump <png> [cells] [--screen-height <px>]: prints what the panel locator finds.
//
// ReaderEval capture-once <process> <out.png> [--overwrite]: captures the process's window client area once with
// the live GdiFrameSource (physical pixels, any monitor) and saves it; refuses an existing file unless --overwrite.
// ReaderEval capture-once <process> <folder> --prefix <manufacturer>-fov<fov>: saves <prefix>-NNNN.png, numbered like
// the app's training-capture hotkey (never overwrites). Neither form writes inside a git repository.
//
// --match <text> keeps only screenshots whose file name contains <text> (e.g. "snip-" for the Argo
// panels). Panel templates: --panel-templates, default <templates>/panel.
//
// Templates live in <templates>/digits and <templates>/icons; default %LOCALAPPDATA%\MiningOverlay\templates.
//
// --fonts <folder> (Blender Pro, read only, never copied): the font-synthesised templates for panel-synth and ping-margins.
// ReaderEval panel-synth <name.panel.txt>... --fonts <folder> [--panel-templates <folders>]: builds the synthetic panel
// set (count, cold build time) and scores it on every labelled glyph (top-1, at the floor, confident wrong).
// ReaderEval panel-time <name.panel.txt>... [--panel-templates <folders>] [--runs <n>]: warm panel
// read times per labelled frame (build with -c Release).
// ReaderEval ping-margins <folder> --fonts <folder> [--templates <folder>]: measures the font-only runner-up margin
// (TemplatePingReader.FontOnlyRunnerUpMargin): each harvested digit left out in turn, its real glyphs read against the
// rest plus the font digits; and the leads of labelled tag glyphs over a font-only runner-up.

const string Usage =
    "usage: ReaderEval <folder with *.png and *.expected.json> [--resample 2160,1440,1080] [--templates <folder>] [--panel-templates <folder>] [--match <text>]]\n" +
    "       ReaderEval panel-synth <name.panel.txt>... --fonts <folder> [--panel-templates <folders>]\n" +
    "       ReaderEval panel-time <name.panel.txt>... [--panel-templates <folders>] [--runs <n>]\n" +
    "       ReaderEval ping-margins <folder> --fonts <folder> [--templates <folder>]\n" +
    "       ReaderEval harvest <png> <x> <y> <w> <h> <text | icon:name> [--screen-height <px>] [--templates <folder>]\n" +
    "       ReaderEval harvest-panel <name.panel.txt>... [--panel-templates <folder>]\n" +
    "       ReaderEval panel-dump <png> [cells] [--screen-height <px>]\n" +
    "       ReaderEval panel-clashes [min] [--panel-templates <folder>]\n" +
    "       ReaderEval panel-margins <name.panel.txt>... [--panel-templates <folder>]\n" +
    "       " + Mining.Core.Training.CaptureOnceArgs.Usage;

// plate-eval reads a folder with the plate tag reader (Argo, default FOV): plate-eval <folder> --glyphnet <file>
if (args.Length >= 4 && args[0] == "plate-eval")
{
    var glyphnet = args.SkipWhile(a => a != "--glyphnet").Skip(1).FirstOrDefault();
    if (glyphnet is null) { Console.Error.WriteLine("usage: ReaderEval plate-eval <folder> --glyphnet <file>"); return 2; }
    return PlateEval.Run(args[1], glyphnet);
}

// panel-labelboot grows a label-column shape from the owner's frames (see PanelLabelBoot).
if (args.Length > 0 && args[0] == "panel-labelboot") return PanelLabelBoot.Run(args);

// panel-numeralboot grows a panel font's numeral shapes from transcribed frames (see PanelNumeralBoot).
if (args.Length > 0 && args[0] == "panel-numeralboot") return PanelNumeralBoot.Run(args);

if (args.Length > 0 && args[0] == "panel-wordboot") return PanelLabelBoot.RunWord(args);

// panel-stages prints the scan-panel reader stage by stage (see PanelStages).
if (args.Length > 0 && args[0] == "panel-stages") return PanelStages.Run(args);
if (args.Length > 1 && args[0] == "refinery-sheet") return RefineryEval.Run(args);
if (args.Length > 1 && args[0] == "ship-log") return ShipLogEval.Run(args.Skip(1).ToList());

// capture-once has its own flags (--overwrite, --prefix): parsed apart from the shared options below.
if (args.Length > 0 && args[0] == "capture-once")
{
    if (Mining.Core.Training.CaptureOnceArgs.Parse(args[1..], out var captureError) is not { } captureArgs)
    {
        Console.Error.WriteLine($"capture-once: {captureError}");
        Console.Error.WriteLine(Usage);
        return 2;
    }
    return CaptureOnce.Run(captureArgs);
}

var options = new Dictionary<string, string>(StringComparer.Ordinal);
var positional = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        if (i + 1 >= args.Length || args[i] is not ("--resample" or "--templates" or "--screen-height" or "--panel-templates" or "--match" or "--fonts" or "--gate" or "--runs" or "--panel-synth" or "--capture" or "--line-model"))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }
        options[args[i]] = args[++i];
    }
    else
    {
        positional.Add(args[i]);
    }
}
var templates = options.GetValueOrDefault("--templates") ?? TemplateSet.DefaultFolder;
var digitsFolder = Path.Combine(templates, "digits");
var iconsFolder = Path.Combine(templates, "icons");
var panelFolder = options.GetValueOrDefault("--panel-templates") ?? Path.Combine(templates, "panel");
var match = options.GetValueOrDefault("--match") ?? "";
var fonts = options.GetValueOrDefault("--fonts");

if (positional.Count == 2 && positional[0] == "ping-margins")
{
    if (fonts is null || !Directory.Exists(positional[1]))
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }
    return PingMargins.Run(positional[1], templates, fonts);
}

if (positional.Count >= 2 && positional[0] == "harvest-panel")
    return PanelEval.Harvest(positional.Skip(1).ToList(), panelFolder);

if (positional.Count > 0 && positional[0] == "harvest")
    return Harvest();

if (positional.Count >= 2 && positional[0] == "panel-synth")
{
    if (fonts is null) { Console.Error.WriteLine(Usage); return 2; }
    return PanelEval.Synth(positional.Skip(1).ToList(), fonts, options.GetValueOrDefault("--panel-templates"));
}

if (positional.Count >= 2 && positional[0] == "panel-time")
{
    var fieldSet = new TemplateSet();
    foreach (var folderPart in panelFolder.Split(';', StringSplitOptions.RemoveEmptyEntries))
        foreach (var t in TemplateSet.Load(folderPart).Templates) fieldSet.Add(t);
    var runs = options.TryGetValue("--runs", out var r) ? int.Parse(r, CultureInfo.InvariantCulture) : 5;
    var buildWatch = System.Diagnostics.Stopwatch.StartNew();
    var timed = new TemplatePanelReader(fieldSet);
    Console.WriteLine($"panel-time: {fieldSet.Templates.Count} harvested templates (reader constructed in {buildWatch.ElapsedMilliseconds} ms), {runs} warm reads per panel");
    return PanelEval.Time(positional.Skip(1).ToList(), timed, runs);
}

if (positional.Count >= 2 && positional[0] == "panel-margins")
    return PanelEval.Margins(positional.Skip(1).ToList(), panelFolder);

if (positional.Count > 0 && positional[0] == "panel-clashes")
    return PanelEval.Clashes(panelFolder, positional.Count > 1 ? double.Parse(positional[1], CultureInfo.InvariantCulture) : PanelHarvester.MaxCrossScore);


if (positional.Count >= 2 && positional[0] == "panel-dump")
{
    var src = FrameLoader.FromPng(positional[1]);
    var sh = options.TryGetValue("--screen-height", out var shText) ? int.Parse(shText, CultureInfo.InvariantCulture) : src.Height;
    PanelDump.Print(FrameNormalizer.ToReference(src, sh).Frame, positional.Count > 2 && positional[2] == "cells");
    return 0;
}

IReadOnlyList<int> resampleHeights = [];
if (options.TryGetValue("--resample", out var spec))
{
    try
    {
        resampleHeights = Resampling.ParseHeights(spec);
    }
    catch (FormatException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
}
if (positional.Count != 1 || options.ContainsKey("--screen-height"))
{
    Console.Error.WriteLine(Usage);
    return 2;
}

var folder = positional[0];
if (!Directory.Exists(folder))
{
    Console.Error.WriteLine($"folder not found: {folder}");
    return 2;
}

var pairs = Directory.EnumerateFiles(folder, "*.png")
    .Order(StringComparer.OrdinalIgnoreCase)
    .Select(png => (Png: png, Json: Path.ChangeExtension(png, ".expected.json")))
    .Where(p => File.Exists(p.Json) && Path.GetFileName(p.Png).Contains(match, StringComparison.OrdinalIgnoreCase))
    .ToList();
if (pairs.Count == 0)
{
    Console.Error.WriteLine($"no *.png with a matching *.expected.json in {folder}");
    return 2;
}

var digitSet = TemplateSet.Load(digitsFolder);
var iconSet = TemplateSet.Load(iconsFolder);
if (digitSet.Templates.Count == 0 || iconSet.Templates.Count == 0)
{
    Console.Error.WriteLine($"no templates in {templates} (digits: {digitSet.Templates.Count}, icons: {iconSet.Templates.Count}); run ReaderEval harvest first");
    return 2;
}
Console.WriteLine($"templates: {templates} ({digitSet.Templates.Count} digit, {iconSet.Templates.Count} icon)");
Console.WriteLine($"trained characters: {string.Join(" ", digitSet.TrainedNames.Order(StringComparer.Ordinal))}; icons: {string.Join(" ", iconSet.TrainedNames.Order(StringComparer.Ordinal))}");

var pingReader = new TemplatePingReader(digitSet, iconSet) { LearnedFinderEvery = 1 }; // frames here are unrelated: no waiting between tries
IPingReader scoredPingReader = pingReader;
// --panel-templates may name several folders separated by ';' (e.g. the Argo and Hyun sets): their union is read.
var panelSet = new TemplateSet();
foreach (var folderPart in panelFolder.Split(';', StringSplitOptions.RemoveEmptyEntries))
    foreach (var t in TemplateSet.Load(folderPart).Templates) panelSet.Add(t);
var panelReader = panelSet.Templates.Count == 0 ? null : new TemplatePanelReader(panelSet);
Console.WriteLine(panelReader is null
    ? $"no panel templates in {panelFolder}: every panel row counts as missed (run ReaderEval harvest-panel)"
    : $"panel templates: {panelFolder} ({panelSet.Templates.Count}); trained: {string.Join(" ", panelSet.TrainedNames.Order(StringComparer.Ordinal))}");
if (panelReader?.IncompleteWarning is { } panelIncomplete)
    Console.WriteLine($"{panelIncomplete}: every panel reads Unclear");
if (panelReader?.LetterWarning is { } panelLetters)
    Console.WriteLine(panelLetters);
if (panelReader is not null)
    Console.WriteLine($"panel names refused for untrained letters (UnsafeNames): {(panelReader.UnsafeNames.Count == 0 ? "none" : string.Join(" ", panelReader.UnsafeNames.Order(StringComparer.Ordinal)))}");
if (pingReader.IncompleteWarning is { } incomplete)
    Console.WriteLine(incomplete);
Console.WriteLine("SELF-TRAINED: if the templates were harvested from these screenshots, a pass shows the pipeline works, not a measured accuracy (see leave-one-tag-out below)");
Console.WriteLine();

var labelled = pairs.Select(p => (Frame: FrameLoader.FromPng(p.Png), Expected: Expected.Load(p.Json))).ToList();

// Native height first (null), then each resample height.
var allPassed = true;
foreach (var height in new int?[] { null }.Concat(resampleHeights.Select(h => (int?)h)))
{
    var cases = new List<(Expected, IReadOnlyList<PingReading>, PanelReading?)>();
    var panelCases = new List<PanelEval.PanelCase>();
    var caseIndex = 0;
    foreach (var (original, expected) in labelled)
    {
        var (frame, screenHeight) = height is { } h
            ? Resampling.ResampleCase(original, expected.ScreenHeight, h)
            : (original, expected.ScreenHeight ?? original.Height);
        var pings = new ScaleAwarePingReader(scoredPingReader, _ => screenHeight).Read(frame);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var panel = panelReader is null ? null : new ScaleAwarePanelReader(panelReader, _ => screenHeight).Read(frame);
        watch.Stop();
        cases.Add((expected, pings, panel));
        if (expected.Panel is not null && panelReader is not null)
            panelCases.Add(new(Path.GetFileName(pairs[caseIndex].Png), expected, panel,
                height is null ? PanelEval.DescribeLines(panelReader) : null, panelReader.LastUnclearReason, watch.ElapsedMilliseconds));
        caseIndex++;
    }
    var title = height is { } t ? $"resampled to {t}" : "native height";
    allPassed &= PrintReport(title, EvalScorer.Score(cases, OreCatalog.Default));
    // A panel with harvest labels beside it may have given the templates being scored.
    var selfTrained = pairs.Count(p => File.Exists(p.Png[..^".png".Length] + PanelEval.LabelSuffix));
    if (panelCases.Count > 0) allPassed &= PanelEval.Report(title, panelCases, selfTrained);
}

// Leave-one-tag-out at native height: each labelled tag read with templates from the other tags only.
var loo = LeaveOneOut.Run(pairs.Select((p, i) => (Path.GetFileName(p.Png),
    FrameNormalizer.ToReference(labelled[i].Frame, labelled[i].Expected.ScreenHeight ?? labelled[i].Frame.Height).Frame,
    labelled[i].Expected)).ToList(), iconSet);
Console.WriteLine("== leave-one-tag-out (native height, glyphs only) ==");
foreach (var r in loo)
    Console.WriteLine($"{r.Name}: expected '{r.Expected}', read '{r.Read}'  correct {r.Correct}, '?' {r.Doubtful}, WRONG {r.Wrong}{(r.Untrained.Length > 0 ? $"  (no template for: {r.Untrained})" : "")}");
Console.WriteLine($"glyphs: correct {loo.Sum(r => r.Correct)}, '?' {loo.Sum(r => r.Doubtful)}, WRONG {loo.Sum(r => r.Wrong)} of {loo.Sum(r => r.Expected.Length)}");

// Leave-one-panel-out: each labelled panel read with templates harvested from the other labelled panels.
var panelLabels = pairs.Select(p => p.Png[..^".png".Length] + PanelEval.LabelSuffix).Where(File.Exists).ToList();
if (panelLabels.Count > 1)
    PanelEval.LeaveOneOut(panelLabels, l => Expected.Load(l[..^PanelEval.LabelSuffix.Length] + ".expected.json"));
Console.WriteLine();
return allPassed ? 0 : 1;

bool PrintReport(string title, EvalReport report)
{
    Console.WriteLine($"== {title} ==");
    Console.WriteLine($"pings exact     {report.PingsExact}/{report.PingsExpected}");
    Console.WriteLine($"wrong ore       {report.WrongOre}");
    Console.WriteLine($"panels          {report.PanelsExpected}{(panelReader is null ? " (no panel reader yet: Task 12)" : "")}");
    Console.WriteLine($"panel rows      {report.PanelRowsExact}/{report.PanelRowsExpected}");
    Console.WriteLine($"panel wrong values {report.PanelWrongValue}");
    Console.WriteLine();
    foreach (var miss in report.Misses)
    {
        // Misses say "case N"; name the file instead.
        var text = miss;
        if (miss.StartsWith("case ", StringComparison.Ordinal))
        {
            var end = miss.IndexOf(' ', 5);
            if (end > 5 && int.TryParse(miss[5..end], out var n) && n >= 1 && n <= pairs.Count)
                text = Path.GetFileName(pairs[n - 1].Png) + miss[end..];
        }
        Console.WriteLine(text);
    }
    Console.WriteLine();
    var pingGate = report.WrongOre == 0 && report.PingsExact * 100L >= EvalScorer.GatePercent * (long)report.PingsExpected;
    Console.WriteLine($"{(pingGate ? "PING GATE PASSED" : "PING GATE FAILED")} ({title})");
    Console.WriteLine($"{(report.GatePassed ? "GATE PASSED" : "GATE FAILED")} ({title})");
    Console.WriteLine();
    return report.GatePassed;
}

int Harvest()
{
    if (positional.Count != 7 || options.ContainsKey("--resample"))
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }
    var png = positional[1];
    var text = positional[6];
    var numbers = new int[4];
    for (var k = 0; k < 4; k++)
    {
        if (!int.TryParse(positional[2 + k], NumberStyles.Integer, CultureInfo.InvariantCulture, out numbers[k]) || (k >= 2 && numbers[k] <= 0))
        {
            Console.Error.WriteLine($"bad region number \"{positional[2 + k]}\"");
            return 2;
        }
    }
    if (!File.Exists(png))
    {
        Console.Error.WriteLine($"file not found: {png}");
        return 2;
    }

    var original = FrameLoader.FromPng(png);
    var screenHeight = original.Height;
    if (options.TryGetValue("--screen-height", out var sh) && (!int.TryParse(sh, out screenHeight) || screenHeight <= 0))
    {
        Console.Error.WriteLine($"bad --screen-height \"{sh}\"");
        return 2;
    }
    var normalized = FrameNormalizer.ToReference(original, screenHeight);
    var f = normalized.Factor;
    var x0 = (int)Math.Floor(numbers[0] * f);
    var y0 = (int)Math.Floor(numbers[1] * f);
    var region = new PixelRect(x0, y0, (int)Math.Ceiling((numbers[0] + numbers[2]) * f) - x0, (int)Math.Ceiling((numbers[1] + numbers[3]) * f) - y0);

    try
    {
        if (text.StartsWith("icon:", StringComparison.Ordinal))
        {
            var set = TemplateSet.Load(iconsFolder);
            set.Add(TemplateHarvester.HarvestIcon(normalized.Frame, region, text["icon:".Length..]));
            set.Save(iconsFolder);
            Console.WriteLine($"saved icon \"{text["icon:".Length..]}\" to {iconsFolder} ({set.Templates.Count} icon templates)");
        }
        else
        {
            var set = TemplateSet.Load(digitsFolder);
            foreach (var g in TemplateHarvester.HarvestText(normalized.Frame, region, text))
                set.Add(g);
            set.Save(digitsFolder);
            Console.WriteLine($"saved {text.Length} glyphs \"{text}\" to {digitsFolder} ({set.Templates.Count} digit templates)");
        }
    }
    catch (InvalidOperationException ex)
    {
        Console.Error.WriteLine($"refused: {ex.Message}");
        return 1;
    }
    return 0;
}
