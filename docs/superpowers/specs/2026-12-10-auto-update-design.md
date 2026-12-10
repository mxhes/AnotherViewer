# Auto-update (design)

Date: 2026-12-10. Status: awaiting approval.

## Intent

The user wants the viewer to tell its user when a new version is on GitHub, download it, and update both the viewer and the background collector without anyone re-running install scripts. Others will install AnotherViewer too, so this cannot rely on the .NET SDK, a clone of the repo or `dotnet publish` on the user's PC. Today the project publishes nothing: there are no releases, no tags and no built files, and every project is hard-coded to version 1.0.0.0. A "new version" therefore has to start meaning something GitHub publishes.

## Goals

- **Releases.** Pushing a tag `vX.Y.Z` makes a GitHub Actions workflow test, build and publish a GitHub Release with one zip (`AnotherViewer-vX.Y.Z-win-x64.zip`, containing `app/` and `collector/`, both self-contained so no .NET install is needed) and a checksum file (`AnotherViewer-vX.Y.Z-win-x64.zip.sha256`). The version in the tag is stamped into all assemblies.
- **Check.** The viewer asks GitHub for the latest release shortly after it starts and then every 24 hours while it runs, and from a **Help > Check for updates** item. It sends a plain unauthenticated request with a generic user agent and nothing about the user.
- **Alert.** When a strictly newer, non-prerelease version exists, the header shows a banner next to the data-age badge ("Version 1.2.0 is available - Update now").
- **Update now.** The button downloads the zip, verifies it, stages it, closes the viewer, stops the collector, swaps the files and restarts both, then the new version opens.
- **Automatic option.** A Settings checkbox "Install updates automatically" (off by default) downloads in the background as soon as an update is seen and applies it when the viewer is next closed, so the user is never interrupted and the next start is already the new version. A second checkbox "Check for updates" (on by default) turns checking off entirely.
- **Collector.** If a collector install exists (the folder next to the viewer and/or the "AnotherViewer Collector" logon task), it is updated in the same swap and restarted if it was running. If there is none, the update does not create one.
- **Safety.** A damaged or tampered download is rejected and deleted. A failed swap puts the old files back and the old version keeps working.

## Non-goals

- A first-time installer for people who only have the zip (Start Menu shortcut, logon task). Today's `Install-App.ps1` / `Install-Collector.ps1` still work from source; a zip-based first install is a follow-up.
- Updating a collector when the viewer is never opened. The viewer drives updates.
- Delta updates, a release-notes viewer, release channels (beta/prerelease are ignored), "skip this version", downgrades.
- Code signing. The builds are unsigned, so Windows may warn on a manual first download.
- Other platforms or CPUs: Windows x64 only.

## Anti-goals

- An update must never lose settings, history or logs. They live in `%APPDATA%\TsmViewer` and are never touched.
- Nothing is downloaded or run that did not come from this repository's Releases, and nothing is run before its checksum matches. (The checksum catches corruption and a swapped download, not a compromised repository; this is a stated limit, not a hidden one.)
- A failed update check or download must not show errors or slow the viewer; it is logged and retried at the next check.
- The viewer must not restart or close by itself while the user is working (automatic mode applies on close only).

## Constraints

- Existing layout stays: viewer in `%USERPROFILE%\AnotherViewer\app`, collector in `...\collector`, collector started by the per-user logon task "AnotherViewer Collector" and detected through the mutex `Local\AnotherViewer.Collector`.
- A running exe cannot replace itself, so the swap is done by a separate process after the viewer exits.
- CI already builds with the .NET 11 preview SDK on `windows-latest`; the release workflow does the same.
- Repository is public, so the GitHub API and release downloads need no token.

## Approaches considered

1. **GitHub Releases plus our own small updater (chosen).** Keeps the current folders and scripts, adds no dependency, and the zip can later double as a first-time install. Cost: we own the swap logic and must test it well.
2. **Velopack (ready-made installer/updater library).** Proven swap, delta updates and rollback, but it replaces the install model (per-user install location and shortcuts) and needs hooks for the collector's logon task. Heavier than the need.
3. **Update from source** (pull and `dotnet publish`). Needs the SDK on every user's machine; rejected for other people.

The user chose approach 1.

## The design

### 1. Versioning and release pipeline

- All projects take their version from the build (`-p:Version=X.Y.Z`); the checked-in default becomes `0.0.0-dev` so local builds never claim a real version. The running version is read from the assembly's informational version (build metadata after `+` ignored).
- `.github/workflows/release.yml` runs on tags `v*.*.*` (and manually, as a dry run that uploads the zip as a workflow artifact only). Steps: checkout, setup .NET 11 preview, `dotnet test`, `dotnet publish` App and Collector with `-r win-x64 --self-contained -p:Version=<tag without v>` into `app/` and `collector/`, copy `Update-Install.ps1` to the zip root, zip, write the SHA-256 file (one line: `<hex>  <zip name>`), `gh release create` with both assets and generated notes.
- The owner releases with `git tag v1.1.0 && git push origin v1.1.0`. The first release is `v1.1.0`.

