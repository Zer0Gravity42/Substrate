using System.Text;
using Mining.Core.Health;
using Mining.Core.Ores;
using Mining.Core.Pipeline;
using Mining.Core.Reading;
using Mining.Reader.Frames;
using Mining.Reader.Panel;
using Mining.Reader.Ping;
using Mining.Reader.Templates;

namespace Mining.App.Services;

/// <summary>
/// For tests and tools: where the glyph network and the panel templates are, and which seats to look for first. Null
/// members take the app's defaults.
/// </summary>
public sealed record ReaderSetupOptions(string? GlyphNetPath = null, string? PanelTemplatesFolder = null, Func<bool>? GatacHud = null);

/// <summary>
/// Builds the screen readers the same way ReaderEval does, each wrapped to read at the 2160 px reference with the
/// frame's own height as the UI height. A missing, empty or corrupt folder never throws: the reader runs with what it
/// has and the problem is listed in <see cref="Warnings"/>.
/// <para>
/// Pings: the plate tag reader (glyph network) first, then the template reader when there are harvested digits, and the
/// line model as the second look over both. Panels are read by one reader for every seat (see the panel part of Load).
/// Loading the models takes time: call <see cref="Load"/> off the UI thread (see <see cref="ReaderStartup"/>).
/// </para>
/// </summary>
public sealed class ReaderSetup : IDisposable
{
    private ReaderSetup(IPingReader ping, IPanelReader panel, IReadOnlyList<string> warnings, string description,
        IReadOnlyList<char> untrained, int pingDigitTemplates, IReadOnlyList<string> status)
    {
        PingReader = ping;
        PanelReader = panel;
        Warnings = warnings;
        Description = description;
        UntrainedDigits = untrained;
        PingDigitTemplates = pingDigitTemplates;
        StatusLines = status;
    }

    /// <summary>Scale-aware ping reader (frame pixels in, frame pixels out).</summary>
    public IPingReader PingReader { get; }

    /// <summary>The template reader inside <see cref="PingReader"/> (harvested digit templates).</summary>
    public TemplatePingReader PingTemplates { get; private init; } = null!;

    /// <summary>The line model reading one line of the refinery terminal; null when the model is not there.</summary>
    public Mining.Reader.Ping.LinePingReader.LineRead? TerminalLineRead { get; private init; }

    /// <summary>Scale-aware panel reader, or one that never finds a panel when there are no panel templates.</summary>
    public IPanelReader PanelReader { get; }

    /// <summary>Why the readers cannot work fully, for the app window (one line each, so none hides another).</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Which characters are trained, per reader.</summary>
    public string Description { get; }

    /// <summary>Digits with no harvested template.</summary>
    public IReadOnlyList<char> UntrainedDigits { get; }

    /// <summary>The digit templates the template ping reader matches against.</summary>
    public int PingDigitTemplates { get; }

    /// <summary>The app window's reader status: readers loaded, trained digits, template counts.</summary>
    public IReadOnlyList<string> StatusLines { get; }

    /// <param name="uiHeight">The UI height of a frame; null = the frame's own height (live capture of the game window).</param>
    public static ReaderSetup Load(AppPaths paths, ReaderHealth health, OreCatalog catalog, Func<Frame, int>? uiHeight = null,
        ReaderSetupOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(catalog);
        options ??= new ReaderSetupOptions();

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

        // The template reader: the harvested templates alone, the uniqueness check on while digits are missing.
        var templates = new TemplatePingReader(digits, icons, health);
        IPingReader ping = templates;
        var pingDigits = digits.Templates.Count;
        text.Append("Ping digits: ").Append(Trained(digits));
        text.Append(templates.MissingCharacters.Count == 0 ? " (complete)" : $" (missing {string.Join(" ", templates.MissingCharacters)})");
        if (templates.IncompleteWarning is { } pingWarning)
            fallbackWarnings.Add($"{pingWarning}: every numeric ping reads \"Reading…\" until those digits have templates");
        status.Add($"Digits from your screenshots: {Trained(digits)}"
            + (templates.MissingCharacters.Count == 0 ? " (complete)" : $" (missing {string.Join(" ", templates.MissingCharacters)})"));
        status.Insert(0, "Ping reader: template matching on harvested digits");
        status.Insert(1, net is not null
            ? "Plate tag reader (Argo, default FOV): glyph network loaded; it reads the marker first, the readers below are its fallback"
            : $"Plate tag reader: off ({netProblem})");
        // The first readers: the plate tag reader, then the template reader. With no harvested digit templates the template
        // reader can read nothing and would only search every frame a second time, so it is left out.
        var noTemplates = digits.Templates.Count == 0;
        IPingReader? firstReaders = noTemplates && lineModel is not null ? null : ping;
        if (net is not null)
        {
            var plate = new PlateTagReader(net);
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
                namesNotByLetters = lineModel is not null;
                var lineSeats = Mining.Reader.Panel.Shape.ShapePanelReader.LineSeats.ToHashSet();
                var otherSeats = Mining.Reader.Panel.Shape.PanelLayouts.Default.ByLetter.Keys.Where(k => !lineSeats.Contains(k)).ToHashSet();
                // The seats of the ship in use are looked for first (the Loadout page's ship until the game log names it).
                Func<IReadOnlySet<char>?>? preferred = options.GatacHud is { } gatac ? () => gatac() ? lineSeats : otherSeats : null;
                var shape = new Mining.Reader.Panel.Shape.ShapePanelReader(panelSet, columns, numerals, health, catalog,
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
                    + (lineModel is not null ? "the line model" : "template letters (no line model: turret names will not read)"));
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
        status.Add($"Templates: {digits.Templates.Count} harvested digit, {icons.Templates.Count} icon, {panelSet.Templates.Count} panel");

        return new ReaderSetup(new ScaleAwarePingReader(new StillValueFilter(ping), uiHeight), panel, warnings, text.ToString(), untrained, pingDigits, status)
        {
            PingTemplates = templates,
            TerminalLineRead = lineModel is null ? null : (f, r) => { var l = lineModel.ReadLineCubic(f, r); return (l.Text, l.Mean); },
        };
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

    /// <summary>Nothing to release now; kept so the read loop's shutdown stays the same.</summary>
    public void Dispose()
    {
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
