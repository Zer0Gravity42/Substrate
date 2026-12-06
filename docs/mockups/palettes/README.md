# Substrate colour palettes

5 palette options for the app window and the in-game overlay. Open `index.html` to see them side by side, then a palette page for the full view. Pages are static HTML with no network requests; they use the system font stack (Bahnschrift first) and the real icons and logo from `../icons`, inlined.

Each palette page shows, at 1280 x 800:

1. The app window on the Scan page: the rail (logo, Scan, Refinery, Ore Finder, Blueprints, Notes, Settings), the status strip, the scanned signature with its probable match, a cluster row x1 to x5, target-ore chips, the last rock and the reader lines (good, warn, bad, unsure).
2. The Ore Finder: ores grouped by rarity tier with signatures, one selected, where to find (percent bars) and where to sell (terminal, system, price per SCU, report age).
3. The overlay over a flat game stand-in: SCU and value notes, the quality figure ringed in gold, the top-ore line, the CANNOT MINE pill and the grey Reading pill.
4. Every token with its hex, and the WCAG contrast of each text colour on the surfaces it is used on. The page works the ratios out with a small script; failing pairs are outlined in red.

## What every palette shares

- **Seam gold `#FBC02D`** marks the selected page in the rail and the badge on a module. It is the logo's ore seam, so it stays the same in every option. Quality hits use the same gold (one gold, not two).
- **Unsure is never filled.** It is a dashed outline or ring in its own colour, so it cannot be mistaken for good, warn or bad.
- **Rarity** keeps the loot order: Legendary orange, Epic purple, Rare blue, Uncommon green, Common near-white, and a grey for Ground / hand minables. Uncommon is a yellow-green so it stays apart from the teal-green Good.
- **Flat:** no glows, gradients or shadows. The optional starfield (the Stars switch in the mock-up bar) is the one exception and only shows in the gaps between cards.
- **Thresholds:** body text 4.5:1; large figures and non-text parts (seam, focus ring, bars) 3:1. Overlay pill fills are blended over the game colour `#0B2433` before the check, and overlay text is also checked on the lightest game area `#1C4A5E`.
- Blueprints and Notes have no icon of their own yet; the mock-ups borrow `module-chip` and `panel-found`.

## Palettes

### 1. Lilac (`palette-1-lilac.html`)

**Idea.** Today's colours, tidied: one gold for seam and quality, a slightly stronger line, muted text lifted so it passes on every surface, overlay lilac lifted to pass on light game areas (today's #A9A3F7 is 4.2:1 there).

**Fits best.** Keeps the current app and overlay as they are; lowest-risk change. The lilac also matches the game's number column.

| Token | Value | Use |
|---|---|---|
| bg | `#15161B` | Window background |
| rail | `#101115` | Module rail |
| card | `#1D1F26` | Card |
| raised | `#262935` | Raised card, selected row, hover |
| field | `#23252E` | Input field, bar track |
| line | `#343745` | Borders and rules |
| text | `#DCE0EA` | Body text and figures |
| muted | `#9096A7` | Labels, hints, units |
| accent | `#A9A3F7` | Headings, primary button, selected list row, bars |
| onAccent | `#18153A` | Text on accent fill |
| seam | `#FBC02D` | Selected page (rail), badges |
| focus | `#A9A3F7` | Keyboard focus ring |
| good | `#5FC08C` | Good |
| warn | `#E2B65A` | Warning |
| bad | `#EC7480` | Bad |
| unsure | `#8EC5E8` | Unsure: dashed outline only, never filled |
| gold | `#FBC02D` | Quality hit |
| onGold | `#1B1406` | Text on gold fill |
| legendary | `#F5973A` | Rarity: Legendary |
| epic | `#C58AF9` | Rarity: Epic |
| rare | `#5AA2F8` | Rarity: Rare |
| uncommon | `#8CCF52` | Rarity: Uncommon |
| common | `#E3E6EC` | Rarity: Common |
| ground | `#9298A6` | Ground / hand minables |
| logo | `#ECECEC` | Logo upper layers |
| ovText | `#DCEEFF` | Overlay: words |
| ovFigure | `#B9B4FA` | Overlay: SCU figures |
| ovBad | `rgba(176,52,72,0.84)` | Overlay CANNOT MINE pill fill |

