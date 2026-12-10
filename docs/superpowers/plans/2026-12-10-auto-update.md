# Auto-update Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The viewer detects a newer GitHub release, downloads and verifies it, and swaps the viewer and collector files (restarting both), either on a click or automatically when the viewer is closed.

**Architecture:** A tag-triggered GitHub Actions workflow publishes a self-contained zip plus a SHA-256 file. Core gets an `Updates` namespace (version type, release checker, verifying downloader/stager) and an `UpdateViewModel`; the App adds a banner, a Help item, settings checkboxes and a thin applier that launches `Update-Install.ps1` from the staged folder after the viewer exits.

**Tech Stack:** .NET 11 (preview), WPF, CommunityToolkit.Mvvm, xUnit, Windows PowerShell 5.1, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-10-auto-update-design.md`

## Global Constraints

- Windows x64 only; builds are unsigned; no .NET install required on the user's PC (self-contained publish).
- Release assets are exactly `AnotherViewer-vX.Y.Z-win-x64.zip` and `AnotherViewer-vX.Y.Z-win-x64.zip.sha256`; the zip root holds `app/`, `collector/` and `Update-Install.ps1`.
- Update check: unauthenticated `GET https://api.github.com/repos/mxhes/AnotherViewer/releases/latest`, generic user agent `AnotherViewer-Updater/1.0`, nothing about the user. Prereleases, drafts, non-`vX.Y.Z` tags and equal/older versions are ignored.
- Downloads only from `https://github.com/mxhes/AnotherViewer/releases/download/...`; nothing is extracted or run before the SHA-256 matches.
- Staging lives in `%LOCALAPPDATA%\AnotherViewer\updates\<version>\`; settings, history and logs in `%APPDATA%\TsmViewer` are never touched.
- Check 10 s after start and every 24 h; Help > Check for updates forces one. Settings: `CheckForUpdates` default `true`, `AutoInstallUpdates` default `false`.
- Updates are applied only from an installed layout (viewer folder named `app`, sibling `collector` optional); otherwise the banner button opens the release page.
- Local builds report version `0.0.0-dev`; the first release is `v1.1.0`.
- No global state (a `NoGlobalStateTests` test exists): pass instances, as the rest of Core does.

## Review Focus

- GitHub unreachable, rate-limited (403) or returns garbage: no banner, no exception, no UI stall; retried at the next check (Tasks 3, 6).
- Release missing its checksum or zip asset, or tagged `v1.2`, `v1.2.0-beta` or `latest`: ignored, never offered (Task 3).
- Zip entry that escapes the staging folder (`..\x`, absolute path), or zip without `app/AnotherViewer.App.exe`: rejected and the folder deleted (Task 4).
- Staging folder left half-written by an earlier crash is never reused; only one with the `ready` marker is (Task 4).
- Viewer closed while a download is still running in auto mode: nothing is applied, partial files are removed (Task 6).
- Collector not installed, collector running, or the viewer process already gone when the updater starts (Task 5).
- Old `settings.json` without the new keys loads with the defaults (Task 2).

---

### Task 1: Version type, build-time version and release workflow

**Files:**
- Create: `Directory.Build.props`, `AnotherViewer.Core/Updates/AppVersion.cs`, `AnotherViewer.Tests/AppVersionTests.cs`, `.github/workflows/release.yml`
- Modify: `AnotherViewer.App/AnotherViewer.App.csproj` (drop `AssemblyVersion`/`FileVersion` lines), `AnotherViewer.Core/AnotherViewer.Core.csproj` (same), `AnotherViewer.App/MainWindow.xaml.cs` (About text shows the real version)

**Interfaces:**
- Produces: `public readonly record struct AppVersion(int Major, int Minor, int Patch, string? Pre) : IComparable<AppVersion>` with `static bool TryParse(string? text, out AppVersion version)` (accepts a leading `v`, ignores `+metadata`, `Pre` is the text after `-`), `bool IsPrerelease`, `static AppVersion Current` (from `AssemblyInformationalVersionAttribute` of the Core assembly; `0.0.0-dev` if missing/unparseable), `ToString()` -> `1.2.3` or `1.2.3-dev`, `bool IsNewerThan(AppVersion other)`. A prerelease sorts below the same numbers without one.

- [ ] **Step 1: Write failing tests in `AppVersionTests`:** `TryParse` accepts `v1.2.3`, `1.2.3`, `1.2.3+abc123`, `1.2.3-beta.1` (Pre `beta.1`), `0.0.0-dev`; rejects `1.2`, `v1.2.3.4`, `latest`, `""`, `null`. `IsNewerThan`: `1.10.0 > 1.9.0` (numeric, not text), `1.2.3 > 1.2.3-beta`, equal is not newer, `1.1.0 > 0.0.0-dev`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --filter AppVersionTests`. Expected: FAIL (type missing).
- [ ] **Step 3: Implement `AppVersion`** in `AnotherViewer.Core/Updates/AppVersion.cs` (namespace `AnotherViewer.Core.Updates`).
- [ ] **Step 4: Create `Directory.Build.props`** with `<Version Condition="'$(Version)' == ''">0.0.0-dev</Version>` so every project (App, Core, Collector) takes its version from the build; remove the hard-coded 1.0.0.0 lines from the two csproj files. Change `AboutMenuItem_Click` to show `AppVersion.Current`.
- [ ] **Step 5: Create `.github/workflows/release.yml`:** triggers `push: tags: ['v*.*.*']` and `workflow_dispatch`. One `windows-latest` job: checkout, `actions/setup-dotnet@v4` (`11.0.x`, `dotnet-quality: preview`), `dotnet test AnotherViewer.Tests`, then for the version (tag without `v`, or `0.0.0-dev` on manual runs) `dotnet publish` App and Collector with `-c Release -r win-x64 --self-contained true -p:Version=<ver>` into `stage/app` and `stage/collector`, copy `scripts/Update-Install.ps1` to `stage/`, `Compress-Archive` to `AnotherViewer-v<ver>-win-x64.zip`, write `<sha256-hex>  <zip name>` to the `.sha256` file. Tag runs: `gh release create <tag> <zip> <sha256> --generate-notes`. Manual runs: `actions/upload-artifact` of both files only. Job `permissions: contents: write`.
- [ ] **Step 6: Run** `dotnet test AnotherViewer.Tests` (all pass) and `dotnet build AnotherViewer.sln` (0 errors).
- [ ] **Step 7: Commit** `feat: AppVersion, build-time version and release workflow`.

