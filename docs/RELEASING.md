# Releasing and in-app updates

The app updates itself from **GitHub Releases**. On start (and from **Settings > Updates > Check for updates**)
it asks GitHub for the release list of one repository, and when a newer version is out it shows a quiet notice
in the app window: the version, a few lines of the release notes, **Download and restart** and **Later**.
Nothing is downloaded or installed without that click, and the overlay is never interrupted.

**Download and restart** downloads the release's zip and `checksums.txt`, checks the zip's SHA-256 (any
mismatch: nothing is installed), unpacks it to a temp folder and starts the small updater (`Mining.Updater.exe`,
shipped beside the app). The app then closes; the updater waits for it to exit, copies the whole app folder
to a rollback copy, replaces the app's files, and starts the app again. If any file cannot be replaced, the
files already replaced are put back and the app starts as it was. The next start shows one line saying how it
went. The user's settings and data in `%LOCALAPPDATA%\MiningOverlay` are never touched (the updater refuses
that folder as a target).

Work files: `%TEMP%\MiningOverlay-update\` (`package\staged` the unpacked update, `runner` the updater's temp
copy, `rollback` the previous app folder, `updater.log`). If an update ever leaves the app broken, close it and
copy `rollback\` back over the app folder.

## Version numbers

- Tags are SemVer with a `v`: `v1.2.0`. A prerelease has a suffix: `v1.3.0-beta.1`.
- The tag's version is stamped into the build (`-p:Version=...`), so the running app knows its own version
  (Settings > Updates shows it). A build made without the script says `1.0.0`.
- Prereleases (a `-suffix` on the tag, or GitHub's "pre-release" box) are offered only to users who tick
  **Include test versions (prereleases)** in Settings.
- Drafts and tags that are not SemVer are ignored.

## Release assets

Each release needs two files, both made by `scripts/Package-Release.ps1`:

| File | What |
|---|---|
| `Substrate-<version>-win-x64.zip` (releases up to 1.4.0: `MiningOverlay-<version>-win-x64.zip`) | The app folder (Release build): `Mining.App.exe`, `Mining.Updater.exe`, the DLLs, the sounds and the `models` folder, at the zip's top level. |
| `checksums.txt` | `<sha256>  <file name>`, the `sha256sum` format. |

The app refuses a release without both, and a zip without `Mining.App.exe` at its top level.

## One-time setup

1. **Create the public repository** on GitHub. Releases must be in a public repository: the app asks GitHub
   without a token.
2. **Set the repository in the app.** In `src/Mining.Core/Updates/Releases.cs`, `UpdateSource.Repository` holds the
   real `owner/name`. Until it is set, the app makes no update requests, and Settings says updates are not set up
   in this build. Commit this before the first release: only builds that know the repository can update.
3. **Models.** `models\` is git-ignored, so a build from a fresh clone has none, and the packaging script stops
   without it. Build releases on the PC that has `models\`. The models ship inside every release zip (the app
   needs them), so each release makes them public.
4. **Data tables.** The committed tables (gear, ore atlas, ore quality) ship with every build, with their credits
   in NOTICE. A local `src\Mining.Core\Data\*.local.json` replaces its committed table in a build made where
   it exists, so build releases without local copies unless you mean to publish them. `ShippedDataTests` fails if
   a committed table is empty.

## Each release

1. On the branch you release from, run the tests: `dotnet build` and `dotnet test`.
2. Read the README and the usage guide against this release. The README must describe what the app does now: the
   feature list, the sending and stats sections (details in `docs/usage.md`), the status table, the build steps and
   the "Not in this repository" list. Check that every image it links exists in the repository, and that each icon
   still fits the feature beside it. Fix anything out of date before tagging.
3. Pick the version (`1.2.0`, or `1.3.0-beta.1` for a test version) and make sure it is above the last release.
4. Build the package:

   ```powershell
   powershell -File scripts\Package-Release.ps1 -Version 1.2.0
   ```

   This builds Release into `artifacts\package\...` and writes `dist\Substrate-1.2.0-win-x64.zip` and
   `dist\checksums.txt`.

5. Tag the commit, push the tag, and create the release with both files attached:

   ```powershell
   git tag v1.2.0
   git push origin v1.2.0
   gh release create v1.2.0 dist\Substrate-1.2.0-win-x64.zip dist\checksums.txt --title "Substrate 1.2.0" --notes-file notes.md
   ```

   Add `--prerelease` for a `-suffix` version. Keep the notes in a file outside the repository, and write them
   plainly: the first lines show in the app's notice.

6. Check it: an older copy of the app (for example the previous release unpacked into a spare folder) shows the
   notice within a few seconds of starting, or after **Check for updates** in Settings.

Never replace the zip of a published release without also replacing `checksums.txt`: the app would refuse it.