### 2. Checking (Core, no UI)

- `UpdateChecker` in `AnotherViewer.Core`: GET `https://api.github.com/repos/mxhes/AnotherViewer/releases/latest` (the API already excludes drafts and prereleases), parse `tag_name`, `body` (release notes, shown as a tooltip) and the two assets by their fixed name pattern. Result: `UpdateInfo(Version, ZipUrl, ChecksumUrl, Notes)` or none. A tag that is not `vX.Y.Z`, an equal or older version, or missing assets means "no update". Any network or parse failure means "no update" plus a log line.
- Only URLs on `github.com` (and GitHub's release download host) over https are accepted for downloads.
- The HttpClient and generic user agent follow `RecipesDownloader`.

### 3. Downloading and staging (Core)

- `UpdateDownloader`: downloads the checksum file and the zip to `%LOCALAPPDATA%\AnotherViewer\updates\<version>\`, compares SHA-256, extracts into `staging\` (rejecting any entry that would land outside it), and checks that `staging\app\AnotherViewer.App.exe` exists. Any failure deletes the folder. A completed staging folder is reused if the user closes the viewer before applying.
- Size is reported through `IProgress<long>` for the banner ("Downloading... 40%").

### 4. Applying (`Update-Install.ps1`, shipped in the zip root)

Run from the staging folder by the viewer as `powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File Update-Install.ps1 -ViewerPid N -AppDir <installed app dir> -CollectorDir <sibling collector dir> -Staging <staging> [-Restart]`.

1. Wait for the viewer process to exit (timeout 60 s, then stop).
2. Note whether the collector is running, then stop the scheduled task and kill the process.
3. For the app and, if it exists, the collector folder: rename the installed folder to `<name>.old`, copy the staged folder in. On any error, delete the partial copy, rename `.old` back, restart the collector if it was running, and write the reason to `%APPDATA%\TsmViewer\logs\update-<date>.log`.
4. On success: start the collector task if it was running, start the viewer if `-Restart`, delete the `.old` folders and the staging folder.
5. Write every step to the same log.

PowerShell (Windows PowerShell 5.1, present on every Windows) was chosen over a compiled updater so the zip does not carry a third copy of the .NET runtime and the logic is readable by users.

### 4a. Where an update may be applied

The viewer applies an update only when it runs from an installed location: its own folder is `app` and a sibling `collector` folder or the installed layout (`%USERPROFILE%\AnotherViewer\app`) matches. A viewer started from Visual Studio or a `bin\Debug` folder still checks and shows the banner, but the button opens the release page instead of swapping files, so a developer's build output is never overwritten. The collector folder is the sibling `..\collector` of the viewer's folder. A viewer installed from source with `Install-App.ps1` reports version `0.0.0-dev`, so it is always offered the newest release; updating moves it to the release build in the same folder.

### 5. Viewer integration (App)

- An `UpdateViewModel` owns the state (idle, available, downloading, ready, failed) and exposes banner text and an Update-now command; `MainWindow` shows it as a banner beside the data-age badge, following the alerts banner.
- Check timer: 10 s after start, then every 24 h; Help menu item forces a check and says so if already current.
- Update now: download, then launch the updater with `-Restart` and shut the viewer down.
- Automatic mode: download when an update is found; if the user closes the viewer while a verified staging folder exists, launch the updater without `-Restart` and let the viewer exit.
- Settings gains `CheckForUpdates` (true) and `AutoInstallUpdates` (false) in `settings.json`, with checkboxes in the Settings dialog. Unknown or damaged values fall back to the defaults, as for the other settings.

## Testing

- Unit: version parsing and comparison (equal, older, prerelease tags, garbage), release JSON parsing (missing assets, wrong host), checksum verification (match, mismatch, malformed file), zip extraction (path escape rejected, missing exe rejected), settings defaults and old-settings-file compatibility.
- Updater script: an xunit test runs `Update-Install.ps1` against temp folders with a fake staging tree: a successful swap, a swap that fails half-way and rolls back, the collector folder missing, and the viewer pid already gone.
- Release workflow: the manual dry-run builds the zip without publishing; the first real tag is the real test and is checked by hand (download the zip, run the updater against a copy).

## What is left to the builder

- Exact banner layout and wording within the existing header style.
- Names of the new classes and where the update code sits inside Core beyond what is stated.
- How to make the updater test run reliably in CI (windows-latest has PowerShell 5.1).
- Zip size: two self-contained runtimes make the zip large (likely 70 MB or more compressed); if that proves unreasonable, share one runtime or trim, but that is not required for the first version.