**Contrast.** 51 pairs checked: all pass. Closest to the limit: muted on raised 4.90:1 (needs 4.5:1); ground on raised 5.01:1 (needs 4.5:1); ovFigure on light game area 5.01:1 (needs 4.5:1).

### 2. Graphite Gold (`palette-2-graphite-gold.html`)

**Idea.** Neutral graphite that matches the logo tile (#121212). No coloured accent: white for actions and headings, gold only for the seam and quality hits.

**Fits best.** The quietest option. Rarity and status colours stand out most, because nothing else in the window is coloured.

| Token | Value | Use |
|---|---|---|
| bg | `#121212` | Window background |
| rail | `#0C0C0C` | Module rail |
| card | `#1A1A1B` | Card |
| raised | `#242426` | Raised card, selected row, hover |
| field | `#1F1F21` | Input field, bar track |
| line | `#333336` | Borders and rules |
| text | `#ECECEC` | Body text and figures |
| muted | `#9D9DA4` | Labels, hints, units |
| accent | `#F2F2F2` | Headings, primary button, selected list row, bars |
| onAccent | `#121212` | Text on accent fill |
| seam | `#FBC02D` | Selected page (rail), badges |
| focus | `#FFFFFF` | Keyboard focus ring |
| good | `#66BB6A` | Good |
| warn | `#F2A65A` | Warning |
| bad | `#EF6F6C` | Bad |
| unsure | `#90CAF9` | Unsure: dashed outline only, never filled |
| gold | `#FBC02D` | Quality hit |
| onGold | `#1A1405` | Text on gold fill |
| legendary | `#FF8A1F` | Rarity: Legendary |
| epic | `#B47CFF` | Rarity: Epic |
| rare | `#4DA0FF` | Rarity: Rare |
| uncommon | `#7BC74D` | Rarity: Uncommon |
| common | `#E8E8E8` | Rarity: Common |
| ground | `#94949A` | Ground / hand minables |
| logo | `#ECECEC` | Logo upper layers |
| ovText | `#E6E6E6` | Overlay: words |
| ovFigure | `#FFFFFF` | Overlay: SCU figures |
| ovBad | `rgba(178,50,54,0.86)` | Overlay CANNOT MINE pill fill |

**Contrast.** 51 pairs checked: all pass. Closest to the limit: ground on raised 5.14:1 (needs 4.5:1); bad on raised 5.28:1 (needs 4.5:1); epic on raised 5.36:1 (needs 4.5:1).

### 3. Foundry (`palette-3-foundry.html`)

**Idea.** Warm industrial: warm charcoal surfaces, warm off-white text and a copper accent, like worn metal under work lights.

**Fits best.** Feels like a tool for a hauling and refining crew. Trade-off: copper sits near Legendary orange, so Legendary is pushed to a purer orange.

| Token | Value | Use |
|---|---|---|
| bg | `#161412` | Window background |
| rail | `#100E0C` | Module rail |
| card | `#1F1C18` | Card |
| raised | `#29251F` | Raised card, selected row, hover |
| field | `#24201B` | Input field, bar track |
| line | `#3B352D` | Borders and rules |
| text | `#EEE7DC` | Body text and figures |
| muted | `#A69A8A` | Labels, hints, units |
| accent | `#E0906A` | Headings, primary button, selected list row, bars |
| onAccent | `#200F06` | Text on accent fill |
| seam | `#FBC02D` | Selected page (rail), badges |
| focus | `#F2B48F` | Keyboard focus ring |
| good | `#79C28A` | Good |
| warn | `#EDB95A` | Warning |
| bad | `#F0707A` | Bad |
| unsure | `#9CC5E0` | Unsure: dashed outline only, never filled |
| gold | `#FBC02D` | Quality hit |
| onGold | `#1F1503` | Text on gold fill |
| legendary | `#FF8A1C` | Rarity: Legendary |
| epic | `#C08AF5` | Rarity: Epic |
| rare | `#5EA4F5` | Rarity: Rare |
| uncommon | `#96CC57` | Rarity: Uncommon |
| common | `#E6E1D8` | Rarity: Common |
| ground | `#A09686` | Ground / hand minables |
| logo | `#EEE7DC` | Logo upper layers |
| ovText | `#F2E9DC` | Overlay: words |
| ovFigure | `#F0AE86` | Overlay: SCU figures |
| ovBad | `rgba(176,50,62,0.86)` | Overlay CANNOT MINE pill fill |

**Contrast.** 51 pairs checked: all pass. Closest to the limit: ovFigure on light game area 5.07:1 (needs 4.5:1); ground on raised 5.22:1 (needs 4.5:1); bad on raised 5.30:1 (needs 4.5:1).

### 4. Deep Space (`palette-4-deep-space.html`)

**Idea.** Cool space: blue-black surfaces and a clear cyan accent, close to a ship display. Unsure turns lavender so it never looks like the accent.

**Fits best.** Sits closest to the game's own blue HUD, so the overlay and the window feel like one product.

| Token | Value | Use |
|---|---|---|
| bg | `#0D1118` | Window background |
| rail | `#090C12` | Module rail |
| card | `#141A23` | Card |
| raised | `#1C2430` | Raised card, selected row, hover |
| field | `#18202A` | Input field, bar track |
| line | `#29333F` | Borders and rules |
| text | `#DDE6F1` | Body text and figures |
| muted | `#8E9BAE` | Labels, hints, units |
| accent | `#5CCFE6` | Headings, primary button, selected list row, bars |
| onAccent | `#03161C` | Text on accent fill |
| seam | `#FBC02D` | Selected page (rail), badges |
| focus | `#5CCFE6` | Keyboard focus ring |
| good | `#5FCB94` | Good |
| warn | `#E7BB5E` | Warning |
| bad | `#F27A87` | Bad |
| unsure | `#C4B5FD` | Unsure: dashed outline only, never filled |
| gold | `#FBC02D` | Quality hit |
| onGold | `#1B1406` | Text on gold fill |
| legendary | `#FF9B3F` | Rarity: Legendary |
| epic | `#B98CFF` | Rarity: Epic |
| rare | `#5596FF` | Rarity: Rare |
| uncommon | `#88D45C` | Rarity: Uncommon |
| common | `#E3EAF3` | Rarity: Common |
| ground | `#8996A8` | Ground / hand minables |
| logo | `#DDE6F1` | Logo upper layers |
| ovText | `#DCEEFF` | Overlay: words |
| ovFigure | `#7FDDF0` | Overlay: SCU figures |
| ovBad | `rgba(170,48,74,0.86)` | Overlay CANNOT MINE pill fill |

**Contrast.** 51 pairs checked: all pass. Closest to the limit: ground on raised 5.20:1 (needs 4.5:1); rare on raised 5.35:1 (needs 4.5:1); muted on raised 5.54:1 (needs 4.5:1).

### 5. Steel (`palette-5-steel.html`)

**Idea.** Cool and quiet: slate surfaces and a pale steel-blue accent with low saturation, like a plain work dashboard.

**Fits best.** Long sessions with the window open on a second screen: calm, low contrast between surfaces, colour kept for data.

| Token | Value | Use |
|---|---|---|
| bg | `#131518` | Window background |
| rail | `#0E1012` | Module rail |
| card | `#1B1E22` | Card |
| raised | `#24282D` | Raised card, selected row, hover |
| field | `#202327` | Input field, bar track |
| line | `#33383F` | Borders and rules |
| text | `#E4E7EB` | Body text and figures |
| muted | `#989FA9` | Labels, hints, units |
| accent | `#9DB8D6` | Headings, primary button, selected list row, bars |
| onAccent | `#0F1925` | Text on accent fill |
| seam | `#FBC02D` | Selected page (rail), badges |
| focus | `#9DB8D6` | Keyboard focus ring |
| good | `#6DC391` | Good |
| warn | `#E0B860` | Warning |
| bad | `#E87878` | Bad |
| unsure | `#B9AEEB` | Unsure: dashed outline only, never filled |
| gold | `#FBC02D` | Quality hit |
| onGold | `#1B1406` | Text on gold fill |
| legendary | `#FF9433` | Rarity: Legendary |
| epic | `#BC86F7` | Rarity: Epic |
| rare | `#4C98FF` | Rarity: Rare |
| uncommon | `#84CC52` | Rarity: Uncommon |
| common | `#E4E7EB` | Rarity: Common |
| ground | `#969CA6` | Ground / hand minables |
| logo | `#E4E7EB` | Logo upper layers |
| ovText | `#E0E8F0` | Overlay: words |
| ovFigure | `#B5CCE6` | Overlay: SCU figures |
| ovBad | `rgba(170,52,60,0.86)` | Overlay CANNOT MINE pill fill |

**Contrast.** 51 pairs checked: all pass. Closest to the limit: rare on raised 5.11:1 (needs 4.5:1); bad on raised 5.22:1 (needs 4.5:1); ground on raised 5.37:1 (needs 4.5:1).

## Rebuilding

The pages, `index.html` and this README are written by `build.mjs` (palette data, page template and contrast maths in one file). Change a hex there and run `node build.mjs` in this folder.

## Inspiration

Ideas only; no assets, logos or layouts were copied. Most of these were read as search summaries; the WoW item-quality page was opened in full for its tier colours.

Star Citizen community tools (mining, trading, crafting):
- Signature reader overlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/star-citizen-siganture-reader-by-vargo-dynamics
- SC Companion overlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/sc-companion-free-overlay-for-mining-refining-pric
- Mining Material Finder 2.0: https://robertsspaceindustries.com/community-hub/post/mining-material-finder-beginner-friendly-tool-WIbKI5jkIc5Is
- SCOverlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/scoverlay-a-free-modular-in-game-overlay-trade-m-1
- SC Crafting Lab thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/introducing-sc-crafting-lab-a-companion-tool-for-c
- Rocks Syndicate datapad (mining, industry, blueprints): https://sc-datapad.vercel.app/
- UEX trade data: https://uexcorp.space/news/release_notes
- SC Trade Tools: https://sc-trade.tools
- Star Citizen wiki, mining guide: https://starcitizen.tools/Guide:Mining

Loot rarity colours:
- WoW item quality colours: https://warcraft.wiki.gg/wiki/Item_Quality
- Giant Bomb, colour-coded loot: https://giantbomb.com/wiki/Concepts/Color_Coded_Loot
- TV Tropes, colour-coded item tiers: https://tvtropes.org/pmwiki/pmwiki.php/Main/ColorCodedItemTiers
- Why loot is white, green, blue, purple, gold: https://mein-mmo.de/en/why-is-the-loot-always-white-green-blue-purple-and-gold,305450
- Loot (video games): https://en.wikipedia.org/wiki/Loot_(video_games)

Dark dashboards and surface tokens:
- Material Design, dark theme: https://m2.material.io/design/color/dark-theme
- Carbon Design System, colour: https://preview.carbondesignsystem.com/building-blocks/foundations/color
- Toptal, dark UI design tips: https://www.toptal.com/designers/ui/dark-ui-design
- Cognite Aura, colour: https://docs.cognite.com/aura-design-system/foundations/color

What was taken: surfaces that step up in lightness instead of shadows (Material, Carbon); desaturated accents on dark grounds; the white-green-blue-purple-orange tier order (WoW and the wider convention), tuned lighter so each tier passes 4.5:1 as text on the cards; and from the community tools, that signature, cluster count and ore rarity are the three things a miner reads first.
