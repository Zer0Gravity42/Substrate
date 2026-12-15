# Substrate: detailed usage notes

The longer notes behind the main README: running, files, hotkeys, the readers and the eval.
Some of it was written while the app was a private tool and may be out of date.

The HUD font (Blender Pro, a commercial font), the reader templates and the trained models are
not in this repository. Do not commit fonts, templates, models or screenshots.

First ship: Argo MOLE at 3840x2160. The Gatac Hyun HUD is only partly supported.

## Requirements

- Windows 10 or 11, 64-bit.
- .NET 10 SDK to build; the .NET 10 Desktop Runtime to run the built exe.
- Star Citizen in **borderless windowed** mode. Exclusive fullscreen cannot be captured.
- Optional: the Blender Pro font files (see Font).

## Running it

From the repository root.

Live (reads the game window while Star Citizen is the active window):

    dotnet run --project src/Mining.App -c Release

Replay (cycles the PNG screenshots in a folder; no game needed):

    dotnet run --project src/Mining.App -c Release -- --replay fixtures/screens

Replay options: `--ui-height <px>` (replay assumes a 2160 px UI; set another) or `--ui-height own`
(use each screenshot's own height); `--overlay-debug` (overlay in a normal window over the replayed
frame); `--overlay-shots <folder>` (also saves one composite PNG per distinct frame);
`--settings <file>` (use that settings file). These only apply with `--replay`. A bad argument starts live mode and shows the
error in the app window.

Replay reads each screenshot twice (values show only when two reads agree, see Reader state), so it
runs at half the live tick rate. Alert sounds play on the first pass through the folder only; the test
buttons in the app window always play.

`tools/run-app.ps1` does the same build-and-start, but `tools/` is git-ignored and local to this PC.

### Which exe to start

