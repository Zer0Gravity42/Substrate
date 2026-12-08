using Mining.App.Overlay;
using Mining.Core.Analysis;
using Mining.Core.Config;
using Mining.Core.Pipeline;
using Mining.Core.Reading;

namespace Mining.App.Tests;

public class PanelGeometryTests
{
    private const int W = 3840, H = 2160;
    private const int BadgeDx = 20, BadgeDy = 100;

    /// <summary>
    /// A panel at (x, y) found by its label column: three rows 30 px apart from 200 below its top, a badge at
    /// (badgeDx, badgeDy) from its top-left unless <paramref name="badge"/> is false.
    /// </summary>
    private static PanelView Panel(int x, int y, char seat = 'W', double scale = 1.9, bool badge = true, bool valid = true,
        int badgeDx = BadgeDx, int badgeDy = BadgeDy, int[]? rowTops = null)
    {
        rowTops ??= [0, 30, 60];
        var composition = new List<CompositionRow>();
        var scu = new List<ScuRow>();
        for (var i = 0; i < rowTops.Length; i++)
        {
            var b = new PixelRect(x + 20, y + 200 + rowTops[i], 300, 12);
            composition.Add(new(30, "BEXALITE (RAW)", 850, b));
            scu.Add(new("Bexalite", false, 30, 850, 2.0, b));
        }
        var reading = new PanelReading(new PixelRect(x, y, 477, 641), 20000, 10, 1, Badge.Easy,
            badge ? new PixelRect(x + badgeDx, y + badgeDy, 80, 14) : default, valid ? 10 : null, valid ? composition : [], 0.9)
        {
            Anchored = true, Seat = seat, LabelScale = scale,
        };
        return valid
            ? new PanelView(reading, new PanelValidation(true, null), new PanelSummary(scu, scu[0]), ["1k", "1k", "1k"])
            : new PanelView(reading, new PanelValidation(false, "unclear"), null, []);
    }

    private static OverlayState State(PanelView? panel, EngineStatus status = EngineStatus.Active) =>
        Make.State(status, pings: [], panel: panel);

    private static PixelRect Moved(PixelRect r, int dx, int dy) => r with { X = r.X + dx, Y = r.Y + dy };

    [Fact]
    public void PitchIsTheSmallerOfTwoUnevenGaps()
    {
        // Final review, 2026-12-08: rows at 0/20/46 measured 26 (the larger gap), a row low by the fourth row.
        Assert.Equal(20, PanelGeometry.Measure(Panel(3021, 836, rowTops: [0, 20, 46]), W, H)!.RowPitch);
    }

    [Fact]
    public void AnOddFirstPitchIsCorrectedByLaterReads()
    {
        var g = new PanelGeometry();
        g.Update(State(Panel(3021, 836, rowTops: [0, 26, 52])), W, H);
        g.Update(State(Panel(3021, 836)), W, H);
        Assert.Equal(30, g.Update(State(Panel(3021, 836)), W, H)!.RowPitch);
    }

    [Fact]
    public void OneOddReadDoesNotMoveTheGrid()
    {
        var g = new PanelGeometry();
        g.Update(State(Panel(3021, 836)), W, H);
        g.Update(State(Panel(3021, 836)), W, H);
        Assert.Equal(30, g.Update(State(Panel(3021, 836, rowTops: [0, 26, 52])), W, H)!.RowPitch);
    }

    [Fact]
    public void PlacesFromThisRead()
    {
        var panel = Panel(3021, 836);
        var pin = new PanelGeometry().Update(State(panel), W, H);

        var measured = PanelGeometry.Measure(panel, W, H)!;
        Assert.NotNull(pin);
        Assert.Equal(measured.Bounds, pin.Bounds);
        Assert.Equal(measured.FirstRow, pin.FirstRow);
        Assert.Equal(measured.Badge, pin.Badge);
        Assert.Equal(new PixelRect(3021 + BadgeDx, 836 + BadgeDy, 80, 14), pin.Badge);
    }

    [Fact]
    public void MovesByExactlyTheReadsShift()
    {
        var geometry = new PanelGeometry();
        var first = geometry.Update(State(Panel(3021, 836)), W, H)!;
        var second = geometry.Update(State(Panel(3021 + 12, 836 - 7)), W, H)!;

        Assert.Equal(Moved(first.Bounds, 12, -7), second.Bounds);
        Assert.Equal(Moved(first.FirstRow!.Value, 12, -7), second.FirstRow);
        Assert.Equal(Moved(first.Badge!.Value, 12, -7), second.Badge);
        Assert.Equal(first.RowPitch, second.RowPitch);
    }

    [Fact]
    public void MoveUnderDeadbandKeepsPlace()
    {
        var geometry = new PanelGeometry();
        var first = geometry.Update(State(Panel(3021, 836)), W, H)!;
        var nudged = Panel(3022, 835);
        var second = geometry.Update(State(nudged), W, H)!;

        Assert.Equal(first, second);
        Assert.Equal((1, -1), geometry.Unapplied(nudged.Reading.Bounds));
    }

