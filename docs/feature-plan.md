# Substrate feature plan

What the app will do, in the order it gets built, one module at a time. Each module is one page in the app window's
rail (`src/Mining.App/Shell/Modules.cs`): a feature is added by writing its page and adding one line there.

**Needs** key: **screen** = read off the screen; **log** = reads the game's `Game.log` text file (not game memory;
needs the owner's go-ahead first); **UEX** = uexcorp.space over the network; **UEX account** = the player's own UEX key;
**server** = a service of our own; **data** = tables made from the game's data (ores, places, hardware, recipes).

## Status

| # | Module | State |
|---|---|---|
| 0 | App shell: rail, pages, icons, logo, settings | Done 2026-12-04 |
| 0b | Overlay follows the HUD's sway every frame (setting: Follow the panel's drift) | Done 2026-12-04 |
| 1 | Scan page: location (system, from the game log or picked), ship, target ores as chips with a plus, signature matches with rarity, cluster chart (far); up close to a rock only: the deposit, break verdict banner, heads with solo requirement, clickable gadgets; reader details on their own Reader page | Done 2026-12-04 |
| 2 | Ore Finder: where each ore is (share per place), rarity, where to sell (UEX terminals, with report age), blueprints that use it | Done 2026-12-04 |
| 3 | Refinery: work orders tracked with a done badge (done 2026-12-04); yield, cost and time calculator | Part done |
| 4 | Loadout and break verdict: can this rock be broken solo, or how many heads | Page done 2026-12-04 (ship, heads, modules, gadget, the scanner's rock); the overlay shows a CAN / CANNOT BREAK pill from the same rig (placement to check in game, movable in edit mode) |
| 5 | Blueprints: recipes, which ores feed them, owned blueprints live | Owned blueprints done 2026-12-04 (read from the game log; marked OWNED in the Ore Finder). Recipes and missions still planned |
| 6 | Notes | Planned |
| 7 | Terminal prices to UEX | Planned (UEX account) |
| 8 | Feedback | Planned (needs a place for messages to go) |
| - | Visual pass | Themes, check boxes, sliders, one heading style done 2026-12-04; spacing review ongoing |

## The features

### Scan (have: signature read, panel read, overlay, target ores, alerts)
- Signature scan: the radar ping number, the ore and rock count it means. **Have.**
- Rock panel read: mass, resistance, instability, composition, quality, SCU. **Have.**
- Overlay over the game: value, top quality, verdict, quality ring; follows the HUD every frame. **Have.**
- Probable matches with a **rarity tag** and how sure each is; the **cluster chart** (x1..x5 and the signature each
  makes); where the ore is found. *data*
- Sanity check: figures no real rock can have are refused (mass per SCU, biggest rock). Partly have.
- Which gadget suits this rock; power needed against the loadout (see Loadout). *data*
- Laser range from the HUD gauge; loadout read off a one-seat ship's HUD. *screen*
- A rolling clip of what the scanner saw, for bug reports. Later.

### Ore Finder
- Where each ore is found and how likely, **share per place**, by system (Stanton, Pyro, Nyx). *data*
- By place: every place, by system and kind, with its ores. *data*
- **Rarity colours** per tier (Legendary, Epic, Rare, Uncommon, Common, Ground). *data*
- Rock composition: the ore's share of the rock and its quality range.
- **Where to sell**: refined price per SCU at each terminal, how old the report is, "nearly full". *UEX* (prices: have)
- Player-market offers by quality. *UEX* (have)
- **Blueprints that use the ore**, most slots first (owner: Stileron feeds the FR-66, FR-76 and FR-86 shields and
  Holdstrong, each in 2 of 3 slots). *data*
- Own trades from the log. *log*
- Aaron Halo bands: where to drop out of quantum. *data*

### Refinery
- Yield, cost and time per ore, station and method. Partly have (yield, UEX station modifiers).
- Work orders read off the refinery terminal's setup and processing panels. *screen* Order book, quotes and page done
  (2026-12-04); the screen reader is written but UNVALIDATED until the captures in `refinery-terminal-captures.md` exist.
- Orders marked done from the game log's "Work Order has been Completed" notice. *log* (done 2026-12-04)
- Order book with done times; a **count badge** on the rail button when an order finishes.
- Station workload shared between players. *server*, later.
- Jobs sent to the player's UEX refinery list. *UEX account*, later.

### Loadout and break verdict (owner's first wish)
- "Can I do this solo in a MOLE, or do I need more beams?": the ship, the laser head and modules on each head, gadgets,
  and the laser-power formulas (power needed from mass and resistance; power each head gives with its modules; the
  charge window). The overlay's CAN / CANNOT MINE then comes from this, not only the game's badge. *data*
- Hardware list and where to buy (nearest shops and prices). *data*, *UEX*

### Blueprints
- Every recipe, its slots and what quality does to each stat. *data*
- Owned blueprints, from the log's "Received Blueprint" notices (Game.log and logbackups; names only, read at start and on the Ore Finder's "Read game log" button). Done 2026-12-04; live updates while playing are not wired (button only). Owner OK'd reading the log on 2026-12-04.
- Missions that pay out missing blueprints. *log*, *data*
- Shopping list for chosen recipes; the overlay flags a matching ore.

### Other pages
- Notes: plain text files in folders, links to ores, places and recipes, pasted pictures.
- Terminal prices to UEX: read a Print Screen of a commodity terminal, the player checks each value, then sends. *screen*, *UEX account*
- Feedback with an optional debug zip. *server*
- Settings extras: colour sets for colour blindness, sizes, phone view (local web page), backup of everything the
  player made, update check.

## Questions for the owner
- **Game.log:** owner OK'd it for owned blueprints (2026-12-04). Own trades and "where am I" would need a fresh OK.
- **Game data:** recipes, hardware, places and refining figures need tables made from game data. Source: our own
  extraction from the game files, or a public extract (UEX, scmdb)?
- **Game-data licences:** the where-to-find and blueprint tables come from SCMDB (CC BY-NC-ND: no reworked copies may be shared) and prices from UEX (personal, non-commercial use). The tables are built into this private copy of the app from a git-ignored file (`src/Mining.Core/Data/ore-atlas.local.json`, made by `C:MiningTraining
esearchscriptsuild_atlas.py`). Before the app is public: ask SCMDB and UEX for permission, or make the app fetch the data itself at run time.
- **Servers:** feedback, shared refinery workloads and updates need a service of our own, or are left out.
- **Publishing:** the branch name and earlier commit messages still name the app that inspired this; say whether to
  squash the history before the repository goes public.