### Task 2: Update settings

**Files:**
- Modify: `AnotherViewer.Core/SettingsManager.cs` (`Settings`), `AnotherViewer.App/SettingsDialog.xaml`, `AnotherViewer.App/SettingsDialog.xaml.cs`
- Test: `AnotherViewer.Tests/UpdateSettingsTests.cs`

**Interfaces:**
- Produces: `Settings.CheckForUpdates` (`bool`, default `true`), `Settings.AutoInstallUpdates` (`bool`, default `false`).

- [ ] **Step 1: Failing tests:** a `Settings` has the two defaults; a settings file containing only `{"Theme":"Dark"}` loads with `CheckForUpdates == true` and `AutoInstallUpdates == false`; both values round-trip through `SettingsManager.Save`/`Load` on a temp file.
- [ ] **Step 2: Run** `--filter UpdateSettingsTests`. Expected: FAIL.
- [ ] **Step 3: Add the two properties** to `Settings` (with doc comments like their neighbours).
- [ ] **Step 4: Settings dialog:** two checkboxes below the toasts one, bound to the settings object: "Check for updates" and "Install updates automatically" (tooltip: "Downloads in the background and installs when you close the viewer"). Copy both into `_originalSettings` and restore them in `CancelButton_Click`, like `ToastsEnabled`.
- [ ] **Step 5: Run** `dotnet test AnotherViewer.Tests`. Expected: PASS.
- [ ] **Step 6: Commit** `feat: update settings (check, install automatically)`.

### Task 3: Release checker

**Files:**
- Create: `AnotherViewer.Core/Updates/UpdateChecker.cs`
- Test: `AnotherViewer.Tests/UpdateCheckerTests.cs`

**Interfaces:**
- Consumes: `AppVersion` (Task 1).
- Produces: `public sealed record UpdateInfo(AppVersion Version, Uri ZipUrl, Uri ChecksumUrl, string Notes)`; `public interface IUpdateSource { Task<UpdateInfo?> CheckAsync(AppVersion current, CancellationToken ct); }`; `public sealed class UpdateChecker : IUpdateSource` with ctor `(HttpClient? http = null, string repository = "mxhes/AnotherViewer")`, `static UpdateInfo? ParseRelease(string json, AppVersion current, string repository)`, `static bool IsAllowedDownloadUrl(Uri url, string repository)`.

