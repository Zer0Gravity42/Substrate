using System.Text;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;
using Mining.Reader.Ocr;
using Mining.Reader.Panel;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.App.Services;

/// <summary>
/// Where the fonts are, and (for tests) how text recognition and the font digit set are made. Null members take the
/// app's defaults: <see cref="AppPaths.Fonts"/>, <see cref="OcrTextReader"/> (en-US) and <see cref="FontGlyphSynth.LoadDigits"/>.
/// </summary>
public sealed record ReaderSetupOptions(string? FontsFolder = null, Func<ITextReader>? CreateOcr = null,
    Func<string, TemplateSet>? SynthesiseDigits = null, string? GlyphNetPath = null, string? PanelTemplatesFolder = null,
    Func<bool>? GatacHud = null, bool TextRecognition = true);

/// <summary>
/// Builds the screen readers the same way ReaderEval does, each wrapped to read at the 2160 px reference with the
/// frame's own height as the UI height. A missing, empty or corrupt folder never throws: the reader runs with what it
/// has and the problem is listed in <see cref="Warnings"/>.
/// <para>
/// Pings, decided once here (universal reader Task 6a):
/// <list type="bullet">
/// <item>Fonts found (Blender Pro in the fonts folder) and Windows text recognition available: two-reader mode. The
/// template reader matches the harvested templates ∪ the font-synthesised digits, and every number must also be read
/// identically by text recognition (<see cref="AgreeingPingReader"/>, uniqueness gate off: agreement replaces it).</item>
/// <item>Fonts missing: the v1 reader, unchanged (harvested templates only, the uniqueness check on), with a warning.
/// Text recognition is not started.</item>
/// <item>Text recognition unavailable (no en-US language pack, engine error): exactly the v1 reader too, with the
/// recogniser's own warning.</item>
/// </list>
/// Panels are read by one reader for every seat (see the panel part of Load). Building the font set (about 0.5 s) and the recogniser
/// takes time: call <see cref="Load"/> off the UI thread (see <see cref="ReaderStartup"/>). Dispose after the read loop
/// has stopped: it disposes text recognition.
/// </para>
/// </summary>
public sealed class ReaderSetup : IDisposable
{
    private readonly ITextReader? _ocr;

    private ReaderSetup(IPingReader ping, IPanelReader panel, IReadOnlyList<string> warnings, string description, ITextReader? ocr,
        bool twoReader, string modeText, IReadOnlyList<char> untrained, int pingDigitTemplates, IReadOnlyList<string> status)
    {
        PingReader = ping;
        PanelReader = panel;
        Warnings = warnings;
        Description = description;
        _ocr = ocr;
        TwoReaderMode = twoReader;
        ModeText = modeText;
        UntrainedDigits = untrained;
        PingDigitTemplates = pingDigitTemplates;
        StatusLines = status;
    }

    /// <summary>Scale-aware ping reader (frame pixels in, frame pixels out).</summary>
    public IPingReader PingReader { get; }

    /// <summary>The template reader inside <see cref="PingReader"/> (reader A in two-reader mode, the v1 reader otherwise).</summary>
    public TemplatePingReader PingTemplates { get; private init; } = null!;

    /// <summary>Scale-aware panel reader, or one that never finds a panel when there are no panel templates.</summary>
    public IPanelReader PanelReader { get; }

    /// <summary>Why the readers cannot work fully, for the app window (one line each, so none hides another).</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Which characters are trained, per reader.</summary>
    public string Description { get; }

    /// <summary>Fonts found and text recognition available: every ping number needs both readers to agree.</summary>
    public bool TwoReaderMode { get; }

    /// <summary>"two-reader mode", or "v1 mode: &lt;why&gt;".</summary>
    public string ModeText { get; }

    /// <summary>Digits with no harvested template (in two-reader mode they come from the font templates alone).</summary>
    public IReadOnlyList<char> UntrainedDigits { get; }

    /// <summary>The digit templates the ping reader matches against (harvested, plus the font digits in two-reader mode).</summary>
    public int PingDigitTemplates { get; }