The build output is in `src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\` (the folder name changed
with the line-model ping reader). Start the app only from there (or with `dotnet run` above):

    src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\Mining.App.exe
    src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\Mining.App.exe --replay fixtures\screens

An exe anywhere else (an old `publish\` folder, or `bin\Release\net10.0-windows\` without the
`10.0.19041.0`) is an older build: do not start it. After starting, check the app
window's **Reader** lines: they must name the readers running or give a "v1 mode: ..." reason (see How pings are read). If they say neither, you started an old build.

## Where files live

Everything the app writes or loads at run time is under `%LOCALAPPDATA%\MiningOverlay`:

| Path | What |
|---|---|
| `settings.json` | All settings, including the overlay layout per monitor. Enum values such as `priceMode` may be written as names (`"InGame"`, any case) or numbers; an unknown value falls back to that setting's default. If the file cannot be read or parsed at start, defaults are used, the app window says so, and the old file is kept (`settings.json.bad`, or `settings.json.unread-<time>.bak` made before the next save). |
| `fonts\` | Blender Pro font files (you put them here). |
| `templates\digits`, `templates\icons`, `templates\panel` | Reader templates (see Reader templates). |
| `sessions\` | Session logs; replay runs go to `sessions\replay`. |
| `misreads\` | "That was wrong" saves. |
| `unknown-tags\` | Frames and crops of tags the reader could not read, saved during live play for later harvesting (at most one save per 30 s; saving stops once the folder holds 50 files, so empty it to collect more). |
| `cache\` | UEX prices, refinery yields and market listings. |
| `stats.json` | Your own mining counts (Your stats in Settings). While stats sharing is on it also holds what has been gathered for the next summary. |
| `stats-outbox\` | Stats summaries waiting to be sent. Only there while sharing is on; switching it off deletes the folder. |

### The game's own folder

The app reads the game's `Game.log` (and the saved logs beside it) for your blueprints, your ship and the system you are in. It looks for the
`LIVE`, `PTU`, `EPTU`, `TECH-PREVIEW` and `HOTFIX` folders under `Program Files\Roberts Space Industries\StarCitizen`,
`Roberts Space Industries\StarCitizen` and `Games\StarCitizen` on every fixed drive, and uses the one whose log was written last.
If the game is installed anywhere else, the app window says its files were not found: use **Choose game folder** there, or in
Settings > Reader, and pick the `StarCitizen` folder (or its `LIVE` or `PTU` folder). The choice is saved in `settings.json` as
`gameFolder`. **Use the usual places** clears it. A chosen folder with no game log in it is ignored and the usual places are searched.

## Font

The overlay uses Blender Pro, the game's HUD font, when these files exist:

    %LOCALAPPDATA%\MiningOverlay\fonts\BlenderPro-Bold.ttf
    %LOCALAPPDATA%\MiningOverlay\fonts\BlenderPro-Medium.ttf

Copy them there yourself. From the repository root, in your own PowerShell window (not from a tool or
an agent: those may see a different `%LOCALAPPDATA%`):

```powershell
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\MiningOverlay\fonts" | Out-Null; Copy-Item "tools\webfonts\BlenderPro-*.ttf" "$env:LOCALAPPDATA\MiningOverlay\fonts\"
```

They come from your own copy of the font and must stay out of the
repository and anything shared (`*.ttf` and `*.otf` are git-ignored). Without them the
overlay falls back to Bahnschrift, then Segoe UI, and the ping reader stays in v1 mode (see
How pings are read). Restart the app after copying them.

## How pings are read

Ping numbers are read the same way on every ship and HUD. The app window's **Reader** lines say which readers
are running.

- **The text-line model** reads each tag row as a line of text, the way the HUD prints it. It takes only a
  figure shaped like a ping signature (one to three digits, a point or comma, then three digits) that is in the
  ore table, so it needs no harvested templates and no fonts. Read alone, a number must agree on three reads
  within 20 seconds before it shows.
- **Template matching**, when you have harvested templates, runs first with every v1
  rule: rock icon, ship rule, confidence floor and margin, thousands format. The line model then checks each
  number it reads. When the line model is sure of a different number it wins; when it only lost a digit or is
  unsure, the template reading stands. A number both readers agree on can show after a single read.

A tag that reads the same number at the same place for about 15 seconds without moving is treated as a mark on
the screen, not a ping, and is ignored for the next minute.

Panels are read by the shape reader, with the line model reading the names and settling the volume: a rock under
one SCU prints "512.75m SCU" (milli-SCU), which the numeral shapes cannot see.

Start-up loads the models in the background (about a second); the Reader lines say "starting" meanwhile.
## Hotkeys

Global hotkeys, active from start-up (defaults shown; change them in the app window's **Hotkeys**
section):

| Keys | Action |
|---|---|
| Alt+Shift+W | "That was wrong": save the current frame and what was read. |
| Alt+Shift+M | Mute or unmute sounds. |
| Alt+Shift+T | Training capture: save the last frame read, numbered, in the training folder. |

They work while Star Citizen has focus. The game reads the keyboard itself, so Windows does not
deliver ordinary registered hotkeys (RegisterHotKey) to other apps while it is in front; the app
therefore also reads the keyboard through Raw Input, which Windows sends to it even while the game
is in front. It only receives a copy of each key event and compares key codes with the configured
combinations: every key, these combinations included, still goes to the game unchanged, nothing is
logged or stored, and keys typed by other programs (injected input) are ignored. One press runs its
action once, even when both paths see it. If the app cannot register for keyboard input, the app
window says so ("Keyboard listener not running") and the hotkeys work only while the game is not in
front.

If Star Citizen runs as administrator, Windows may not pass its keys to an app that is not: run
both at the same level (both normal, or both as administrator).

To change a hotkey, type it in its box (for example `Ctrl+Shift+F5`) and press Enter or leave the
box. A hotkey needs at least one of Ctrl, Alt or Win (Shift may be added, but is not enough alone)
plus one key (A-Z, 0-9, F1-F24, NumPad0-NumPad9, Space, Tab, Enter, Backspace, Insert, Delete,
Home, End, PageUp, PageDown, the arrows or Pause), and two actions cannot share one. Combinations
Windows or everyday programs already use are refused, because the keys still reach them: Ctrl+C,
Ctrl+V, Ctrl+X, Ctrl+Z, Ctrl+Y, Ctrl+A, Ctrl+S, Alt+F4, Alt+Tab, Ctrl+Esc, Win+L and any
Ctrl+Alt+Delete. Invalid input keeps the old hotkey and the
status area says why. The change applies at once and is saved in `settings.json`
(`thatWasWrongHotkey`, `muteHotkey`, `trainingCaptureHotkey`); an invalid value there falls back to the
default. An older `settings.json` that already gives Alt+Shift+T to another action keeps it; the training
capture then takes Alt+Shift+F8 (or Alt+Shift+F9). A settings file that still has the old Ctrl+Alt
defaults (Ctrl+Alt+W, M and T) moves to the Alt+Shift ones once, when it is loaded.

If another program already holds a combination, the app window shows a warning for it. The keyboard
listener still catches it, so the action works, but the other program reacts to the keys too: choose another
combination. If Alt+Shift+M is taken by another program, set the mute hotkey to something
else, or untick **Sounds** in the Alerts section, which does the same thing.

## "That was wrong"

Press Alt+Shift+W when the overlay shows something wrong. The app saves the frame (`frame.png`) and
what it read (`reading.json`) into a new folder
`%LOCALAPPDATA%\MiningOverlay\misreads\<yyyyMMdd-HHmmss-fff>\`. These are the material for new
labelled fixtures and templates. (Alt+Shift+W is the default; the configured
hotkey applies.)

## Training captures

Press Alt+Shift+T in game to save a training sample for the HUD readers. The app saves the frame the read
loop last read (no extra capture, no delay to reading) as
`<manufacturer>-fov<fov>-<seq>.png` plus a `.json` sidecar with the same name: the UTC time, frame size,
UI scale, monitor, manufacturer, FOV, app version, and what the readers produced for that frame (every ping
reading with its bounds, kind, number and reason; the ping results; a summary of the scan panel).

- **Settings** (app window, **Training captures** section; saved in `settings.json`): the HUD
  manufacturer (`trainingManufacturer`: `argo`, `gatac`, `misc` or `drake`; the manufacturer, not
  the ship; default `argo`), the FOV (`trainingFov`: a whole number from 50 to 140, default 85 (the game's default FOV, the only one the overlay is built and measured for); the game's
  own default is 86 per the community wiki, unconfirmed), and the folder (`trainingFolder`, default
  `%LOCALAPPDATA%\MiningOverlay\training`; a full path, never inside a git repository).
- **Numbering.** `<seq>` is 4 digits: 1 + the highest number already in the folder for that
  `<manufacturer>-fov<fov>` (gaps are not refilled). Files are created with `FileMode.CreateNew`: a capture
  never overwrites a file; if a name is taken between the scan and the write, the next number is used.
- **Feedback.** The status area says `Saved <file name>`, or why nothing was saved (no frame yet, game not
  on screen, folder not writable). Saving runs off the UI thread and never holds up reading. Replay mode
  does not save training captures.
- **Privacy.** Captures are full frames and may show other players' names in chat. They stay in the
  training folder: never copy them into this repository or its fixtures.

## Sending frames (on by default, opt out)

The app sends cut-outs to the developer unless you untick **Send mining data to the developer to improve the app**,
the checkbox on the Scan page. There is no consent step and no invite code. Uploads use an anonymous token made by
hashing your PC and Windows user names, so the developer cannot read those names.

- **What is sent:** a cut-out around each close-up scan panel, each scan ping and each refinery terminal the reader
  reads. Refinery terminals are cropped, and their sidecar lists the panels found. Each cut-out comes with a small text
  file: what the reader read, the app version, the screen size, the FOV and the ship maker.
- **Send by itself or ask first:** in Settings, on the Training tab, choose whether sent frames go by themselves or wait
  for your approval (**Ask me first, then send**).
- **What can show:** a cut-out can still show other players' names or chat if they are inside it.
- **Where:** a storage bucket the developer runs on Cloudflare. Cloudflare is a US company, so the data may be processed
  outside your country. Only the developer can read it.
- **The token** links one PC's uploads together. Cloudflare carries the traffic and sees your IP address; the upload
  service's code does not store it.
- **How long:** deleted after 14 days. Ask the developer to delete something sooner.
- **How to stop:** untick the Scan-page checkbox. Frames still waiting on your PC stay there until sent or deleted.

## Discord (optional)

Signing in is off unless you do it. Settings > Discord has the sign-in button, Save now, Sign out and
Unlink and delete online data. Sign-in opens Discord in your browser and waits on 127.0.0.1, port 53134, until
Discord sends you back. Substrate keeps your Discord name, display name, ID and profile picture (on your PC, and
in the developer's storage for the account), and a copy of your career saved online. It never keeps your Discord
access token. The sign-in token on your PC is encrypted for your Windows user.

Signed in, the career is saved online about once an hour when it has changed, on close, and on Save now. If an
online copy already exists when you sign in on a second PC, it is merged into this PC's files the next time Substrate
starts, and the files it changes are kept as `*.before-restore` beside them. Nothing is uploaded from a PC until it has
taken in that online copy.

The profile card (Settings > Discord > Show what I'm doing on my Discord profile) is on by default. While Star Citizen
runs and the Discord app is open, your profile shows "Mining in Stanton" (or whichever system you are in) and your rank, with a timer. It talks only to
the Discord app on your PC through its local pipe, needs no sign-in, and sends nothing to the developer. Turning it off
clears the card.

Sign out keeps the online copy and revokes this PC's token. Unlink and delete online data asks first, then deletes the
online copy and the account, and signs out. Your PC keeps its own files either way.

## Sharing stats (on by default, anonymous)

Substrate sends the developer a short summary of what is new about once an hour while it runs and when you close it,
under a random ID made on your PC. The first time you open a version that does this, a notice says so. OK keeps it on,
Turn off stops it, and See what's sent shows the next summary exactly as it would go. The switch is Share anonymous
mining stats in Settings, on the Training tab, and it is separate from sending frames.

The summary holds:

- for each rock you scanned: the day, the ores with their percentages and quality, the mass, resistance and instability,
  the break verdict, your break mode and the star system
- for each finished refinery order: the station, method, material, quality, amounts, cost, estimated value and how long
  it took
- the places you fly to, in order, as Game.log names them
- pings, counted by signature and result
- your ship, heads, modules and gadget, and the minutes in each ship
- how often the reader read or missed, with your HUD maker, FOV and screen height
- which days you opened the app (the last 14 at most), how long it was open and how long the game ran each day
- which pages, hotkeys and settings you use (names only, never values), and your theme, price source and break mode
- the app and Windows versions, your screen size, display scaling, number of monitors, how the game is captured and the
  game build
- counts of updates, price lookups and errors
- your career rank and the codes of the achievements you have earned (codes only, never a name)
- whether your Discord link and profile card are on, and how often a sign-in or online save worked or failed (never a name or ID)
- a small ping each time the app starts

It never holds your player name, chat, coordinates, exact times (only UTC dates), file paths, your PC or Windows user
name, your invite code, your email, or anything from a screenshot.

The Make a new random ID button in Settings replaces the ID. Summaries go to a storage bucket the developer runs on Cloudflare.
Cloudflare is a US company, so they may be processed outside your country. They are kept for up to one year. Cloudflare
sees your IP address when a summary is sent; the developer's server code does not store it.

Switching sharing off deletes anything not yet sent from your PC. To have your data deleted, send the developer the
random ID shown in Settings.

Your own counts (rocks scanned, pings read, sessions and so on) are in Your stats on the General tab. They stay on your
PC whether sharing is on or off.

## Display independence

The reader captures the game window's client area wherever it is, normalises each frame to a
reference UI height of 2160 px (templates are harvested at that scale) and maps results back to
screen pixels. The overlay follows the game window across monitors and keeps a layout per monitor.

Windows may draw a yellow border round the game while it is captured. To avoid it, tick **Read the screen
instead of the game window** on the Reader tab in Settings. The app then copies the screen, so the game has to
stay in front and nothing may cover it.

Below a minimum height the app does not read and says "resolution too low to read reliably". The
setting is `MinReadableHeight` in `settings.json` (default 1080, so a windowed 1080p game reads, and so does
anything larger). The default follows tester captures from 1920x1080 to 3840x2160 (the panel reader reads most of
them in full). Lower it only after real captures at a lower height pass the eval.

## Reader state (interim)

The reader matches templates of the game's own glyphs; it is not generic OCR. Measured on the
owner's screenshots:

- The accuracy gate **failed** at every height. Wrong ore and wrong value were 0 in every run, but
  the results are self-trained (templates come from the frames that are scored).
- Digit templates for **4 and 9 do not exist yet**. In v1 mode most ping numbers therefore show a
  grey "Reading…" (or "can't read") instead of an ore until 4 and 9 samples are harvested; the text-line
  model (see How pings are read) reads them without templates.
- In v1 mode, while digits are missing, a ping is shown as a number only if it passes the **uniqueness gate**:
  no other valid value (an ore signature x 1..12 rocks, or a multiple of 2,000 for salvage) could
  produce the same read by replacing any digits with an untrained one. With 4 and 9 missing, 35 of
  the 307 catalog numbers can be read; the rest stay "Reading…".
- **Residual misreads.** The uniqueness gate covers substituted digits, not every error. A true value
  that is not a catalog number can, rarely, read as one when an untrained digit is misread: with 4 and
  9 untrained, 1,995 of the 50,274 values from 1,000 to 51,600 could do this, and only when the
  misread glyph clears the 0.85 confidence floor. Such a read always names a plausible ore. The
  two-agreeing-reads rule (below) now stops a single-frame misread from being shown, alerted or logged;
  a misread that repeats on two consecutive reads still gets through.
- **Undetectable losses.** A lost first SCU digit or first quality digit, or a lost last mass digit,
  reads as a valid but wrong panel: SCU (and so the sell value) or quality out by a factor of 10, or the
  mass out by 10. No check catches this. A rock tag whose first digit is lost is refused when the gap
  it leaves between the icon and the text is wider than 0.8 digit heights.
- **Agreeing reads.** A ping number shows only when the same number is read at the same tag twice within 20 seconds
  (three times when the line model read it alone, or a digit was lost), or once when both readers agree on a number
  in the ore table. A valid panel shows when the next read (about 0.2 s later) agrees: the same panel content
  (mass, total SCU, rows and badge; its position may move). Until then the tag shows a grey "Reading…" (a tag is
  found but not read yet), and the panel a grey "Reading…" pill. Ship labels and "can't read" results show at once.
  A part of a number already confirmed (7,080 beside 17,080) is not shown as a new ping; it takes three reads. A
  panel read that simply misses does not break the pair for up to 3 reads (about 0.6 s); any other read at that
  place does.- **Placed by the game.** The overlay finds where the game draws the ping tag and the scan panel and
  sits there, in every ship and seat (the MOLE's bottom seat puts the panel much further right than
  the pilot's). The notes sit on the panel's rows and are sized to match the game's text. Moves under
  2 px are ignored so the overlay doesn't wobble, and between reads it follows the panel as the HUD
  sways. Nothing is saved: a new session, seat or resolution measures again. There is one far-tag
  pop-up, for the tag nearest the screen centre; the app window lists the others.
- **A read value stays steady.** The reader often alternates, for a number that never leaves the
  screen, between the value, "Reading…" and not finding the tag. The pop-up does not: once a number is
  read, it keeps showing that value while the tag at the same place reads as "Reading…" (for up to a minute, following the tag as it moves,
  since it was last read) or is not found (for up to 1.5 s since it was last seen). "Reading…" shows
  while a tag is found but not read yet; a tag elsewhere, a different number or a ship replaces the
  value at once. This is drawing only: alerts and the session log are unchanged. Other elements (SHIP,
  the panel notes) that one read misses are drawn unchanged for up to 0.6 s. Nothing is held while the
  overlay is hidden.
- **Alert and log memory.** A ping number or a rock alerts and is logged once, and is forgotten only
  after it has been off screen (or unread) for 3 seconds, so a one-read flicker does not replay a sound.
- **"Can't read clearly".** A panel that is found but fails validation gets one grey "Can't read
  clearly" pill beside it, instead of no overlay at all.
- Panels read only on the two trained Argo panel looks. A new panel look reads as "no panel" until
  templates are harvested for it.
- Ship tag groups (heat + EM pairs, the IR / EM / CS strip) show a grey SHIP label and never alert.

## Screenshots, templates and the eval

Templates and fixtures are personal data and are never committed (`fixtures/` is git-ignored;
templates live under `%LOCALAPPDATA%`).

1. **Capture.** `tools/capture-primary.ps1` (local, git-ignored) saves the primary monitor at its
   native resolution as a lossless PNG in `fixtures\screens`. Run it while the game is on screen:

       powershell -ExecutionPolicy Bypass -File tools\capture-primary.ps1

   HDR should be off. Save a `<name>.expected.json` label beside each PNG that is to be scored.
   `ReaderEval capture-once <process> <out.png>` captures the game window once through the app's own
   capture path, to check that templates match live frames. It refuses to replace an existing file
   (exit code 3 and a message) unless `--overwrite` is given. `ReaderEval capture-once <process> <folder>
   --prefix <manufacturer>-fov<fov>` (for example `--prefix argo-fov116`) numbers the captures like the
   training hotkey (`argo-fov116-0001.png`, `-0002`, ...) and never overwrites. Neither form writes
   inside a git repository: captures are full frames and stay out of the repo.

2. **Harvest digit and icon templates** from a screenshot. The region is in the PNG's own pixels;
   the text must have one character per glyph:

       dotnet run --project src/Mining.ReaderEval -c Release -- harvest <png> <x> <y> <w> <h> <text>
       dotnet run --project src/Mining.ReaderEval -c Release -- harvest <png> <x> <y> <w> <h> icon:rock

   Options: `--screen-height <px>`, `--templates <folder>` (default
   `%LOCALAPPDATA%\MiningOverlay\templates`).

3. **Harvest panel templates** from labelled panels (`<name>.panel.txt`: one transcription per
   located panel line, header first, `-` to skip). This replaces the folder's panel templates:

       dotnet run --project src/Mining.ReaderEval -c Release -- harvest-panel <name.panel.txt>...

   `panel-dump <png>` prints what the panel locator finds, which helps when writing the labels.

4. **Re-run the eval** against every labelled screenshot, at native height and resampled heights:

       dotnet run --project src/Mining.ReaderEval -c Release -- fixtures/screens --resample 2160,1440,1080

   Exit code 0 only when every gate passed. Use `--match <text>` to score a subset (for example
   `snip-` for the Argo panels). A self-trained pass shows the pipeline works, not an accuracy; the
   leave-one-tag-out section is the better guide.

After a game patch that changes the HUD, capture new screenshots, re-harvest, re-run the eval and
the tests.

## Sell value and price modes

Each panel row can show a faint estimated value: the ore's SCU, times what the refinery returns, times
the best price any terminal pays for the refined ore. The scan detail names the terminal and the yield
used under each row.

The price is the highest per-SCU price among terminals whose UEX report is under a week old. Older
reports are skipped, since one stale spike would inflate every rock. With no recent report for an ore
the row falls back to UEX's general price for it, and the detail line says so.

The yield comes from your own refinery orders. An ore you have refined uses the average of its last
five orders (SCU out divided by SCU in, from the terminal). Any other ore uses the formula scaled by
how far all your orders fell short of it. Until you have a finished order the formula stands on its
own: the best of Dinyx, Ferron and Pyrometric (editable base yields, default 45 % of the ore's SCU
each since patch 4.5), multiplied by 1 plus the selected station's bonus for that ore (UEX value, or
your own). Levski Iron, for example, is 45 % x 1.08 = 48.6 %. The default station is Levski. The high
tier is checked against one real order. A finished order records its method, and an order at a moderate
method (Electrostarolysis, Gaskin, Thermonatic: 38.25 %) or a low one (Cormack, Kazen, XCR: 31.5 %) uses
that method's base. The rock estimate still assumes the best high method, so it runs high for a station
where you refine with a lower one. Fees and refining time are not modelled. Prices come from
UEX's public API at run time (the app's only network use; nothing about you is sent) and are cached;
the window shows when they were last updated.

The price mode (Overlay section, under **Show sell value**):

- **In-game price only.**
- **In-game, plus market when 2x higher** (default): adds a faint "market" figure from the UEX player
  marketplace when the typical player price is at least 2x the in-game price.
- **Market price when known:** the market figure replaces the in-game one when there is one.

Guards on the market figure: it needs at least 3 sell listings for that ore within 100 quality points
of the row; it is their median, never a single listing; there is no figure when the dearest of those
listings is more than 5x the cheapest (mixed per-SCU and whole-lot prices); and there is no figure in
any mode when it is more than 20x the in-game price per SCU. Market prices are player asking prices,
few and noisy; treat the figure as rough.

## Refreshing ore data

Ore signatures are in `src/Mining.Core/Data/ores.json` (26 ship-mining ores, embedded in the
build). After a patch, compare them with scunpacked-data:

    powershell -ExecutionPolicy Bypass -File scripts\Update-Ores.ps1

This downloads `resources/resources.json` from the scunpacked-data repository on GitHub, keeps the
ship-mining rocks (`MineableRock_Asteroid*` and `MineableRock_Surface*`) and prints the differences.
It writes nothing unless you add `-Apply`, which rewrites `ores.json` in the same format. Then
rebuild and run the tests. `-SourceFile <path>` uses a copy downloaded earlier;
`-SaveDownloadTo <path>` keeps the download (save it outside the repository). The script stops
without writing if the download fails, the format has changed or an ore has two signatures.
resources.json does not state a game version; check the date of the latest scunpacked-data commit.

Checked 2026-12-03: all 26 ores and signatures match the current file.

## Tests

    dotnet test MiningOverlay.sln --nologo -v minimal

Fixture-based tests skip when `fixtures/` is absent.

## Open verifications

Not yet checked; each could change what the tool does or whether it should be used:

- **CIG's current guidance on third-party tools.** The tool only reads the screen, but the current
  rules have not been checked.
- **UEX terms and attribution** for using its API (prices, refinery yields, marketplace listings).
- **Other ships' HUD colours.** Only Argo orange (MOLE) and cobalt (Gatac Hyun) have been measured.
  For those two the app uses the known colour of the ship your game log names (else the loadout's
  ship). Other ships' colours are sampled from the game's own tag; when sampling fails the app falls
  back to the last sampled colour, then the Argo orange default, which may be wrong for other ships.
- **Resistance 47 % vs 67 %.** The scan panel header and the effective-power line show different
  resistance values (later: 49 % vs 70 %, with the MOLE INFO screen showing 0.71). Which one the
  game uses for the break is unconfirmed; needs a test on a known rock.
- **Ship-label region.** HUD colour resampling watches the top-right corner for a ship change, but no
  screenshot shows a stable ship-name label there (the panel seen is a party/channel label). The
  region is a guess; a false change only costs an extra colour sample.
- **Live overlay checks.** Overlay placement on the running game (other monitors, 150 % scaling),
  click-through, the sounds' loudness and the app window's price controls
  have only been checked in replay or by tests, not against the live game.
- **Borderless windowed** play is assumed and has not been confirmed on the owner's setup.
- **Reader coverage** (see Reader state): digits 4 and 9, more Argo panels including an EASY badge,
  and real captures at other resolutions.

## Plate tag reader (Argo, default FOV)

The ping marker (orange pin plus the signature number, near the top centre) is read first by `PlateTagReader`: it looks in
one region for the pin, cuts the digits out, and names each with a small trained network (`models/glyphnet.bin` beside
the exe; see `ml/README.md`). A number is shown only when every glyph is sure and the thousands comma is where it
belongs. A marker that is found but not
read shows the grey "Reading…" tag. The older readers still look at the whole frame when there is no such marker.
On 23 labelled Argo markers at default FOV it read 23 right, none wrong, and nothing on 54 frames without a marker
(about 3 ms a frame). The app window's reader status says whether the network is loaded. Default FOV only for now.
