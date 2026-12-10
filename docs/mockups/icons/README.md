# Substrate icon set

Original flat icons and logo for **Substrate**, the Star Citizen mining helper. Every icon is a single `<svg viewBox="0 0 24 24" fill="currentColor">` with plain path data (no strokes, filters, gradients, ids or text), drawn on a 24 x 24 grid with a 2-unit safe margin and 2-unit cut-outs. Open `sheet.html` to see them all at 16, 24 and 48 px.

## Icons (36)

| File | Meaning | Where it is used | Design note |
|---|---|---|---|
| `icons/blueprints.svg` | Crafting blueprints | Blueprints page: rail entry | A sheet with a schematic of three linked nodes, cut out of it, between two rules |
| `icons/scan.svg` | Run or show a scan of the targeted rock | Scan panel header; "last scan" row in the overlay | Viewfinder corners with one sweep line; kept bare so it stays crisp at 16 px |
| `icons/rock.svg` | A mineable rock / deposit | Rock name row, rock list, empty state | Eight-sided boulder with two cut facets |
| `icons/ore-crystal.svg` | Ore / mineral (an element in the composition) | Ore rows in the composition list, ore filter | Three-crystal cluster, side crystals splayed; facet cut in the tall one |
| `icons/composition.svg` | Composition breakdown (percent of each ore) | Composition section title, toggle for the bar view | Three stacked columns, each split by a 2-unit gap |
| `icons/quality.svg` | Ore quality (grade) of the deposit | Quality column, quality threshold setting | Brilliant-cut gem: crown and pavilion split at the girdle |
| `icons/mass.svg` | Rock mass | Mass row in the scan panel | Trapezoid weight with ring handle; a slot cut keeps it from reading as a bag |
| `icons/resistance.svg` | Rock resistance (how hard it is to fracture) | Resistance row; resistance modifiers on modules | Shield outline with a solid inner shield |
| `icons/instability.svg` | Rock instability (how wild the charge window moves) | Instability row; warning tint when high | Seismograph trace with one big spike |
| `icons/scu-cargo.svg` | Cargo volume in SCU | SCU row, refinery yield estimate | Isometric cube made of three separate faces |
| `icons/refinery.svg` | Refinery orders | Refinery page; README feature list | Smokestack on a block, with the furnace door cut out of the block |
| `icons/value-coin.svg` | Estimated value (aUEC) | Value row, sort-by-value | Coin rim with a cent-like credit mark, no letters |
| `icons/can-break.svg` | Verdict: your loadout can break this rock | Big verdict badge in the overlay (gold) | A widening beam with the check cut out of it |
| `icons/cannot-break.svg` | Verdict: cannot break this rock with this loadout | Big verdict badge in the overlay (orange) | Barred circle over a rock; rock split around the bar so the bar reads |
| `icons/laser-beam.svg` | Mining laser / laser power | Laser section header, laser power figure | Emitter block, beam, impact with three sparks |
| `icons/power-bolt.svg` | Power (laser throttle / power draw) | Required power vs available power | Lightning bolt with a flat step |
| `icons/laser-head.svg` | Laser head (the mining head on the ship) | Loadout editor: head slot | Front view of the mining head: ring, hub with a lens hole, three arms with a lamp on each |
| `icons/module-chip.svg` | Laser module (active or passive) | Loadout editor: module slots | Chip with three pins per side and a pin-1 cut |
| `icons/gadget.svg` | Mining gadget placed on the rock | Gadget picker; gadget effect on the verdict | Little lander: body with window, probe spike, two legs |
| `icons/loadout-ship.svg` | Ship loadout (which ship and fittings) | Loadout tab, ship picker | Top view of the MOLE, nose up, from the ship photo: hull, a long arm slab and a small front slab each side, big stern pods with outer slabs, all joined to the hull |
| `icons/alert-bell.svg` | Alerts on/off | Alerts section in settings, overlay alert toggle | Plain bell with a clapper below |
| `icons/alert-quality.svg` | Alert when a scan beats the quality threshold | Quality-alert toggle; alert toast | Bell shifted bottom-left with a small cut gem at top-right |
| `icons/sound-on.svg` | Sound on | Sound toggle in settings and overlay | Speaker with two wave arcs |
| `icons/sound-off.svg` | Sound muted | Sound toggle (muted state) | Same speaker, waves replaced by an X so it cannot be mistaken for sound-on |
| `icons/reader-ok.svg` | Screen reader read the scan cleanly | Reader status chip in the overlay | Broken reticle ring with a check |
| `icons/reader-unsure.svg` | Reader not sure (low confidence, check the numbers) | Reader status chip, amber | Same reticle with a question mark |
| `icons/reader-waiting.svg` | Reader waiting for a scan | Reader status chip, grey | Ring of eight dots and nothing inside, so it differs from ok/unsure at a glance |
| `icons/panel-found.svg` | Scan panel found on screen | Reader setup: "panel found" state, debug view | Window with a heavy title bar and two text lines |
| `icons/marker-pin.svg` | Location marker (where a rock was scanned) | Rock history row, "mark location" | Teardrop pin with a round cut |
| `icons/hotkey-keyboard.svg` | Hotkeys | Settings: hotkeys tab | Keyboard with two rows of four keys and a space bar, sized for 16 px |
| `icons/edit-overlay.svg` | Edit overlay layout (move / resize) | Overlay edit-mode button | Four-way move arrows inside a frame |
| `icons/capture-camera.svg` | Capture a screenshot / sample for the reader | Reader calibration, "capture sample" button | Camera body, lens ring, solid lens |
| `icons/settings-gear.svg` | Settings | Title bar / main menu | Eight square-ish teeth, round hole |
| `icons/stars-toggle.svg` | Show / hide star ratings (rock rating stars) | Overlay star-rating toggle | One large and one small four-point sparkle |
| `icons/seat-pilot.svg` | Pilot seat (reader expects the flight HUD) | Seat selector in reader setup | Seat side view with a flight stick |
| `icons/seat-mining.svg` | Mining seat (reader expects the mining HUD) | Seat selector in reader setup | Same seat with an ore crystal instead of a stick |