    /// <summary>The app window's reader status: mode, fonts, text recognition, trained digits, template counts.</summary>
    public IReadOnlyList<string> StatusLines { get; }

    /// <summary>Text recognition's warning right now (a timeout pause, a failed read), or null; null outside two-reader mode.</summary>
    public string? OcrWarning => TwoReaderMode ? _ocr?.Warning : null;

    /// <summary>Windows text recognition when it started (it needs the fonts too), else null: the refinery terminal reader reads with it.</summary>
    public ITextReader? TextReader => _ocr;

    /// <param name="uiHeight">The UI height of a frame; null = the frame's own height (live capture of the game window).</param>
    public static ReaderSetup Load(AppPaths paths, ReaderHealth health, OreCatalog catalog, Func<Frame, int>? uiHeight = null,
        ReaderSetupOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(catalog);
        options ??= new ReaderSetupOptions();
        var fontsFolder = options.FontsFolder ?? paths.Fonts;

        var warnings = new List<string>();
        var status = new List<string>();
        var text = new StringBuilder();

        var digits = LoadSet(paths.DigitTemplates, "digit", warnings);
        var icons = LoadSet(paths.IconTemplates, "icon", warnings);
        var untrained = TemplatePingReader.RequiredCharacters
            .Where(c => c != "," && !digits.TrainedNames.Contains(c)).Select(c => c[0]).ToList();

        // The plate tag reader (Argo marker at the default FOV, read by the glyph network) goes first when its weights are
        // there (models\glyphnet.bin beside the app, not in the repository); the readers below stay as its fallback. With it
        // loaded, missing fonts, digits or icons only weaken that fallback: they are listed in the status, not warned about
        // (a new install has none of them and still reads pings).
        var net = GlyphNet.TryLoad(options.GlyphNetPath ?? DefaultGlyphNetPath(paths), out var netProblem);

        // The line model (models\textline beside the panel templates): it reads the ping tags the template reader leaves,
        // on any HUD with no templates or fonts, reads the Gatac Hyun's panel (seat A) and names the rock rows on every seat.
        var panelFolder = options.PanelTemplatesFolder ?? paths.PanelTemplates;
        var models = Path.GetDirectoryName(Path.GetFullPath(panelFolder)) ?? ".";
        var lineFolder = Path.Combine(models, LineModelFolderName);
        var lineModel = Mining.Reader.Text.LineTextModel.TryLoad(lineFolder, out var lineWarning);
        var fallbackWarnings = net is null && lineModel is null ? warnings : [];

        // Fonts first: without them there is nothing for text recognition to agree with, so it is not started.
        // LoadDigits throws for fonts that are there but cannot be read, so they are reported as such, not as "not found".
        var font = SynthesiseDigits(options.SynthesiseDigits ?? FontGlyphSynth.LoadDigits, fontsFolder, out var fontProblem);
        ITextReader? ocr = null;
        string mode;
        if (font.Templates.Count == 0)
        {
            mode = fontProblem is null ? "v1 mode: fonts not found" : "v1 mode: fonts could not be read";
            fallbackWarnings.Add(fontProblem is null
                ? $"fonts not found in {fontsFolder}: Hyun and other ships will not read until they are copied there"
                : $"fonts in {fontsFolder} could not be read ({fontProblem}): Hyun and other ships will not read until they are fixed");
            status.Add(fontProblem is null ? $"Fonts: not found in {fontsFolder}" : $"Fonts: could not be read in {fontsFolder} ({fontProblem})");
            status.Add("Text recognition (OCR): not started (no fonts to agree with)");
        }
        else
        {
            status.Add($"Fonts: found in {fontsFolder} ({font.Templates.Count} font digit templates)");
            if (!options.TextRecognition)
            {
                // Off (the default): no recogniser is started, and the font digits are not used alone (they need the second read).
                mode = "v1 mode: Windows text recognition is off";
                status.Add("Text recognition (OCR): off (the setting is off by default; the text-line model is the second reader)");
            }
            else
            {
                ocr = CreateOcr(options.CreateOcr, out var ocrProblem);
                if (ocr is { Available: true })
                {
                    mode = "two-reader mode";
                    status.Add("Text recognition (OCR): available");
                }
                else
                {
                    mode = "v1 mode: Windows text recognition unavailable";
                    var why = ocrProblem ?? ocr?.Warning ?? "Windows text recognition is unavailable; the second reader is off.";
                    warnings.Add(why);
                    status.Add($"Text recognition (OCR): unavailable: {why}");
                }
            }
        }
        var twoReader = mode == "two-reader mode";

        if (net is not null && ocr is null && options.TextRecognition)
            ocr = CreateOcr(options.CreateOcr, out _);   // for its veto only; the mode text above is about the older readers

        IPingReader ping;
        TemplatePingReader templates;
        int pingDigits;
        if (twoReader)
        {
            var union = new TemplateSet();
            foreach (var t in digits.Templates) union.Add(t);
            foreach (var t in font.Templates) union.Add(t);
            pingDigits = union.Templates.Count;
            // The uniqueness gate is off: agreement replaces it (Task 4b ruling; 0 shared wrong agreements measured). In its
            // place, a glyph whose runner-up is a font-only digit must lead it by the wider measured margin (final review I1).
            templates = new TemplatePingReader(union, icons, health, catalog) { FontOnlyDigits = untrained };
            ping = new AgreeingPingReader(templates, ocr!, keepUniquenessGate: false, untrained, catalog);
            text.Append("Ping digits: ").Append(Trained(digits)).Append(" harvested + ").Append(font.Templates.Count).Append(" from the fonts");
            status.Add($"Digits from your screenshots: {Trained(digits)}"
                + (untrained.Count == 0 ? "" : $"; from the fonts only (read only when OCR agrees): {string.Join(" ", untrained)}"));
        }
        else
        {
            // Exactly v1: the harvested templates alone, the uniqueness check on while digits are missing.
            var v1 = new TemplatePingReader(digits, icons, health);
            templates = v1;
            ping = v1;
            pingDigits = digits.Templates.Count;
            text.Append("Ping digits: ").Append(Trained(digits));
            text.Append(v1.MissingCharacters.Count == 0 ? " (complete)" : $" (missing {string.Join(" ", v1.MissingCharacters)})");
            if (v1.IncompleteWarning is { } pingWarning)
                fallbackWarnings.Add($"{pingWarning}: every numeric ping reads \"Reading…\" until those digits have templates");
            status.Add($"Digits from your screenshots: {Trained(digits)}"
                + (v1.MissingCharacters.Count == 0 ? " (complete)" : $" (missing {string.Join(" ", v1.MissingCharacters)})"));
        }
        status.Insert(0, twoReader
            ? "Ping reader: two-reader mode (template matching and Windows text recognition must read the same number)"
            : $"Ping reader: {mode} (harvested templates only)");
        status.Insert(1, net is not null
            ? "Plate tag reader (Argo, default FOV): glyph network loaded; it reads the marker first, the readers below are its fallback"
            : $"Plate tag reader: off ({netProblem})");
        // The first readers: the plate tag reader, then the template reader. With no harvested digit templates the template
        // reader can read nothing and would only search every frame a second time, so it is left out.
        var noTemplates = !twoReader && digits.Templates.Count == 0;
        IPingReader? firstReaders = noTemplates && lineModel is not null ? null : ping;
        if (net is not null)
        {
            var plate = new PlateTagReader(net, ocr is { Available: true } ? ocr : null);
            firstReaders = firstReaders is null ? plate : new FallbackPingReader(plate, firstReaders);
        }
        // The line model, the reference's second reader: it reads the row of every number the first readers read (agreeing,
        // one read shows it; overruling, three reads), and reads the tags they leave (all of them on a new install of a HUD
        // the plate reader does not know); a number from it alone shows only once two later reads agree.
        if (lineModel is not null)
        {
            var lineReader = new LinePingReader((f, r) => { var l = lineModel.ReadLine(f, r); return (l.Text, l.Mean); }, catalog);
            ping = firstReaders is null ? lineReader : new SecondLookPingReader(firstReaders, lineReader, lineReader);
            status.Insert(2, firstReaders is null
                ? "Line model ping reader: on, reading alone (no harvested templates), on any ship and HUD colour"
                : noTemplates
                    ? "Line model ping reader: on; it checks the plate reader's numbers and reads the tags it leaves (no harvested templates), on any ship and HUD colour"
                    : "Line model ping reader: on; it checks the readers' numbers and reads the tags they leave, on any ship and HUD colour");
        }
        else
        {
            ping = firstReaders!;
            status.Insert(2, $"Line model ping reader: off ({lineWarning ?? "not loaded"}, {lineFolder}): pings need harvested templates");
        }
        text.Append("\nPing icons: ").Append(Trained(icons));
        if (icons.Templates.Count == 0)
            fallbackWarnings.Add($"no icon templates in {paths.IconTemplates}: no ping can be read");

        var panelSet = LoadSet(panelFolder, "panel", warnings);
        if (lineModel is null)
            status.Add($"Line model: {lineWarning ?? "not loaded"} ({lineFolder}): the Hyun's panel will not read");
        IPanelReader panel;
        if (panelSet.Templates.Count == 0)
        {
            panel = new NoPanelReader();
            text.Append("\nPanel: no templates");
            warnings.Add($"no panel templates in {panelFolder}: the scan panel is not read");
        }
        else
        {
            var reader = new TemplatePanelReader(panelSet, health, catalog, "Argo");
            panel = new ScaleAwarePanelReader(reader, uiHeight);
            // One panel reader for every seat (the reference method): the label column names the seat, its layout places
            // the fields, numerals are read by shape and settled over looks, and the Hyun's seat (A) is read by the line
            // model. Its shapes lie beside the panel templates (models\panel-columns, models\panel-numerals), cut from the
            // owner's frames. Without them the header-located template reader above stays.
            var columns = Mining.Reader.Panel.Shape.LabelColumnShape.LoadFolder(Path.Combine(models, "panel-columns"));
            var numerals = Mining.Reader.Panel.Shape.NumeralShapes.LoadFolder(Path.Combine(models, "panel-numerals"));
            // True when the shape reader names the rows with the line model or text recognition, not the template letters.
            var namesNotByLetters = false;
            if (columns.Count > 0 && numerals.Count > 0)
            {
                namesNotByLetters = lineModel is not null || ocr is { Available: true };
                var lineSeats = Mining.Reader.Panel.Shape.ShapePanelReader.LineSeats.ToHashSet();
                var otherSeats = Mining.Reader.Panel.Shape.PanelLayouts.Default.ByLetter.Keys.Where(k => !lineSeats.Contains(k)).ToHashSet();
                // The seats of the ship in use are looked for first (the Loadout page's ship until the game log names it).
                Func<IReadOnlySet<char>?>? preferred = options.GatacHud is { } gatac ? () => gatac() ? lineSeats : otherSeats : null;
                var shape = new Mining.Reader.Panel.Shape.ShapePanelReader(panelSet, columns, numerals, health, catalog,
                    lineReader: ocr is { Available: true } ? new OcrPanelText(ocr) : null,
                    words: Mining.Reader.Panel.Shape.LabelColumnShape.LoadWords(Path.Combine(models, "panel-columns")),
                    preferredSeats: preferred,
                    lineText: lineModel is null ? null : new Mining.Reader.Panel.LineModelPanelText(lineModel))
                {
                    // With no panel on screen a full search every second and a half, glances at the last panel's place
                    // between (the reference's schedule): the pings are read on every tick meanwhile.
                    SearchRest = TimeSpan.FromSeconds(1.5),
                };
                panel = new ScaleAwarePanelReader(shape, uiHeight);
                status.Add($"Panel reader: label-column shapes for seats {shape.Seats}, numerals {string.Join(", ", numerals.Keys)}; names by "
                    + (lineModel is not null ? "the line model" : ocr is { Available: true } ? "text recognition" : "template letters (no line model or text recognition: turret names will not read)"));
                if (!shape.Seats.Contains('A'))
                    status.Add($"Panel reader: no Hyun label column ({Path.Combine(models, "panel-columns", "A.col")}): the Hyun's panel will not read");
            }
            else status.Add($"Panel reader: no label-column shapes in {Path.Combine(models, "panel-columns")}: the header-located template reader reads the panel");
            text.Append("\nPanel (Argo): ").Append(panelSet.Templates.Count).Append(" templates, trained ").Append(Trained(panelSet));
            text.Append(reader.MissingCharacters.Count == 0 ? "" : $" (missing {string.Join(" ", reader.MissingCharacters)})");
            if (reader.IncompleteWarning is { } panelWarning)
                warnings.Add($"{panelWarning}: every panel reads unclear");
            // Missing letters only matter when the template letters read the names.
            if (!namesNotByLetters && reader.LetterWarning is { } letters)
                warnings.Add(letters);
        }
        status.Add($"Panel templates read from {panelFolder}");
        status.Add($"Templates: {digits.Templates.Count} harvested"
            + (twoReader ? $" + {font.Templates.Count} font" : "")
            + $" digit, {icons.Templates.Count} icon, {panelSet.Templates.Count} panel");

        return new ReaderSetup(new ScaleAwarePingReader(new StillValueFilter(ping), uiHeight), panel, warnings, text.ToString(), ocr, twoReader, mode,
            untrained, pingDigits, status) { PingTemplates = templates };
    }

