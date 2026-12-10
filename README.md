<p align="center">
  <img src="docs/readme/banner.svg" alt="Substrate" width="720">
</p>

<p align="center">
  A mining helper for Star Citizen on Windows.<br>
  <a href="LICENSE"><img alt="Licence: GPL-3.0" src="https://img.shields.io/badge/licence-GPL--3.0-FBC02D?style=flat-square&labelColor=121212"></a>
  <img alt="Windows 10 and 11, 64-bit" src="https://img.shields.io/badge/windows-10%20%7C%2011-FBC02D?style=flat-square&labelColor=121212">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-FBC02D?style=flat-square&labelColor=121212">
  <img alt="Status: early" src="https://img.shields.io/badge/status-early-FF6D00?style=flat-square&labelColor=121212">
</p>

## Features

<table>
  <tr>
    <td width="40" align="center"><img src="docs/readme/icons/scan.svg" width="24" alt=""></td>
    <td>The ore behind each far-scan ping number.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/scu-cargo.svg" width="24" alt=""></td>
    <td>SCU and a rough sell value for each scan panel row.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/cannot-break.svg" width="24" alt=""></td>
    <td>A can-break or cannot-break pill on each rock, worked out from your saved ship and heads. The game's own difficulty badge is not used.</td>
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
    <td>In the app window: your ships and their mining gear, and colour themes.</td>
  </tr>
</table>

## Screen pixels only

Substrate reads the screen, the same picture you see. It never reads or changes game memory,
never injects anything into the game and never sends it input.

It fetches public prices and refinery data from [UEX](https://uexcorp.space); nothing about you is sent there.
It also checks GitHub for updates (see Updates below). It sends the developer cut-outs of the scan panels, pings and
refinery terminals it reads, so the reader can learn from them. This is on by default. Untick "Send mining data to the
developer" on the Scan page to stop it (see "Sending frames" in [docs/usage.md](docs/usage.md)). Anonymous mining
stats are a separate switch. They are on by default and send a short summary about once an hour, and when the app
closes, under a random ID. Settings turns them off (see "Sharing stats" below).

## Status

Early and rough. Tested at 3840x2160 with the default FOV, 86.

| Ship | Close-up scan panel reader | Tested at |
|---|---|---|
| Argo MOLE | Templates cut from screenshots | 3840x2160, FOV 86 |
| Gatac Hyun | Small neural text recogniser (see [NOTICE.md](NOTICE.md)) | 3840x2160, FOV 86 |

> [!WARNING]
> Run the game in borderless windowed mode. Exclusive fullscreen cannot be captured.
> If detection fails, use the game's default FOV, 86.

## Install

1. Download `MiningOverlay-<version>-win-x64.zip` from [Releases](https://github.com/Zer0Gravity42/Substrate/releases)
   and unzip it into any folder.
2. Install the [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) if you don't
   have it. The app won't start without it.
3. Run `Mining.App.exe`. Windows may warn about an unknown publisher the first time.
4. Set Star Citizen to borderless windowed.

Later versions install from inside the app (see Updates).

## Build

You need Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build MiningOverlay.sln -c Release
dotnet run --project src/Mining.App -c Release
dotnet test MiningOverlay.sln
```

Tests that need screenshots, fonts or models skip themselves when those files are missing.
Running, hotkeys, files and the readers are covered in [docs/usage.md](docs/usage.md).

## Updates

The app checks GitHub Releases for newer versions and shows a notice when one exists.
**Download and restart** installs it after checking the SHA-256. Settings and data are kept.
To make a release, see [docs/RELEASING.md](docs/RELEASING.md).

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

## Not in this repository

These stay out on purpose. Please do not commit them in a pull request.

- Reader models and templates (`models/`, and the templates under `%LOCALAPPDATA%\MiningOverlay`).
  The Hyun's text recogniser (`models/textline`) ships with releases.
- Screenshots and training captures. Full frames can show other players' names.
- The HUD font, Blender Pro, which is commercial. The app falls back to a Windows font.
- Local copies of the data tables (`src/Mining.Core/Data/*.local.json`). The committed tables ship with the app:
  gear from the game files, ore locations and blueprints from SCMDB, and ore qualities from the Star Citizen Wiki;
  see [NOTICE](NOTICE) for credits. UEX prices are fetched at run time.

## Licence

GPL-3.0. See [LICENSE](LICENSE).

<sub>Star Citizen is a trademark of Cloud Imperium Games. This is a fan-made tool with no link to Cloud Imperium Games or UEX.</sub>
