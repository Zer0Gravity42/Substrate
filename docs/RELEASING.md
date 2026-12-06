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
| `MiningOverlay-<version>-win-x64.zip` | The app folder (Release build): `Mining.App.exe`, `Mining.Updater.exe`, the DLLs, the sounds and the `models` folder, at the zip's top level. |
| `checksums.txt` | `<sha256>  <file name>`, the `sha256sum` format. |

The app refuses a release without both, and a zip without `Mining.App.exe` at its top level.

## One-time setup

1. **Create the public repository** on GitHub (the fresh single-commit repository, a separate task). Releases
   must be in a public repository: the app asks GitHub without a token.
2. **Set the repository in the app.** In `src/Mining.Core/Updates/Releases.cs`, change
   `UpdateSource.Repository` from the placeholder `"OWNER/REPO"` to the real `owner/name`, for example
   `"someone/mining-overlay"`. Until then the app makes no update requests, and Settings says updates are not
   set up in this build. Commit this before the first release: only builds that know the repository can update.
3. **Choose how release builds get the models.** `models\` is git-ignored, so a build from a fresh clone has none,
   and the packaging script stops without it. Either:
   - **Build locally (simplest):** run the script on this PC, where `models\` exists, and upload the two files to
     the release yourself (see "Each release" below). The workflow is then optional; if you keep it, pushing a
     tag without its secrets makes it stop with a message and publish nothing, so either delete
     `.github/workflows/release.yml` or set its secrets.
   - **Build on GitHub:** zip the `models` folder (the zip's top level holds `models\...`) and put it where the
     runner can download it with a plain link and no sign-in (your own storage; the link is kept secret, the file
     is not otherwise published). Then add two repository secrets under Settings > Secrets and variables > Actions:
     `RELEASE_EXTRAS_URL` (the link) and `RELEASE_EXTRAS_SHA256` (the zip's SHA-256, from
     `Get-FileHash -Algorithm SHA256 <zip>`). Update both whenever the models change. Either way the models ship inside every
     release zip (the app needs them), so each release makes them public.
4. **Third-party data.** The local data tables (`src\Mining.Core\Data\*.local.json`, from SCMDB and UEX) are
   embedded into a local build when present, and stay out of git. A build without them uses the committed
   tables. Whether release builds may include them is your licensing call: a local build includes them when the
   files are present; the workflow includes them only if you put them into the extras zip.

### What the workflow does (`.github/workflows/release.yml`)

On a pushed tag `v*`, on a Windows runner:

1. Checks the tag is `vX.Y.Z` or `vX.Y.Z-prerelease`.
2. Downloads the extras zip from `RELEASE_EXTRAS_URL`, checks it against `RELEASE_EXTRAS_SHA256` and unpacks it
   over the checkout (stops if either secret is missing or the hash differs).
3. Runs `scripts/Package-Release.ps1 -Version <tag without v>`.
4. Creates the GitHub release for the tag (marked pre-release for a `-suffix` tag, notes generated from the
   commits) with the zip and `checksums.txt` attached; if a release for the tag already exists, attaches them to it.

It does not run the tests; run them locally before tagging.

## Each release

1. On the branch you release from, run the tests: `dotnet build` and `dotnet test`.
2. Pick the version (`1.2.0`, or `1.3.0-beta.1` for a test version) and make sure it is above the last release.
3. **With the workflow:**

   ```powershell
   git tag v1.2.0
   git push origin v1.2.0
   ```

   Watch the run under the repository's Actions tab; the release appears under Releases with both files.
   Edit its notes on GitHub if you like: the first lines show in the app's notice.

4. **Without the workflow (local build):**

   ```powershell
   powershell -File scripts\Package-Release.ps1 -Version 1.2.0
   ```

   This builds Release into `artifacts\package\...` and writes `dist\MiningOverlay-1.2.0-win-x64.zip` and
   `dist\checksums.txt`. Then create the release for the tag and attach both files, on the website or with:

   ```powershell
   gh release create v1.2.0 dist\MiningOverlay-1.2.0-win-x64.zip dist\checksums.txt --title v1.2.0 --notes "What changed"
   ```

   Add `--prerelease` for a `-suffix` version.

5. Check it: an older copy of the app (for example the previous release unpacked into a spare folder) shows the
   notice within a few seconds of starting, or after **Check for updates** in Settings.

Never replace the zip of a published release without also replacing `checksums.txt`: the app would refuse it.
