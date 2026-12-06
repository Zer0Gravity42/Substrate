# App window mock-ups

Static HTML mock-ups of the second-screen app window. Open any file by double-click; no server, no
network, no web fonts. The links at the top switch between the four states (clean read, waiting,
reader unsure, quality hit) and between layouts. Drag a window's bottom-right corner to resize it.

| File | Layout |
|---|---|
| `layout-a-single-page.html` | A. Single page: one scrolling page, ordered by what you need while the laser fires. 1100 x 800. |
| `layout-b-cards.html` | B. Cards: rock on the left, break analysis and loadout on the right, alerts / reader health / hotkeys along the bottom. 1100 x 800; stacks below about 820 px wide. |
| `layout-c-compact.html` | C. Compact: 520 x 900, docked beside the game; essentials on top, the rest in expanders. |
| `styles.css` | Shared look: the app's own colours (`src/Mining.App/App.xaml`) and the overlay's quality gold (`OverlayPalette.Gold`). Flat; no glow, gradient, shadow or animation. |

**Marking.** A dotted box with the label **sample** means the app has no such data today; the
value is a made-up placeholder. Plain text is data the app already has. Health counts, times, and
template counts are illustrative, but their source exists. Row values carry the sample mark too:
the source exists (see below), but the numbers in the mock-ups are made up.

The clean-read state uses a quality threshold of 980 so no row alerts. The quality-hit state uses
the default 800 (`Settings.QualityThreshold`), so row 1 (Savrilium Q967) alerts.

The rock is the owner's Argo MOLE scan: Savrilium, 76,862 kg, 68 %, 745.96, 51.12 SCU. The row SCU
(7.40 / 17.46 / 3.42 / 22.84) is what `ScuCalculator.Summarise` gives for those percentages
(percent / 100 x total, 2 dp).

## Where each element's data comes from

Columns: **Layouts** = where the element appears. **Today** = the code that already has it.
**Needed** = what is missing. "VM" = `src/Mining.App/ViewModels/MainViewModel.cs`.

### Status, verdict and power

| Element | Layouts | Today | Needed |
|---|---|---|---|
| Status line: "Reading", "Game not focused", etc. | A, B (title bar), C | VM `StatusText` from `OverlayState.Status` / `StatusDetail` | Nothing. |
| "no scan panel on screen" / "Waiting for a scan panel" | A, B, C | Derived: `OverlayState.Panel == null` while `Status == Active` | A wording only; no new data. |
| "Panel found, not confirmed" | A, C | Derived: `PanelView.Validation.IsValid == false` or `PanelView.Pending` | Nothing. |
| Health dot and "Reading well: 48 panels, 46 valid; ..." | A, B, C | VM `HealthLevel`, `HealthText` from `HealthSnapshot` (`Mining.Core/Health/ReaderHealth.cs`) | Nothing. |
| Panel read time (14:02:31) | A, B, C | VM `_lastPanelAt` (private; only inside `PanelLines` text) | Expose as its own property. |
| "two agreeing reads" | A | `ReadConfirmer`: a shown panel is never `Pending` | Nothing. |
| CANNOT MINE pill | A, B, C | `PanelReading.Badge == Badge.Impossible`, or `Settings.MaxMassKg` exceeded (same rule as `AlertEngine.OnPanel`). The overlay draws it (`BadgePillView`); the window only prints "Badge Impossible" in `PanelLines` | Expose a verdict property. Decide wording for `Medium`, `Other`, `Unknown` badges (see questions). |
| CAN MINE pill (Easy badge) | (not drawn; same slot) | `Badge.Easy` | Same as above. |
| "Solo: no" | A, B, C | Interpretation of the badge only | The badge is the game's own verdict; whether it means "solo" is unconfirmed (see questions). |
| "Max-mass check: off" | A, B | `Settings.MaxMassKg` (null = off) | Nothing. |
| "NO ROCK" grey pill (waiting) | B, C | Derived: no panel | Nothing. |
| Ideal power per head (75-83 %) **sample** | A, B, C | NEEDS NEW DATA | Ship loadout (which laser and modules on each head), each laser's power range and resistance/instability modifiers, each module's modifiers, and a break model (required power from mass and resistance; the charge window). Rock mass and resistance we already read. |
| "All 3 heads needed, one operator per head" **sample** | A, B, C | NEEDS NEW DATA | Same as ideal power, plus the ship's head count (MOLE: 3). |
| Effective vs required power, "resistance cuts power by ..." **sample** | A, B, C | NEEDS NEW DATA | Same break model and loadout stats. |
| "Power not worked out: mass not confirmed" | A, B, C | Derived: `PanelReading.MassKg == null` or panel invalid | Nothing beyond the break model itself. |

