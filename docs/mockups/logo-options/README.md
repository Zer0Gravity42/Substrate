# Substrate: logo options

Twelve original marks for the Substrate app icon. Open `compare.html` (double-click, no JS) to see all of them side by side.

## Files

- `option-NN-<name>.svg`: 256 x 256 app tile (#121212 rounded square, corner radius 48). The mark sits in the middle 140 px.
- `option-09-wordmark-substrate-wide.svg`: the wide SUBSTRATE badge (640 x 192) for option 9.
- `small/option-NN-24.svg`: the bare mark on a 24 x 24 grid with no tile. Non-gold parts use `fill="currentColor"` (or `stroke`), so the mark takes the text colour of wherever it is placed. Gold stays #FBC02D. Two exceptions: option 10's beam stays orange, and option 11's right face stays grey #8A8A8A, because those parts have to differ from the main colour.
- `compare.html`: all 12 tiles in a 4 x 3 grid, each bare mark at 16 / 24 / 32 px on #121212 and on #FFFFFF, and the top three on a dark navy background.

The tile is the 24-grid mark scaled x7. The tile adds a few details the 24 px version leaves out: grey for the secondary layers, and the facet lines on the gem.

## Colours

| Colour | Use |
|---|---|
| `#121212` | tile background; the gem's facet lines |
| `#FFFFFF` | main shapes on the tile (`currentColor` in the bare marks) |
| `#8A8A8A` | secondary layers on the tile; iso block's right face |
| `#FBC02D` | the single accent in every mark |
| `#FF6D00` | option 10 only (the laser beam), used once |

Everything is flat: no gradients, glow, shadows, blur, filters or animation. Corners are rounded slightly (r = 0.5 to 1.3 on the 24 grid). Option 2 uses one `clipPath`, which is plain geometry.

## The options

1. **Strata stack**: four tilted rock layers with one thin gold seam. The ground read layer by layer, with the paying layer picked out.
2. **Cross-section**: a boulder split along a kinked gold vein, with the upper half white and the lower half grey. It shows what you find when you crack the rock.
3. **Monogram S**: an S made from two offset slabs, a white one over a gold one. One shape carries both the name and the idea of layers.
4. **Hex crystal**: a gold hexagonal crystal sitting on a base line. The find, resting on the substrate.
5. **Scan reticle**: scanner corner brackets around three strata lines, with the middle line gold. The tool reads the rock before you fire.
6. **Terraced cut**: quarry steps cut down into the ground, with a gold block on the lowest tread. Dig deeper, get paid.
7. **Gem on ground**: a cut gem resting on two ground layers. The refined result sitting on the raw rock.
8. **Planet arcs**: three concentric arcs rising from below the frame, like rock layers on a planet's curve, with a small gold four-point star above. Mining in space.
9. **Wordmark / SB**: SUBSTRATE in hand-drawn monospace strokes (paths, no font) over a gold seam, for a wide badge. The square fallback uses SB over the same seam.
10. **Mining laser**: an orange beam hits a layered slab, with a gold impact point sitting in a small crater. The moment of extraction.
11. **Iso block**: an isometric block of ground with a gold top face, a white left side and a grey right side. The substrate as one solid object.
12. **Chevrons down**: three chevrons pointing down, each narrower than the one above, with the deepest one gold. Layers going deeper, with ore at the bottom.

## Recommendation

1. **Option 02, Cross-section.** It is the most distinctive mark and the closest to the name: rock, a layer, and the gold inside it. It reads as "a rock with a gold stripe" from 16 px up, it holds its shape on white, and at 256 px the kinked vein and the two-tone halves give it character without any extra detail.
2. **Option 11, Iso block.** It is the strongest silhouette at every size and the gold top shows up even at 16 px. It works on both backgrounds because the left face takes the text colour. The risk is that a cube is a common shape ("package", "3D"), so the gold top has to carry the identity.
3. **Option 12, Chevrons down.** It is the simplest and most scalable: three strokes that are still clean at 16 px and look good large. It suits an in-game overlay, where the icon is small and seen out of the corner of your eye.

Close runners-up: 01 (strata stack, very on-brief, but at small sizes it can be mistaken for a text-alignment icon) and 10 (the most "Star Citizen" option, but the beam gets thin at 16 px).

## Small-size check (from compare.html at 100%)

- **Fails at 16 px: option 05, Scan reticle.** The brackets and the three inner lines merge into a grey square. This is the weakest option. It is fine from 24 px up.
- **Marginal at 16 px: option 08, Planet arcs.** The arcs blur into a dome and the star turns into a dot. It reads from 24 px.
- Option 10 (beam about 1.5 px wide) and option 09 (SB letters) are legible at 16 px but soft.
- **On white, all marks:** gold #FBC02D has low contrast against white (about 1.6:1). The gold parts still show, but on a white background they are weaker. This is worst on 07 (all-gold gem) and on 12's small gold chevron. If a white-background version matters, use a darker gold for light themes only. That is outside the brief, so this set does not include one.

## Originality

All the geometry was drawn for this set on a 24 grid. No path data came from Regolith, an icon set or a font. The letters in option 9 are stroked centre-lines drawn here, so there is no font dependency.