- [ ] **Step 1: Failing tests** (fake `HttpMessageHandler` as in `RecipesDownloaderTests`): a release `v1.2.0` with both assets, current `1.1.0` -> `UpdateInfo` with those URLs and the release `body` as `Notes`; same version -> null; older -> null; `prerelease: true` or `draft: true` -> null; tag `v1.2` / `latest` / `v1.2.0-beta` -> null; missing `.sha256` asset or missing zip -> null; asset URL on another host or outside `/mxhes/AnotherViewer/releases/download/` -> null; HTTP 403, HTTP 500, an exception and invalid JSON -> null without throwing; the request goes to `https://api.github.com/repos/mxhes/AnotherViewer/releases/latest` with user agent `AnotherViewer-Updater/1.0` and no `Authorization` header.
- [ ] **Step 2: Run** `--filter UpdateCheckerTests`. Expected: FAIL.
- [ ] **Step 3: Implement** with `System.Text.Json` (`JsonDocument`); expected asset names are built from the tag (`AnotherViewer-<tag>-win-x64.zip` and `.zip.sha256`); cancellation is rethrown, every other failure is swallowed to null (log nothing here; the view model logs "no update").
- [ ] **Step 4: Run** the filter, then the whole suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: GitHub release checker`.

### Task 4: Verified download and staging

**Files:**
- Create: `AnotherViewer.Core/Updates/UpdateDownloader.cs`
- Test: `AnotherViewer.Tests/UpdateDownloaderTests.cs`

**Interfaces:**
- Consumes: `UpdateInfo` (Task 3).
- Produces: `public interface IUpdatePreparer { Task<string> PrepareAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct); bool TryGetPrepared(UpdateInfo info, out string stagingPath); }`; `public sealed class UpdateDownloader : IUpdatePreparer` with ctor `(HttpClient? http = null, string? rootDirectory = null)` (default root `%LOCALAPPDATA%\AnotherViewer\updates`), `static string ParseChecksum(string text, string zipName)` (first token of the line naming that zip; throws `InvalidDataException` if absent/not 64 hex), `static string Sha256Hex(Stream s)`, `static void ExtractSafely(Stream zip, string destination)`. `PrepareAsync` returns `<root>\<version>\staging` and throws `InvalidDataException` on any verification failure after deleting `<root>\<version>`; progress is 0..1 of the zip bytes.

- [ ] **Step 1: Failing tests** (fake handler serving a small in-memory zip built in the test with `app/AnotherViewer.App.exe` and `collector/AnotherViewer.Collector.exe`): success extracts both folders and writes the file `ready` inside `<root>\<version>` last; wrong checksum -> `InvalidDataException`, folder gone, nothing extracted; malformed checksum file -> same; zip entry `..\evil.txt` and an absolute-path entry -> `InvalidDataException`, nothing written outside the folder; zip without `app/AnotherViewer.App.exe` -> `InvalidDataException`; `TryGetPrepared` is true only when `ready` exists, so a folder left without it (simulated) is not reused and `PrepareAsync` starts clean; zip URL outside the allowed location -> rejected before any request; progress reports reach 1.0.
- [ ] **Step 2: Run** `--filter UpdateDownloaderTests`. Expected: FAIL.
- [ ] **Step 3: Implement** (download zip to a `.part` file, hash while writing, compare, then extract; check each entry's resolved full path starts with the destination full path).
- [ ] **Step 4: Run** filter and full suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: verified update download and staging`.

### Task 5: The swap script

**Files:**
- Create: `scripts/Update-Install.ps1`
- Test: `AnotherViewer.Tests/UpdateInstallScriptTests.cs`

