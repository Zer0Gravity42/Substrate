# Substrate

A mining helper for Star Citizen on Windows. It watches the game's HUD while you mine and adds
small notes on top of the game:

- the ore behind each far-scan ping number,
- SCU and a rough sell value for each row of the scan panel,
- a warning when the game marks a rock IMPOSSIBLE,
- alert sounds for the ores you are looking for.

The app window also has an ore finder, refinery tracking, your ships and their mining gear, and
a few colour themes.

## Screen pixels only

Substrate only reads pixels from the screen, the same picture you see. It never reads or
changes game memory, never injects anything into the game and never sends input to it.

Its only network use is fetching public prices and refinery data from UEX
(uexcorp.space). Nothing about you is sent.

## Status

Early and rough. It is built and tested on an Argo MOLE and a Gatac Hyun at 3840x2160 with the
game's default FOV. Other ships, resolutions and FOVs read partly or not at all yet. Run the
game in borderless windowed mode; exclusive fullscreen cannot be captured.

The Hyun's close-up scan panel is read by a small neural text recogniser (see
[NOTICE.md](NOTICE.md)); the Argo's by templates cut from screenshots.

## Build

You need Windows 10 or 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build MiningOverlay.sln -c Release
dotnet run --project src/Mining.App -c Release
dotnet test MiningOverlay.sln
```

Tests that need screenshots, fonts or models skip themselves when those files are missing.

## What is not in this repository

Some files the app uses at run time are kept out on purpose:

- Reader models and templates (`models/`, and the templates under
  `%LOCALAPPDATA%\MiningOverlay`). The templates are made from game screenshots; the Hyun's
  text recogniser (`models/textline`) ships with releases. Without them the readers do less or
  nothing.
- Screenshots and training captures. Full game frames can show other players' names.
- The HUD font (Blender Pro, a commercial font). The app falls back to a Windows font.
- Third-party game data (from SCMDB, UEX and similar). The app fetches what it needs
  at run time, or the tables stay local (`src/Mining.Core/Data/*.local.json`).

Please do not commit any of these in a pull request.

More detail on running, hotkeys, files and the readers is in [docs/usage.md](docs/usage.md).

## Updates

The app can update itself from GitHub Releases: a quiet notice in the app window offers a newer
version, and **Download and restart** installs it after checking its SHA-256 (your settings and
data are never touched). Settings > Updates has the check button and the options. How to make a
release is in [docs/RELEASING.md](docs/RELEASING.md).

## Licence

GPL-3.0. See [LICENSE](LICENSE).

Star Citizen is a trademark of Cloud Imperium Games. This is a fan-made tool and has no link
to Cloud Imperium Games or UEX.