    [Fact]
    public void MissingBadgeUsesSameSeatMemory()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836)), W, H);
        var second = geometry.Update(State(Panel(3021 + 30, 836 + 20, badge: false)), W, H)!;

        Assert.Equal(new PixelRect(3051 + BadgeDx, 856 + BadgeDy, 80, 14), second.Badge);
    }

    [Fact]
    public void SeatChangeLeavesNoOldOffsets()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(2657, 974, seat: 'Q', scale: 1.47)), W, H);
        var second = geometry.Update(State(Panel(3021, 836, seat: 'W', scale: 1.47, badge: false)), W, H)!;

        Assert.True(second.BadgeGuessed);
        Assert.NotEqual(new PixelRect(3021 + BadgeDx, 836 + BadgeDy, 80, 14), second.Badge);
    }

    [Fact]
    public void AnUnreadBadgeIsPlacedWhereTheGameDrawsItInThePanel()
    {
        // Replay of both MOLE seats, 2026-12-08: no badge band was found, so no break pill was drawn at all. The game's badge bar
        // stands at 0.313 of the panel's height, 0.015 of its width in, 0.82 wide and 0.042 high (bottom seat: panel 477x641 at
        // 3021,836, bar 392x27 at 3028,1037).
        var panel = Panel(3021, 836, badge: false);
        var pin = new PanelGeometry().Update(State(panel), W, H)!;

        Assert.True(pin.BadgeGuessed);
        Assert.Equal(new PixelRect(3028, 1037, 391, 27), pin.Badge);
    }

    [Fact]
    public void AGuessedBadgeNeverReplacesARealOne()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836)), W, H);
        geometry.Update(State(Panel(3021, 836, badge: false)), W, H);
        var third = geometry.Update(State(Panel(3021, 836, badge: false)), W, H)!;

        Assert.False(third.BadgeGuessed);
        Assert.Equal(new PixelRect(3021 + BadgeDx, 836 + BadgeDy, 80, 14), third.Badge);
    }

    [Fact]
    public void ScaleChangeLeavesNoOldOffsets()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836, scale: 1.9)), W, H);
        var second = geometry.Update(State(Panel(3021, 836, scale: 1.5, badge: false)), W, H)!;

        Assert.True(second.BadgeGuessed); // no remembered badge: the game's own place
    }

    [Fact]
    public void ScaleWithinToleranceKeepsMemory()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836, scale: 1.90)), W, H);
        var second = geometry.Update(State(Panel(3021, 836, scale: 1.92, badge: false)), W, H)!;

        Assert.Equal(new PixelRect(3021 + BadgeDx, 836 + BadgeDy, 80, 14), second.Badge);
    }

    [Theory]
    [InlineData('\0', 1.9)]
    [InlineData('W', 0.0)]
    public void UnknownSeatNeverUsesMemory(char seat, double scale)
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836, seat: seat, scale: scale)), W, H);
        var second = geometry.Update(State(Panel(3021, 836, seat: seat, scale: scale, badge: false)), W, H)!;

        Assert.True(second.BadgeGuessed);
    }

    [Fact]
    public void FrameSizeChangeDropsMemory()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836)), W, H);
        var second = geometry.Update(State(Panel(2014, 557, badge: false)), 2560, 1440)!;

        Assert.True(second.BadgeGuessed);
    }

    [Fact]
    public void UnclearReadDoesNotUpdateMemory()
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836)), W, H);
        var unclear = Panel(3031, 841, valid: false, badgeDx: 60, badgeDy: 150);
        var middle = geometry.Update(State(unclear), W, H)!;
        var last = geometry.Update(State(Panel(3021, 836, badge: false)), W, H)!;

        Assert.Equal(unclear.Reading.Bounds, middle.Bounds);
        Assert.Equal(new PixelRect(3021 + BadgeDx, 836 + BadgeDy, 80, 14), last.Badge);
    }

    [Theory]
    [InlineData(PanelGeometry.GoneReads, false)]
    [InlineData(PanelGeometry.GoneReads - 1, true)]
    public void GoneForViewHoldDropsMemory(int gone, bool kept)
    {
        var geometry = new PanelGeometry();
        geometry.Update(State(Panel(3021, 836)), W, H);
        for (var i = 0; i < gone; i++)
            Assert.Null(geometry.Update(State(null), W, H));
        var last = geometry.Update(State(Panel(3021, 836, badge: false)), W, H)!;

        Assert.Equal(kept, !last.BadgeGuessed);
    }

    [Fact]
    public void InactiveReturnsNull()
    {
        Assert.Null(new PanelGeometry().Update(State(Panel(3021, 836), EngineStatus.GameNotFocused), W, H));
    }
}