**Interfaces:**
- Produces: `Update-Install.ps1 -ViewerPid <int> -AppDir <path> -StagingDir <path> [-CollectorDir <path>] [-Restart] [-LogPath <path>] [-SkipTask]` where `StagingDir` contains `app\` (and `collector\`); `-SkipTask` skips scheduled-task and process handling of the collector (used by tests); exit code 0 on success, 1 after a rollback.

- [ ] **Step 1: Failing tests** (test helper finds `scripts\Update-Install.ps1` by walking up from `AppContext.BaseDirectory` to the folder holding `AnotherViewer.sln`, runs it with `powershell.exe -NoProfile -ExecutionPolicy Bypass -File` against temp folders, `-SkipTask`, and a `-ViewerPid` of a process that has already exited): app and collector folders replaced with the staged contents and no `.old` or staging folders remain; collector folder absent -> only the app is swapped and no collector folder appears; a staged file locked open by the test (forcing the copy to fail) -> exit code 1, the original app folder content is intact, no `.old` left behind; a `-LogPath` file lists the steps; the script waits for a live `-ViewerPid` (a short `Start-Process` sleeper) and proceeds only after it exits.
- [ ] **Step 2: Run** `--filter UpdateInstallScriptTests`. Expected: FAIL (script missing).
- [ ] **Step 3: Implement the script** following Spec section 4: wait for the pid (60 s timeout), remember whether the process `AnotherViewer.Collector` runs, `Stop-ScheduledTask 'AnotherViewer Collector'` and stop the process (unless `-SkipTask`), for each of app and collector (only if its directory exists) rename to `<name>.old` and copy the staged folder in, on any error remove the partial copy and rename the `.old` folders back, then restart the collector task if it was running, start `AnotherViewer.App.exe` if `-Restart`, delete `.old` and the staging folder (and its parent update folder), log every step with timestamps.
- [ ] **Step 4: Run** the filter, then the whole suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: update swap script with rollback`.

### Task 6: UpdateViewModel

**Files:**
- Create: `AnotherViewer.Core/ViewModels/UpdateViewModel.cs`, `AnotherViewer.Core/Updates/IUpdateApplier.cs`
- Test: `AnotherViewer.Tests/UpdateViewModelTests.cs`

**Interfaces:**
- Consumes: `IUpdateSource`, `IUpdatePreparer`, `UpdateInfo`, `AppVersion`, `SettingsManager`, `IShellActions` (existing, has `OpenUrl`).
- Produces: `public interface IUpdateApplier { bool CanApply { get; } void Apply(string stagingPath, bool restart); }`; `public enum UpdateState { Idle, Available, Downloading, Ready, Failed }`; `public sealed class UpdateViewModel : ObservableObject` with ctor `(IUpdateSource source, IUpdatePreparer preparer, IUpdateApplier applier, IShellActions shell, SettingsManager settings, AppVersion current, ILogger? logger = null)`, properties `State`, `Info` (`UpdateInfo?`), `ShowBanner` (bool), `BannerText` (string), `Progress` (double), `StatusMessage` (string), `Task CheckAsync(bool userInitiated)`, `IAsyncRelayCommand UpdateNowCommand`, `void OnViewerClosing()`, `event Action? ShutdownRequested`.

Behaviour to implement: `CheckAsync` does nothing when `CheckForUpdates` is false and the call is not user-initiated; with an update it sets `Available` and `BannerText` "Version X.Y.Z is available - Update now" (or "... - view release" when `CanApply` is false); when `AutoInstallUpdates` is on and `CanApply`, it immediately downloads (state `Downloading`, then `Ready`). A user-initiated check with nothing new sets `StatusMessage` "You are up to date (X.Y.Z)"; a failed check sets nothing for background checks and a "Could not check for updates" message when user-initiated. `UpdateNowCommand`: if `!CanApply` opens the release page `https://github.com/mxhes/AnotherViewer/releases/latest` and does nothing else; otherwise prepares (or reuses a prepared folder), calls `Apply(staging, restart: true)` and raises `ShutdownRequested`. `OnViewerClosing`: if `State == Ready`, `AutoInstallUpdates` is on and `CanApply`, calls `Apply(staging, restart: false)`; if `Downloading`, cancels the download and applies nothing. A preparation failure sets `Failed`, logs, and shows `StatusMessage` "Update download failed" without throwing.

