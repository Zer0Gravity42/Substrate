using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.Core.Refining;

/// <summary>What the band under a work-order panel's header bar says the panel is.</summary>
public enum RefineryPanelKind
{
    /// <summary>Not made out.</summary>
    None,

    /// <summary>An order being set up: method, rows, total cost and processing time (the quote).</summary>
    Setup,

    /// <summary>An order running: its number, rows and the time remaining.</summary>
    Processing,

    /// <summary>An order done and waiting to be collected.</summary>
    Completed,
}

/// <summary>
/// One work-order panel's header bar as found on the screen: where it is (its width is the panel's width, and every field
/// in the panel sits at a fixed place measured in that width) and what kind of panel the band under it says it is.
/// </summary>
public sealed record RefineryBar(PixelRect Bar, RefineryPanelKind Kind, RefineryTheme Theme = RefineryTheme.Levski);

/// <summary>
/// How a terminal dresses its panels: Levski's light grey bar over each, with the state's colour in a band under it, or
/// the rest stops' hatched block at each panel's top left (the "bar" is then where Levski's would stand).
/// </summary>
public enum RefineryTheme
{
    Levski,
    Pyro,
}

/// <summary>
/// One material row of a panel. Unknowns are -1 (counts) or "" (names). SETUP rows carry Quantity (cSCU in the hold);
/// PROCESSING rows carry ToDo and Done instead. Yield is the cSCU that comes out (-1 for "--": not refined).
/// </summary>
public sealed record RefineryRowReading(string Material, int Quality, int Quantity, int Yield, int ToDo = -1, int Done = -1)
{
    /// <summary>The raw text the row was read from, for the tools; not compared.</summary>
    public string Text { get; init; } = "";

    public bool Equals(RefineryRowReading? other) =>
        other is not null && Material == other.Material && Quality == other.Quality && Quantity == other.Quantity &&
        Yield == other.Yield && ToDo == other.ToDo && Done == other.Done;

    public override int GetHashCode() => HashCode.Combine(Material, Quality, Quantity, Yield, ToDo, Done);
}

/// <summary>
/// One work-order panel as read. Seconds is the processing time on a SETUP panel and the time remaining on a PROCESSING
/// one. Cost is in aUEC. YieldSoFar is in cSCU. -1 / "" where not read.
/// </summary>
public sealed record RefineryPanelReading(
    RefineryPanelKind Kind,
    int OrderNumber,
    string Method,
    double Cost,
    int Seconds,
    double YieldSoFar,
    IReadOnlyList<RefineryRowReading> Rows)
{
    /// <summary>Where the panel's bar was, in frame pixels (for the tools; not compared).</summary>
    public PixelRect Bar { get; init; }

    /// <summary>SETUP only: IN MANIFEST and TO REFINE (cSCU); -1 where not read.</summary>
    public int Manifest { get; init; } = -1;

    public int ToRefine { get; init; } = -1;

    /// <summary>SETUP only: the method as read, before it was matched to a name (for the tools).</summary>
    public string MethodText { get; init; } = "";
}

/// <summary>
/// One look at a refinery terminal: its panels left to right, the station name over them as read (raw), and whether the
/// "WORK ORDER DELIVERED" notice was on screen.
/// </summary>
public sealed record RefineryScreenReading(IReadOnlyList<RefineryPanelReading> Panels, string StationText, bool Delivered)
{
    /// <summary>The station's CURRENT CAPACITY in percent; -1 where not read.</summary>
    public int Capacity { get; init; } = -1;

    /// <summary>The station's workload: light 0, moderate 1, heavy 2, extreme 3; -1 where not read.</summary>
    public int Workload { get; init; } = -1;

    public static readonly RefineryScreenReading Empty = new([], "", false);
}

/// <summary>
/// Reads a refinery terminal off a captured frame (screen pixels only). Two steps, so the cheap one can run while the
/// player is merely near a refinery: <see cref="FindBars"/> looks for work-order header bars; only when it finds some does
/// <see cref="Read"/> read fields. Both never throw.
/// </summary>
public interface IRefineryScreenReader
{
    /// <summary>The work-order header bars in the frame, left to right; empty when no terminal is up.</summary>
    IReadOnlyList<RefineryBar> FindBars(Frame frame);

    /// <summary>
    /// Reads the panels under <paramref name="bars"/> and the station name over them; with <paramref name="lookForNotice"/>,
    /// also whether "WORK ORDER DELIVERED" stands on screen (bars or none).
    /// </summary>
    RefineryScreenReading Read(Frame frame, IReadOnlyList<RefineryBar> bars, bool lookForNotice);
}