### Loadout and gadgets

| Element | Layouts | Today | Needed |
|---|---|---|---|
| Ship name "Argo MOLE" **sample** | A, B, C | Not known. Only the HUD colour (`Mining.Reader/Hud/HudColourTracker`, `KnownShipColours.ByShipLabel`) and `Settings.TrainingManufacturer` (HUD maker, not ship) | A ship setting, or reading the ship from Game.log. |
| Laser heads rows (Left / Middle / Right, laser, modules) **sample** | A, B, C | NEEDS NEW DATA | Loadout per head (setting the owner fills in, or read from Game.log), plus names. |
| "Needs 78 %" per head **sample** | A, B, C | NEEDS NEW DATA | Break model plus per-laser stats. |
| Gadget table (OptiMax, BoreMax, Sabir, ...; effect on this rock) **sample** | A, B, C | NEEDS NEW DATA | Each gadget's effect (resistance, instability, window size, etc.) and which gadgets the owner carries. |

### The rock

| Element | Layouts | Today | Needed |
|---|---|---|---|
| Mass (big number) | A, B, C | `PanelReading.MassKg` (`Mining.Core/Reading/PanelModels.cs`) | Nothing. |
| Resistance | A, B, C | `PanelReading.ResistancePct` (null when not read cleanly; the Argo's green module-modified value is not read) | Nothing. Only one resistance value: no "47 -> 35 %" before/after pair. |
| Instability | A, B, C | `PanelReading.Instability` (may be null) | Nothing. |
| Total SCU | A, B, C | `PanelReading.TotalScu` | Nothing. |
| "Top: Savrilium 17.46 SCU, Q580" | A, B, C | `PanelSummary.Top` (`Mining.Core/Analysis/ScuCalculator.cs`), same as the overlay's top line | Nothing. |
| Composition rows: %, ore, quality, SCU | A, B, C | `PanelSummary.Rows` (`ScuRow.Percent`, `OreName`, `Quality`, `Scu`, `IsInert`) | Nothing. |
| "(ore)" suffix | A | `CompositionRow.OreText` (as printed) | Nothing. |
| TARGET tag on a row | A, B, C ("T") | Derived: `Settings.TargetOres` against `ScuRow.OreName` | Nothing (the same check `AlertEngine` does). |
| TOP tag | A, B, C | `ReferenceEquals(row, PanelSummary.Top)` (VM already does this) | Nothing. |
| Quality-hit row highlight, "Q >= 800" tag | A, B, C | Derived: `row.Quality >= Settings.QualityThresholdFor(ore)` | Nothing. |
| Mass "not confirmed: the two readers disagree" | A, B, C | `TemplatePanelReader.LastUnclearReason` (`Mining.Reader/Panel`, a debug property) has the reason ("readers disagree", "mass reads '...'", "no MASS line read"). It is **not** carried to `PanelView`; the window today shows only the validator's reason ("Total SCU is missing or not positive.") | Carry the reader's reason, and which figure failed, into `PanelReading` or `PanelView`. |
| "Total: held back, needs the mass" | A, B, C | Derived: an unclear panel has `TotalScu == null` and no rows by design (`TemplatePanelReader`: a panel is read in full or not at all) | Nothing. |
| Resistance / instability still shown while mass is unconfirmed | A, B, C | `TemplatePanelReader.Unclear(...)` keeps resistance, instability and badge | Nothing. |
| "Weakest glyph 0.62" | A (health), B, C | `PanelReading.MinConfidence` | Nothing. |
| "Last rock (14:02:31): Savrilium, 51.12 SCU" | A, B, C | VM `_lastPanel`, `_lastPanelAt` (kept after the panel leaves) | Expose as properties. |
| Targets chips | A, B, C | `Settings.TargetOres`, VM `TargetSummary` | Nothing. |
| "Quality alert at Q800" | A | `Settings.QualityThreshold` (`QualityOverrides` per ore) | Nothing. |

### Value

| Element | Layouts | Today | Needed |
|---|---|---|---|
| Row value "≈ 120k" (numbers are **sample**) | A, B, C | `PanelView.RowValues` / `ValueText(i)`: `SellValue.Estimate(scu, PriceBook.RefinedPricePerScu, RefineryYield.PercentFor)` | Nothing; the mock-up figures are made up. |
| Rock value total "≈ 245k aUEC" (**sample**) | A, B, C | Not computed. `RowValues` are formatted strings only | Keep the decimal row values in `PanelView` and sum them. |
| Market figure / "no market figure" | A, B, C | `PanelView.RowMarkets` (`MarketFigure`), `Settings.PriceMode`, VM `MarketAgeText` | Nothing. |
| "Levski, best of Dinyx / Pyrometric / Ferron, no fees" | A, B, C | VM `RefineryNote` | Nothing. |
| "UEX prices 2 h 10 min old" | A, B, C | VM `PriceAgeText` (`PriceBook.FetchedAt`) | Nothing. |

### Alerts, pings, reader health, hotkeys

| Element | Layouts | Today | Needed |
|---|---|---|---|
| Quality-hit banner "Savrilium Q967 in row 1 meets 800" | A, B, C | `OverlayState.NewAlerts` with `AlertKind.QualityHit`, text "Savrilium, 967" (`Mining.Core/Alerts/AlertEngine.cs`) | The alert carries no row index; recompute from the rows (derived). Keep the banner until the rock changes (new UI state). |
| Alerts list with times | A, B, C (last one) | Alerts go to VM `Notices` as "HH:mm:ss  Alert: ..." (`AppHost.OnState`), mixed with other messages, 8 kept | A separate list of `Alert` (kind, text, time) in the VM. No new data. |
| Far-scan pings list | A, B (waiting), C (waiting) | VM `PingLines` (`PingView`: number, candidates, `TagKind`) | Nothing. Shown as rows instead of text lines. |
| Panels found / valid, pings read / unclear, ms per read, HUD scale, retries | A, B, C | `HealthSnapshot` | Nothing. |
| Mode (two-reader), plate-tag reader loaded | A, B, C | `ReaderSetup.StatusLines` -> VM `ReaderStatusText` | Pick the short fields out, or add short fields to `ReaderSetup`. |
| Template counts "214 + 40 font digit, 12 icon, 96 panel" | A, B, C | `ReaderSetup.StatusLines` ("Templates: ..." line), VM `ReaderTemplateText` | Same as above. |
| Warning line | A, B, C | VM `WarningText` (reader, OCR, hotkey, log warnings) | Nothing. |
| Hotkeys list | A, B, C | `Settings.EditModeHotkey`, `ThatWasWrongHotkey`, `MuteHotkey`, `TrainingCaptureHotkey` (VM `*HotkeyText`) | Nothing. Editing stays on the Settings tab. |
| "Last training capture: ..." | A | VM `TrainingStatusText` | Nothing. |
| "Sounds on" | A, B, C (title bar) | `Settings.SoundsOn` | Nothing. |
| Tabs: Rock / Settings / Refinery / Session log | A, B, C (C: Rock / Settings / Log) | Today's settings, refinery and session-log cards in `MainWindow.xaml` | Layout work only: move them onto tabs. |

Not mocked: a location picker. We have no location data; it would be new data
(a setting) and only matters for ore-finding, not for this rock.

## Recommendation

Layout **B (cards)**. On the second monitor at 1100 x 800, three of the four states fit with no
scrolling (A needs up to about 1,260 px of height), so you read without touching the mouse. The
verdict and power sit in a fixed place on the right and the rock on the left, so nothing moves when
a new rock is read. It stacks to one column when narrowed, so it can still serve as a fallback for
C. Debug info (health, hotkeys) stays visible in the strip without competing with the numbers.

## Open questions

1. **Loadout and stats source.** Break analysis needs your loadout (laser and modules per head) and
   the stats of each laser, module and gadget. Would you type the loadout in Settings once, and
   should the stats come from your own game files or from item info you enter by hand?
2. **Break model.** Should the window work out "ideal power %" itself (a model we would build and
   check against your own scans), or is "game badge + effective vs required power" enough?
3. **Badge meaning.** Does the panel's IMPOSSIBLE badge mean "not with this ship's lasers" (so
   "Solo: no" is right), and what should the window say for MEDIUM or an unread badge?
4. **Gadgets.** Which gadgets do you carry: show all six, or only yours?
5. **Settings placement.** Is moving Settings, Refinery and Session log onto tabs fine, or do you
   want them on the same page as today?
6. **Rock value.** For the total: in-game price only, market price, or both side by side?