## Logo

- **Mark** (`logo/substrate-mark.svg`, 24 x 24): a faceted boulder cut open to show four strata; the third layer is the gold ore seam and the heavy bottom layer is the substrate the name refers to.
- The strata tilt slightly upward to the right so the mark has a direction and does not read as a "menu" or "list" glyph; the gaps are 1.5 units so they survive at 16 px.
- `logo/substrate-mark-256.svg` is the app icon: the same mark at 8x on a #121212 rounded square (radius 56); `logo/substrate-lockup.svg` adds SUBSTRATE drawn as chamfered monospace strokes (outlined paths, no font).

## Colours

| Use | Value |
|---|---|
| Window background | `#121212` |
| Text / default icon colour | `#FFFFFF` |
| Accent (gold seam, highlights) | `#FBC02D` |
| Large titles | `#FBCC57` |
| Warning / cannot-break | `#FF6D00` |
| Dim / disabled icons | `#8A8A8A` |
| Logo upper layers on the app tile | `#ECECEC` (set with `color` on the root svg, so it can still be overridden) |

## Using these in WPF

These are plain SVG path strings. In WPF, put each `d` value in a `Geometry` resource (for example `<Geometry x:Key="Icon.Scan">F1 M2 8V4A2...</Geometry>`) and draw it with a `Path` (`Fill` bound to the foreground brush, `Stretch="Uniform"`) inside a 24 x 24 `Viewbox`. Paths marked `fill-rule="evenodd"` need `F0` at the start of the WPF path string; the others use `F1` (nonzero). Icons with more than one `<path>` become a `GeometryGroup` (or one `Path` per piece). The logo's gold layer is a separate `Path` with `Fill="#FBC02D"`. Ask for the conversion and it can be generated as a ready `Icons.xaml` ResourceDictionary.
