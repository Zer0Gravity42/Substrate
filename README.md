<p align="center">
  <img src="docs/readme/banner.svg" alt="Substrate" width="720">
</p>

<p align="center">
  A mining helper for Star Citizen on Windows. It reads the game's HUD while you mine and<br>
  puts a few useful notes on top of it.
</p>

<p align="center">
  <a href="LICENSE"><img alt="Licence: GPL-3.0" src="https://img.shields.io/badge/licence-GPL--3.0-FBC02D?style=flat-square&labelColor=121212"></a>
  <img alt="Windows 10 and 11, 64-bit" src="https://img.shields.io/badge/windows-10%20%7C%2011-FBC02D?style=flat-square&labelColor=121212">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-FBC02D?style=flat-square&labelColor=121212">
  <img alt="Status: early" src="https://img.shields.io/badge/status-early-FF6D00?style=flat-square&labelColor=121212">
</p>

<br>

## What it adds

<table>
  <tr>
    <td width="48" align="center"><img src="docs/readme/icons/scan.svg" width="28" alt=""></td>
    <td>The ore behind each far-scan ping number.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/scu-cargo.svg" width="28" alt=""></td>
    <td>SCU and a rough sell value for each row of the scan panel.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/cannot-break.svg" width="28" alt=""></td>
    <td>A warning when the game marks a rock IMPOSSIBLE.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/alert-bell.svg" width="28" alt=""></td>
    <td>Alert sounds for the ores you are looking for.</td>
  </tr>
  <tr>
    <td align="center"><img src="docs/readme/icons/loadout-ship.svg" width="28" alt=""></td>
    <td>The app window also has an ore finder, refinery tracking, your ships and their mining gear, and a few colour themes.</td>
  </tr>
</table>

## Screen pixels only

> [!NOTE]
> Substrate reads pixels from the screen, the same picture you see. It never reads or changes
> game memory, never injects anything into the game and never sends input to it.

Its only network use is fetching public prices and refinery data from UEX
([uexcorp.space](https://uexcorp.space)). Nothing about you is sent.

## Status

Substrate is early and rough. It is built and tested at 3840x2160 with the game's default FOV.
Other ships, resolutions and FOVs read partly or not at all.

| Ship | Close-up scan panel | Tested at |
|---|---|---|
| Argo MOLE | Templates cut from screenshots | 3840x2160, default FOV |
| Gatac Hyun | A small neural text recogniser (see [NOTICE.md](NOTICE.md)) | 3840x2160, default FOV |

> [!WARNING]
> Run the game in borderless windowed mode. Exclusive fullscreen cannot be captured.

## Build

You need Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build MiningOverlay.sln -c Release
dotnet run --project src/Mining.App -c Release
dotnet test MiningOverlay.sln
```

Tests that need screenshots, fonts or models skip themselves when those files are missing.

More on running, hotkeys, files and the readers is in [docs/usage.md](docs/usage.md).

## Updates

The app updates itself from GitHub Releases. When a newer version exists, a notice appears in
the app window, and **Download and restart** installs it after checking its SHA-256. Your
settings and data are not touched. Settings > Updates has the check button and the options.

To make a release, see [docs/RELEASING.md](docs/RELEASING.md).

## What is not in this repository

Some files the app uses at run time are kept out on purpose. Please do not commit any of them
in a pull request.

| Kept out | Why |
|---|---|
| Reader models and templates (`models/`, and the templates under `%LOCALAPPDATA%\MiningOverlay`) | The templates are made from game screenshots. The Hyun's text recogniser (`models/textline`) ships with releases. Without these files the readers do less or nothing. |
| Screenshots and training captures | Full game frames can show other players' names. |
| The HUD font | Blender Pro is a commercial font. The app falls back to a Windows font. |
| Third-party game data (from SCMDB, UEX and similar) | The app fetches what it needs at run time, or the tables stay local (`src/Mining.Core/Data/*.local.json`). |

## Licence

Substrate is released under the GPL-3.0. See [LICENSE](LICENSE).

<sub>Star Citizen is a trademark of Cloud Imperium Games. This is a fan-made tool and has no link
to Cloud Imperium Games or UEX.</sub>
