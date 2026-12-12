using System.Globalization;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

/// <summary>
/// Why a tick's panel look was hard for the reader, with the raw look itself. These are the frames worth keeping for
/// training: a look the reader read cleanly teaches it nothing new. Null on a tick where nothing was hard.
/// </summary>
public sealed record ReadDoubt(string Reason, PanelReading Look)
{
    /// <summary>The look disagrees with what the steadier settled on for the same rock.</summary>
    public const string Corrected = "corrected";

    /// <summary>The steadier settled, and the rock checks held the reading back.</summary>
    public const string Held = "held";

    /// <summary>The seat's labels were found, and no figure was read off them.</summary>
    public const string NoFigures = "no figures";

    /// <summary>
    /// The doubt about one look: <paramref name="look"/> is what the reader read this tick, <paramref name="settled"/> what the
    /// steadier made of it (null while settling), <paramref name="held"/> what the rock checks let through. Only readers that
    /// name their seat are judged; a look still settling is not hard.
    /// </summary>
    public static ReadDoubt? Of(PanelReading? look, PanelReading? settled, PanelReading? held)
    {
        if (look is not { Seat: not '\0' }) return null;
        if (NoFigureRead(look)) return new ReadDoubt(NoFigures, look);
        if (settled is null) return null;
        if (held is null) return new ReadDoubt(Held, look);
        return Key(look) == Key(settled) ? null : new ReadDoubt(Corrected, look);
    }

    /// <summary>The look found the labels and read none of the figures.</summary>
    public static bool NoFigureRead(PanelReading look) =>
        look.Figures is { Count: > 0 } figures
            ? figures.All(f => !f.Placed || f.Likeness.Count == 0)
            : look.MassKg is null && look.ResistancePct is null && look.Instability is null;

    /// <summary>Everything a look says: the rock and badge, plus resistance and instability.</summary>
    private static string Key(PanelReading r) => string.Create(CultureInfo.InvariantCulture,
        $"{PanelKeys.Content(r)}|{r.ResistancePct:R}|{r.Instability:R}");
}
