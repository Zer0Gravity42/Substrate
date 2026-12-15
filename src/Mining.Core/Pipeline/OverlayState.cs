using Mining.Core.Alerts;
using Mining.Core.Analysis;
using Mining.Core.Health;
using Mining.Core.Overlay;
using Mining.Core.Pricing;
using Mining.Core.Reading;

namespace Mining.Core.Pipeline;

public enum EngineStatus { Active, GameNotFocused, CannotCapture, ReaderError, ResolutionTooLow }

public sealed record PingView(PingResult Result, TagView Tag);

/// <summary>
/// A row's player-market figure: the typical (median) price per SCU, the row's value at that price
/// (same SCU and refinery yield as the in-game figure) and its short text, and the sell listings it was
/// taken from. ReplacesInGame is true in <see cref="PriceMode.MarketOnly"/>, where the row value is this figure.
/// </summary>
public sealed record MarketFigure(decimal PerScu, decimal Value, string Text, IReadOnlyList<MarketListing> Listings, bool ReplacesInGame);

/// <summary>
/// How a row's in-game value was worked out: the buyer and its price per SCU, and the refinery yield applied with where
/// that yield came from. Terminal is empty when the price is UEX's general one (no recent terminal report).
/// </summary>
public sealed record RowSale(string Terminal, decimal PricePerScu, double YieldPercent, YieldSource YieldSource);

/// <summary>
/// RowValues is aligned with Reading.Rows: formatted value text such as "163k", or null for inert rows,
/// when prices are off, or when no price exists. In <see cref="PriceMode.MarketOnly"/> a row with a market
/// figure has the market text here. RowMarkets, when not null, is aligned the same way: the market figure
/// shown for each row, or null. Summary is null when the panel is not valid.
/// Pending: the panel read as valid once and waits for the next read to agree (see <see cref="ReadConfirmer"/>);
/// it then carries <see cref="PendingValidation"/>, no summary and no values, so it is never shown, alerted or logged.
/// </summary>
public sealed record PanelView(PanelReading Reading, PanelValidation Validation, PanelSummary? Summary, IReadOnlyList<string?> RowValues,
    IReadOnlyList<MarketFigure?>? RowMarkets = null, bool Pending = false, IReadOnlyList<RowSale?>? RowSales = null)
{
    /// <summary>The validation of a pending panel: not (yet) valid.</summary>
    public static readonly PanelValidation PendingValidation = new(false, "Waiting for a second, agreeing read");


    /// <summary>The row's market figure, or null.</summary>
    public MarketFigure? MarketAt(int row) =>
        RowMarkets is { } m && row >= 0 && row < m.Count ? m[row] : null;

    /// <summary>
    /// The value text for row <paramref name="row"/>: "≈ 163k", "≈ 163k · ≈ market 2.1M" when a market figure
    /// shows beside the in-game one, "≈ market 2.1M" when it replaces it, or null when there is no value.
    /// The market figure is always marked approximate: it is a rough median of player asking prices.
    /// </summary>
    public string? ValueText(int row)
    {
        var inGame = row >= 0 && row < RowValues.Count ? RowValues[row] : null;
        if (MarketAt(row) is { } market)
        {
            if (market.ReplacesInGame || string.IsNullOrEmpty(inGame))
                return $"≈ market {market.Text}";
            return $"≈ {inGame} · ≈ market {market.Text}";
        }
        return string.IsNullOrEmpty(inGame) ? null : $"≈ {inGame}";
    }
}

/// <summary>
/// What the overlay should show after one tick. Pings are ordered nearest the frame centre first.
/// LogFaulted is true from a failed session-log write until a later write succeeds.
/// Doubt says why this tick's panel look was hard for the reader (see <see cref="ReadDoubt"/>), or null.
/// </summary>
public sealed record OverlayState(EngineStatus Status, string? StatusDetail, IReadOnlyList<PingView> Pings, PanelView? Panel,
    HealthSnapshot Health, IReadOnlyList<Alert> NewAlerts, bool LogFaulted = false, ReadDoubt? Doubt = null);