- [ ] **Step 1: Failing tests** with fake source/preparer/applier covering each sentence above: banner text for both `CanApply` values; no check when disabled (background) but a check when user-initiated; auto mode downloads without applying and applies without restart on `OnViewerClosing`; manual mode `UpdateNowCommand` applies with restart and raises `ShutdownRequested`; `Downloading` + `OnViewerClosing` cancels and never calls `Apply`; preparer throwing `InvalidDataException` -> `Failed`, no exception, no `Apply`; source returning null silently for a background check; user-initiated "up to date" message; an update found twice does not restart a running download.
- [ ] **Step 2: Run** `--filter UpdateViewModelTests`. Expected: FAIL.
- [ ] **Step 3: Implement** with CommunityToolkit.Mvvm like `AlertsViewModel`; use one `CancellationTokenSource` for the download.
- [ ] **Step 4: Run** filter and full suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat: update view model`.

### Task 7: Install layout, applier and window wiring

**Files:**
- Create: `AnotherViewer.Core/Updates/InstallLayout.cs`, `AnotherViewer.App/WpfUpdateApplier.cs`
- Modify: `AnotherViewer.App/MainWindow.xaml` (banner after the alerts banner border; Help menu item), `AnotherViewer.App/MainWindow.xaml.cs`, `AnotherViewer.Core/ViewModels/MainViewModel.cs` (expose `Updates`)
- Test: `AnotherViewer.Tests/InstallLayoutTests.cs`

**Interfaces:**
- Consumes: `UpdateViewModel`, `IUpdateApplier`, `UpdateDownloader`, `UpdateChecker`, `AppVersion.Current`.
- Produces: `public static class InstallLayout { public static bool TryResolve(string baseDirectory, out string appDir, out string? collectorDir); }` (true only when the directory's last segment is `app`; `collectorDir` is the sibling `collector` if it exists, else null); `WpfUpdateApplier : IUpdateApplier` (`CanApply` = `InstallLayout.TryResolve(AppContext.BaseDirectory, ...)`; `Apply` starts `powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File <staging>\Update-Install.ps1 ...` with `-ViewerPid` set to the current process id).

- [ ] **Step 1: Failing tests for `InstallLayout`:** `...\AnotherViewer\app` with a sibling `collector` -> true with both paths; without the sibling -> true, `collectorDir` null; `...\bin\Debug\net11.0-windows` -> false; a trailing separator and mixed case (`APP`) are accepted.
- [ ] **Step 2: Run** `--filter InstallLayoutTests`. Expected: FAIL.
- [ ] **Step 3: Implement `InstallLayout`, `WpfUpdateApplier` and the wiring:** `MainViewModel` creates `Updates` from the same `SettingsManager` and `IShellActions` (constructed with the real checker/downloader/applier by `MainWindow`, passed in; the existing constructor stays usable by tests through an optional parameter). The banner mirrors the alerts banner (bound to `Updates.ShowBanner`/`BannerText`, a button or hyperlink bound to `UpdateNowCommand`, a progress text while `Downloading`). Help menu gets "_Check for updates" (calls `CheckAsync(true)` and shows `StatusMessage` in a message box when it is set). `MainWindow` starts a `DispatcherTimer` that runs `CheckAsync(false)` 10 s after start and then every 24 h, handles `ShutdownRequested` with `Application.Current.Shutdown()`, and calls `Updates.OnViewerClosing()` from `Closing`.
- [ ] **Step 4: Run** `dotnet test AnotherViewer.Tests` and `dotnet build AnotherViewer.sln`. Expected: PASS, 0 errors.
- [ ] **Step 5: Run the viewer** (`dotnet run --project AnotherViewer.App`) and confirm it starts, the Help menu shows "Check for updates", and clicking it reports a result without an error (the repo has no release yet, so "You are up to date").
- [ ] **Step 6: Commit** `feat: wire auto-update into the viewer`.

### Task 8: Docs, dry run and first-release notes

**Files:**
- Modify: `README.md` (new "Updates" section: what is checked, the two settings, how the owner releases with `git tag v1.1.0 && git push origin v1.1.0`, the unsigned-build and checksum limits, that source-built installs report `0.0.0-dev`), `BACKLOG.md` (add "First-time install from the release zip")
- Test: none new (documentation and a manual workflow run)

- [ ] **Step 1: Write the README section and backlog entry.**
- [ ] **Step 2: Push the branch and run the workflow manually** (`gh workflow run release.yml --ref feat/auto-update`), wait for it, download the artifact, and confirm: the zip contains `app/AnotherViewer.App.exe`, `collector/AnotherViewer.Collector.exe` and `Update-Install.ps1`, and the `.sha256` file matches `Get-FileHash` of the zip.
- [ ] **Step 3: Run `Update-Install.ps1` by hand** from the extracted artifact against a throw-away copy of an install folder and confirm the swap and the log.
- [ ] **Step 4: Run** `dotnet test AnotherViewer.Tests`. Expected: PASS.
- [ ] **Step 5: Commit** `docs: describe updates and releasing`.