    /// <summary>The line reader's model folder name (textline.onnx and its character list), beside the panel templates.</summary>
    public const string LineModelFolderName = "textline";

    /// <summary>Where the glyph network's weights are looked for: <c>models\glyphnet.bin</c> beside the app, then in the app's data folder.</summary>
    public static string DefaultGlyphNetPath(AppPaths paths)
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "models", "glyphnet.bin");
        return File.Exists(beside) ? beside : Path.Combine(paths.Root, "models", "glyphnet.bin");
    }

    /// <summary>
    /// Where the scan-panel templates are read from: <c>models\panel</c> beside the app when it holds any (the set built from
    /// the labelled panels of both Argo seat sizes, copied there by the build from the git-ignored <c>models\panel</c> of the
    /// repository, so no install step is needed), else the user's own <see cref="AppPaths.PanelTemplates"/>.
    /// </summary>
    public static string DefaultPanelTemplatesFolder(AppPaths paths, string? baseDirectory = null)
    {
        var beside = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, "models", "panel");
        try
        {
            if (Directory.Exists(beside) && Directory.EnumerateFiles(beside).Any())
                return beside;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // fall through to the user's folder
        }
        return paths.PanelTemplates;
    }

    /// <summary>Disposes text recognition (its worker thread). Call after the read loop has stopped.</summary>
    public void Dispose() => (_ocr as IDisposable)?.Dispose();

    private static TemplateSet SynthesiseDigits(Func<string, TemplateSet> synthesise, string folder, out string? problem)
    {
        problem = null;
        try
        {
            return synthesise(folder);
        }
        catch (Exception ex)
        {
            problem = $"{ex.GetType().Name}: {ex.Message}";
            return new TemplateSet();
        }
    }

    private static ITextReader? CreateOcr(Func<ITextReader>? create, out string? problem)
    {
        problem = null;
        try
        {
            return create is null ? new OcrTextReader() : create();
        }
        catch (Exception ex)
        {
            problem = $"Windows text recognition could not start ({ex.GetType().Name}: {ex.Message}); the second reader is off.";
            return null;
        }
    }

    private static TemplateSet LoadSet(string folder, string what, List<string> warnings)
    {
        try
        {
            return TemplateSet.Load(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            warnings.Add($"could not load the {what} templates in {folder}: {ex.Message}");
            return new TemplateSet();
        }
    }

    private static string Trained(TemplateSet set) =>
        set.Templates.Count == 0 ? "none" : string.Join(" ", set.TrainedNames.Order(StringComparer.Ordinal));

    private sealed class NoPanelReader : IPanelReader
    {
        public PanelReading? Read(Frame f) => null;
    }
}
