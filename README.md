<p align="center">
  <img src="docs/readme/banner.svg" alt="Substrate" width="720">
</p>

<p align="center">
  A mining helper for Star Citizen on Windows.<br>
  <a href="LICENSE"><img alt="Licence: GPL-3.0" src="https://img.shields.io/badge/licence-GPL--3.0-FBC02D?style=flat-square&labelColor=121212"></a>
  <img alt="Windows 10 and 11, 64-bit" src="https://img.shields.io/badge/windows-10%20%7C%2011-FBC02D?style=flat-square&labelColor=121212">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-FBC02D?style=flat-square&labelColor=121212">
  <img alt="Status: beta" src="https://img.shields.io/badge/status-beta-FF6D00?style=flat-square&labelColor=121212">
</p>

## Description

Substrate reads your screen while you mine in Star Citizen. It shows what each rock holds: the ores, the SCU, a rough
sell value after refining, and whether your ship can break it. It also tracks your refinery orders, shows where each ore can be found,
which blueprints use it, and how far your mining career has got.

## Basics

### What it reads and what it sends

Substrate reads the screen, the same picture you see. It never reads or changes game memory,
never injects anything into the game and never sends it input.

It fetches public prices and refinery data from [UEX](https://uexcorp.space); nothing about you is sent there. It also checks GitHub for updates (see Updates below). It sends the developer cut-outs of the scan panels, pings and refinery terminals it reads, so the reader can learn from them. This is on by default. Untick "Send mining data to the developer" on the Scan page to stop it (see "Sending frames" in [docs/usage.md](docs/usage.md)). Anonymous mining stats are a separate switch. They are on by default and send a short summary about once an hour, and when the app closes, under a random ID. Turn them off in Settings (see "Sharing stats" below).

### Status

Usable, and still rough in places. Tested on captures from 1920x1080 to 3840x2160, mostly with the default FOV, 86.

| Ship | Close-up scan panel reader | Tested at |
|---|---|---|
| Argo MOLE | Templates cut from screenshots | 1920x1080 to 3840x2160, FOV 85 and 86 |
| Gatac Hyun | Small neural text recogniser (see [NOTICE.md](NOTICE.md)) | 3840x2160, FOV 86 |

> [!WARNING]
> Run the game in borderless windowed mode. Exclusive fullscreen cannot be captured.
> If detection fails, use the game's default FOV, 86.

### Install

1. Download `MiningOverlay-<version>-win-x64.zip` from [Releases](https://github.com/Zer0Gravity42/Substrate/releases)
   and unzip it into any folder.
2. Install the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) if you don't
   have it. The app won't start without it.
3. Run `Mining.App.exe`. Windows may warn about an unknown publisher the first time.
4. Set Star Citizen to borderless windowed.

Later versions install from inside the app (see Updates).

<p align="center">
  <img src="docs/readme/screenshots/scan-page.png" alt="The Scan page reading a rock: mass, resistance, ores and quality, and whether your lasers can break it" width="100%">
</p>

## Features

<table>
  <tr>
    <td width="40" align="center"><img src="docs/readme/icons/scan.svg" width="24" alt=""></td>
    <td>The ore behind each far-scan ping number.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/scu-cargo.svg" width="24" alt=""></td>
    <td>SCU and a rough sell value after refining for each scan panel row, priced at the best recent buyer.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/cannot-break.svg" width="24" alt=""></td>
    <td>A can-break or cannot-break pill on each rock, worked out from your saved ship and heads: one head alone, then a gadget, then as many lasers as it takes, named in the pill. A rock that is close says borderline. The game's own difficulty badge is not used.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/alert-bell.svg" width="24" alt=""></td>
    <td>Alert sounds for the ores you are looking for.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/ore-crystal.svg" width="24" alt=""></td>
    <td>In the app window: an ore finder that shows where each ore can be found.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/refinery.svg" width="24" alt=""></td>
    <td>In the app window: refinery tracking for your orders.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/loadout-ship.svg" width="24" alt=""></td>
    <td>In the app window: your ships and their mining gear, and colour themes. The loadout switches to the ship your game log names, and each head, module and gadget shows what it raises or lowers.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/blueprints.svg" width="24" alt=""></td>
    <td>In the app window: a blueprints page. Search them, see what each one needs, and filter to the ones you own. Ownership comes from the "Received Blueprint" lines in your game log, and nothing else from the log is kept. If the game is installed outside the usual folders, choose its folder in Settings.</td>
  </tr>
  <tr>
    <td></td>
    <td>In the app window: a mining career with ranks and achievements, built from your own refinery orders, rocks and stats. It stays on your PC unless you sign in.</td>
  </tr>
  <tr>
    <td></td>
    <td>Optional Discord sign-in. It keeps your career online, so it comes back on another PC, and shows what you are mining on your Discord profile. See [Discord](#discord-optional).</td>
  </tr>
</table>

<p align="center">
  <img src="docs/readme/screenshots/refinery-orders.png" alt="Refinery page with two orders ready to collect and one still refining" width="100%">
</p>

## Details

### Build

You need Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build MiningOverlay.sln -c Release
dotnet run --project src/Mining.App -c Release
dotnet test MiningOverlay.sln
```

Tests that need screenshots, fonts or models skip themselves when those files are missing. [docs/usage.md](docs/usage.md) covers running the app, hotkeys, files and the readers.

### Updates

The app checks GitHub Releases for newer versions and shows a notice when one exists. **Download and restart** installs it after checking the download's SHA-256. Settings and data are kept. To make a release, see [docs/RELEASING.md](docs/RELEASING.md).

### Discord (optional)

Signing in with Discord only happens if you start it. It asks Discord who you are through your own browser, and Substrate keeps:

- your Discord name, display name, ID and profile picture, on your PC, and in the developer's storage for the account
- a copy of your career (refinery orders, stats and career progress), saved online so a second PC can pick it up

Substrate does not keep your Discord access token. Your sign-in token on your PC is encrypted for your Windows user.
Sign out keeps the online copy. Unlink and delete removes the account and everything stored online for it. Your PC
keeps its own copy either way.

The profile card (Show what I'm doing on my Discord profile, in Settings under Discord) is on by default. While Star
Citizen runs, your Discord profile shows "Mining in Stanton" (or whichever system you are in) and your career rank, with a timer. It only talks to the
Discord app on your PC, needs no sign-in, and sends nothing to the developer. Turn it off in Settings and the card goes.

Signing in is the only time Substrate listens on your PC. For a moment it waits on 127.0.0.1, port 53134, for Discord to
send your browser back.

Discord is a trademark of Discord Inc. This is not made by or endorsed by Discord.

### Sharing stats (on by default, anonymous)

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
- whether your Discord link and profile card are on, and how often a sign-in or online save worked or failed. Never your
  Discord name or ID
- a small ping each time the app starts

It never holds your player name, chat, coordinates, exact times (only UTC dates), file paths, your PC or Windows user
name, your invite code, your email, or anything from a screenshot.

The Make a new random ID button in Settings replaces the ID. Summaries go to a storage bucket the developer runs on Cloudflare. Cloudflare is a US company, so summaries may be processed outside your country. They are kept for up to one year. Cloudflare sees your IP address when a summary is sent; the developer's server code does not store it.

Switching sharing off deletes anything not yet sent from your PC. To have your data deleted, send the developer the
random ID shown in Settings.

Your own counts (rocks scanned, pings read, sessions and so on) are in Your stats on the General tab. They stay on your
PC whether sharing is on or off.

The short version of all this, with the Discord parts, is in [PRIVACY.md](PRIVACY.md).

### Not in this repository

These stay out on purpose. Please do not commit them in a pull request.

- Reader models and templates (`models/`, and the templates under `%LOCALAPPDATA%\MiningOverlay`). The Gatac Hyun's text recogniser (`models/textline`) is included in releases.
- Screenshots and training captures. Full frames can show other players' names.
- The HUD font, Blender Pro, which is commercial. The app falls back to a Windows font.
- Local copies of the data tables (`src/Mining.Core/Data/*.local.json`). The committed tables ship with the app: gear and blueprints from the game files, ore locations from SCMDB, and ore qualities from the Star Citizen Wiki. See [NOTICE](NOTICE) for credits. UEX prices are fetched at run time, and blueprint pictures from the Star Citizen Wiki when you open one.

### Licence

GPL-3.0. See [LICENSE](LICENSE).

<sub>Star Citizen is a trademark of Cloud Imperium Games. This is a fan-made tool with no link to Cloud Imperium Games or UEX.</sub>
