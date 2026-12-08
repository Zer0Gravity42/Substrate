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
`--settings <file>` (use that settings file); `--fonts <folder>` (read the Blender Pro fonts from
that folder, e.g. `tools/webfonts`, instead of the app's fonts folder); `--edit-demo` (scripted
edit-mode check). These only apply with `--replay`. A bad argument starts live mode and shows the
error in the app window.

Replay reads each screenshot twice (values show only when two reads agree, see Reader state), so it
runs at half the live tick rate. Alert sounds play on the first pass through the folder only; the test
buttons in the app window always play.

`tools/run-app.ps1` does the same build-and-start, but `tools/` is git-ignored and local to this PC.

### Which exe to start

The build output is in `src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\` (the folder name changed
with the two-reader mode). Start the app only from there (or with `dotnet run` above):

    src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\Mining.App.exe
    src\Mining.App\bin\Release\net10.0-windows10.0.19041.0\Mining.App.exe --replay fixtures\screens

An exe anywhere else (an old `publish\` folder, or `bin\Release\net10.0-windows\` without the
`10.0.19041.0`) is an older build without the two-reader mode: do not start it. After starting, check the app
window's **Reader** lines: they must say "two-reader mode" or give a "v1 mode: ..." reason (see Two-reader
mode). If they say neither, you started an old build.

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
Two-reader mode). Restart the app after copying them.

## Two-reader mode

With the fonts in place and Windows text recognition available, the app reads ping numbers with two
independent readers, and the app window's **Reader** lines say "two-reader mode":

- **Template matching** against your harvested templates plus digit templates drawn from the Blender
  Pro fonts (so digits you have no screenshot of, today 4 and 9, can be read), with every v1 rule:
  rock icon, ship rule, confidence floor and margin, thousands format.
- **Windows text recognition (OCR)** on the same tag. It needs the Windows **English (United States)**
  language with its text recognition (OCR) part: Settings > Time & language > Language & region; add
  English (United States) if it is missing.

A number is shown only when both read exactly the same digits, and then, as before, only when the next
read agrees too. Everything else shows the grey "Reading…": the readers disagree, OCR reads nothing,
a doubtful glyph, a tag beside one whose icon may be hidden. This is what lets Gatac Hyun tags read.

Without the fonts, or without text recognition, the app uses the v1 reader unchanged (harvested
templates only, the uniqueness gate below) and the window says why. Panels are always read by the
harvested (Argo) panel reader: a Hyun panel shows the grey "Can't read clearly" pill, which is safe,
until Hyun panel samples are harvested.

Start-up builds the font templates and starts text recognition in the background (about a second);
the Reader lines say "starting" meanwhile.

## Hotkeys

Global hotkeys, active from start-up (defaults shown; change them in the app window's **Hotkeys**
section):

| Keys | Action |
|---|---|
| Alt+Shift+E | Enter or leave overlay edit mode. |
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
(`editModeHotkey`, `thatWasWrongHotkey`, `muteHotkey`, `trainingCaptureHotkey`); an invalid value there falls back to the
default. An older `settings.json` that already gives Alt+Shift+T to another action keeps it; the training
capture then takes Alt+Shift+F8 (or Alt+Shift+F9). A settings file that still has the old Ctrl+Alt
defaults (Ctrl+Alt+E, W, M and T) moves to the Alt+Shift ones once, when it is loaded.

If another program already holds a combination, the app window shows a warning for it. The keyboard
listener still catches it, so the action works, but the other program reacts to the keys too: choose another
combination. If Alt+Shift+M is taken by another program, set the mute hotkey to something
else, or untick **Sounds** in the Alerts section, which does the same thing.

## Edit mode

The **Move overlay** button at the right end of the status bar at the top of the app window does the same as
Alt+Shift+E (with the game not running it tells you to start the game first). Edit mode greys the screen and makes the overlay elements movable: drag to move, mouse wheel to
scale, right-click to reset an element. Sizes and offsets are limited so each note stays near what
it labels. The layout is saved per monitor. The far tag and the panel notes stay where they were first
placed and move only when you drag them here; right-click reset also clears that place, so the next
read number (far tag) or scan panel read (panel notes) places it again.

Edit mode ends and saves when you:

- click **DONE**,
- press Esc (click the dimmed screen first if Esc does nothing; that gives the overlay focus),
- press Alt+Shift+E again,
- or it leaves by itself: when the game window has been gone for 3 seconds (live only) or nothing
  was dragged, scaled or reset for 10 minutes.

## "That was wrong"

Press Alt+Shift+W when the overlay shows something wrong. The app saves the frame (`frame.png`) and
what it read (`reading.json`) into a new folder
`%LOCALAPPDATA%\MiningOverlay\misreads\<yyyyMMdd-HHmmss-fff>\`. These are the material for new
labelled fixtures and templates. (Alt+Shift+E and Alt+Shift+W here are the defaults; the configured
hotkeys apply.)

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

## Sharing stats (optional, off by default)

The Training tab in Settings has a switch called Share anonymous mining stats. It stays off until you turn it on and
agree to the text the app shows. It is separate from sending frames. When it is on, the app sends the developer a short
summary of what it read, at most once a day.

The summary holds:

- for each rock you scanned: the day, the ores with their percentages and quality, the mass, resistance and instability,
  the break verdict and your break mode
- pings, counted by signature and result
- your ship, heads, modules and gadget
- how often the reader read or missed, with your HUD maker, FOV and screen height
- the app and Windows versions, your screen size, display scaling, number of monitors and the game build
- the star system, if Game.log names it
- which days you opened the app (the last 14 at most), which pages you use, and your theme, price source and break mode
- refinery orders added and completed, and counts of updates and errors
- a random ID made on your PC, which links your summaries together

It never holds your player name, chat, coordinates or exact location, file paths, your PC or Windows user name, your
upload token, your email, or anything from a screenshot.

The Show what would be sent button next to the switch opens the next summary exactly as it would go, and Make a new
random ID replaces the ID. Summaries go to a storage bucket the developer runs on Cloudflare. Cloudflare is a US company,
so they may be processed outside your country. They are kept for up to one year. Cloudflare sees your IP address when a
summary is sent; the developer's server code does not store it.

Switching sharing off deletes anything not yet sent from your PC. To have your data deleted, send the developer the
random ID shown in Settings.

Your own counts (rocks scanned, pings read, sessions and so on) are in Your stats on the General tab. They stay on your
PC whether sharing is on or off.

## Display independence

The reader captures the game window's client area wherever it is, normalises each frame to a
reference UI height of 2160 px (templates are harvested at that scale) and maps results back to
screen pixels. The overlay follows the game window across monitors and keeps a layout per monitor.

Below a minimum height the app does not read and says "resolution too low to read reliably". The
setting is `MinReadableHeight` in `settings.json` (default 2000, so a windowed or maximised 4K game
still reads). This is a conservative default, not a measured limit: only native 4K frames have
produced reads so far, and 1440 and 1080 were tested only with resampled copies of the 4K
screenshots, which read nothing. Lower it only after real captures at a lower height pass the eval.

## Reader state (interim)

The reader matches templates of the game's own glyphs; it is not generic OCR. Measured on the
owner's screenshots:

- The accuracy gate **failed** at every height. Wrong ore and wrong value were 0 in every run, but
  the results are self-trained (templates come from the frames that are scored).
- Digit templates for **4 and 9 do not exist yet**. In v1 mode most ping numbers therefore show a
  grey "Reading…" (or "can't read") instead of an ore until 4 and 9 samples are harvested; in
  two-reader mode (see above) the font templates read them, only when OCR agrees.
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
- **Two agreeing reads.** A ping number, or a valid panel, is shown, alerted and logged only when the
  next read (about 0.2 s later) agrees: the same number at the same tag, or the same panel content
  (mass, total SCU, rows and badge; its position may move). Until then the tag shows a grey
  "Reading…" (a tag is found but not read yet), and the panel a grey "Reading…" pill. A target
  therefore shows and sounds about 0.2 s after it is first read. Ship labels and "can't read" results show at once. A read that simply misses
  the tag or panel (nothing read there) does not break the pair for up to 3 reads (about 0.6 s); any
  other read at that place does.
- **Steady overlay.** The overlay never moves on its own (user's decision). The far-tag pop-up and the
  scan-panel notes are each pinned, per monitor, where the first read put them (for the far tag: the
  first read number), saved in settings.json (`farTagPins`, `panelPins`), and move only when you drag
  them in edit mode. Only their text and colour follow each read. There is one far-tag pop-up, for the
  tag nearest the screen centre; the app window lists the others.
- **A read value stays steady.** The reader often alternates, for a number that never leaves the
  screen, between the value, "Reading…" and not finding the tag. The pop-up does not: once a number is
  read, it keeps showing that value while the tag at the same place reads as "Reading…" (for up to 3 s
  since it was last read) or is not found (for up to 1.5 s since it was last seen). "Reading…" shows
  while a tag is found but not read yet; a tag elsewhere, a different number or a ship replaces the
  value at once. This is drawing only: alerts and the session log are unchanged. Other elements (SHIP,
  the panel notes) that one read misses are drawn unchanged for up to 0.6 s. Nothing is held while the
  overlay is hidden or edit mode toggles.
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

Each panel row can show a faint estimated value: ore SCU x refining yield x the UEX in-game refined
price. Yield is the best of Dinyx, Ferron and Pyrometric (editable base yields, defaults 93 / 90 /
88 %, unverified) plus the selected station's modifier for that ore (UEX value, or your own),
capped at 100 %. Default station: Levski. Fees and refining time are not modelled. Prices come from
UEX's public API at run time (the app's only network use; nothing about you is sent) and are
cached; the window shows when they were last updated.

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
- **Other ships' HUD colours.** Only Argo orange (MOLE) and indigo (Gatac Hyun) have been sampled.
  The tag colour is sampled from the game's own tag; when sampling fails it falls back to the last
  sampled colour, then the Argo orange default, which may be wrong for other ships.
- **Resistance 47 % vs 67 %.** The scan panel header and the effective-power line show different
  resistance values (later: 49 % vs 70 %, with the MOLE INFO screen showing 0.71). Which one the
  game uses for the break is unconfirmed; needs a test on a known rock.
- **Ship-label region.** HUD colour resampling watches the top-right corner for a ship change, but no
  screenshot shows a stable ship-name label there (the panel seen is a party/channel label). The
  region is a guess; a false change only costs an extra colour sample.
- **Live overlay checks.** Overlay placement on the running game (other monitors, 150 % scaling),
  click-through, edit mode over the game, the sounds' loudness and the app window's price controls
  have only been checked in replay or by tests, not against the live game.
- **Borderless windowed** play is assumed and has not been confirmed on the owner's setup.
- **Reader coverage** (see Reader state): digits 4 and 9, more Argo panels including an EASY badge,
  and real captures at other resolutions.

## Plate tag reader (Argo, default FOV)

The ping marker (orange pin plus the signature number, near the top centre) is read first by `PlateTagReader`: it looks in
one region for the pin, cuts the digits out, and names each with a small trained network (`models/glyphnet.bin` beside
the exe; see `ml/README.md`). A number is shown only when every glyph is sure and the thousands comma is where it
belongs; Windows text recognition, when available, can only veto a number it contradicts. A marker that is found but not
read shows the grey "Reading…" tag. The older readers still look at the whole frame when there is no such marker.
On 23 labelled Argo markers at default FOV it read 23 right, none wrong, and nothing on 54 frames without a marker
(about 3 ms a frame). The app window's reader status says whether the network is loaded. Default FOV only for now.
