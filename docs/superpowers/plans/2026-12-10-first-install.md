# First-Time Install Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A viewer started from an unzipped release offers to install itself (with collector, shortcuts and logon task) to `%USERPROFILE%\AnotherViewer`, and an installed viewer can uninstall itself.

**Architecture:** Pure decisions in Core (`InstallLayout` tightened, `InstallPrompt` classification, `CollectorTaskXml`, `Installer` file operations behind a small `IInstallSystem` seam for processes, shortcuts and schtasks). The App adds a startup dialog, Help > Uninstall… and the real `IInstallSystem`.

**Tech Stack:** .NET 11, WPF, `schtasks.exe`, `WScript.Shell` COM, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-first-install-design.md`

## Global Constraints

- Install root: `InstallLayout.DefaultInstallRoot` (`%USERPROFILE%\AnotherViewer`); folders `app`, `collector`; temp names `app.install`, `collector.install`, `app.old`, `collector.old`; updater leftovers `*.failed` also deleted.
- New install rule: installed ⇔ the folder's last segment is `app` and its parent is the install root. The "sibling `collector` anywhere" rule is removed; `TryResolve` still returns `collectorDir` when `<root>\collector` exists.
- Task name `AnotherViewer Collector`; the task XML matches `scripts\Install-Collector.ps1`: LogonTrigger for the current user, `InteractiveToken`, `LeastPrivilege`, `RestartOnFailure` Count 5 Interval `PT5M`, `ExecutionTimeLimit` `PT0S`, `MultipleInstancesPolicy` `IgnoreNew`, `StartWhenAvailable` true, `DisallowStartIfOnBatteries` false, `StopIfGoingOnBatteries` false, Exec `<root>\collector\AnotherViewer.Collector.exe` with WorkingDirectory `<root>\collector`, Description `Saves TSM price snapshots to the AnotherViewer history database.`
- Shortcuts: `%APPDATA%\Microsoft\Windows\Start Menu\Programs\AnotherViewer.lnk`, `<Desktop>\AnotherViewer.lnk`.
- Download mark: after copying, delete `<file>:Zone.Identifier` for every copied file (ignore not-found). Only the copied files.
- Settings: `List<string> InstallPromptDismissed` (entries `"<full folder path>|<version>"`, case-insensitive compare).
- Never kill the installed viewer; never delete outside the install root, the two shortcuts and the task (plus `%APPDATA%\TsmViewer` only when the user ticks it on uninstall).
- Dialog strings from the spec: `Install AnotherViewer?`, `Update the installed AnotherViewer (v{old} → v{new})?`, `AnotherViewer v{new} is already installed.`, `Close the running AnotherViewer first.`

## Review Focus

- Copy fails half-way (disk full, file locked): the previous install is untouched and runnable, `.install` folders removed (Task 2).
- The installed collector is running during an update: it is stopped, swapped, and the task restarted (Task 2).
- `app` exists in the root without an exe (partial root): counts as older, install proceeds (Task 1).
- The installed viewer is running: install refuses until closed; nothing was copied before that check (Task 2).
- The prompt's `ShutdownMode` trap: closing the dialog must not shut the app down before the main window opens (Task 3).

---

### Task 1: Install layout and prompt decision

**Files:**
- Modify: `AnotherViewer.Core/Updates/InstallLayout.cs` (new rule; fix the doc comment)
- Create: `AnotherViewer.Core/Updates/InstallPrompt.cs`
- Modify: `AnotherViewer.Core/SettingsManager.cs` (`InstallPromptDismissed`)
- Test: `AnotherViewer.Tests/InstallLayoutTests.cs` (update), `AnotherViewer.Tests/InstallPromptTests.cs`

**Interfaces:**
- Produces:
  - `public enum InstallPromptKind { None, FreshInstall, UpdateInstalled, AlreadyInstalled }`
  - `public static class InstallPrompt` — `InstallPromptKind Decide(string baseDirectory, AppVersion running, AppVersion? installed, IReadOnlyCollection<string> dismissed, string? installRoot = null)`; `string DismissKey(string baseDirectory, AppVersion running)`; `AppVersion? InstalledVersion(string? installRoot = null)` (reads `FileVersionInfo.ProductVersion` of `<root>\app\AnotherViewer.App.exe`, strips any `+metadata`, `AppVersion.TryParse`; null when missing/unreadable).
- Rules: `None` when the running folder is an install, or it is not an unzipped release (`..\collector\AnotherViewer.Collector.exe` missing), or its dismiss key is in `dismissed`. Otherwise `installed == null` → `FreshInstall` unless `<root>\app` exists (exe unreadable) → `UpdateInstalled`; `installed < running` → `UpdateInstalled`; else `AlreadyInstalled`.

- [ ] **Step 1: Write the failing tests**
  - `TryResolve_UnzippedReleaseWithSiblingCollector_IsNotAnInstall` (folder outside the root with `app` + `collector`).
  - `TryResolve_InTheRoot_IsAnInstall_WithCollectorWhenPresent`; keep the existing bin\Debug and trailing-separator tests (adapt the sibling-collector test to the new rule).
  - `Decide_DevBuild_None`, `Decide_UnzippedRelease_FreshInstall`, `Decide_OlderInstalled_Update`, `Decide_SameOrNewerInstalled_AlreadyInstalled`, `Decide_AppFolderWithoutExe_Update`, `Decide_Dismissed_None_ButNewerVersionAsksAgain`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter "FullyQualifiedName~InstallLayoutTests|FullyQualifiedName~InstallPromptTests"` — fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; full suite passes (`UpdateViewModel`/applier tests that relied on the sibling rule are updated to use an `installRoot`).
- [ ] **Step 5: Commit** — `git commit -m "fix: an unzipped release is not an install; install prompt decision"`

---

### Task 2: The installer (Core)

**Files:**
- Create: `AnotherViewer.Core/Updates/Installer.cs` (`InstallOptions`, `IInstallSystem`, `Installer`, `CollectorTaskXml`)
- Test: `AnotherViewer.Tests/InstallerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record InstallOptions(bool StartMenu, bool Desktop, bool Collector);`
  - `public interface IInstallSystem` — `bool IsViewerRunningFrom(string appDir)`; `void StopCollector(string collectorDir, TimeSpan wait)` (ends the task and processes from that folder); `void CreateShortcut(string lnkPath, string target, string workingDir)`; `void RegisterCollectorTask(string taskXml)` (create + run); `void RemoveCollectorTask()`; `string StartMenuShortcut { get; }`; `string DesktopShortcut { get; }`.
  - `public sealed record InstallResult(bool Ok, string? Error, string? ViewerExe);`
  - `public sealed class Installer(IInstallSystem system, ILogger? logger, string? installRoot = null)` — `InstallResult Install(string sourceRoot, InstallOptions options)` (`sourceRoot` = the unzipped folder holding `app` and `collector`); `IReadOnlyList<string> UninstallTargets(bool includeData)`; `void UninstallExceptRoot(bool includeData)` (task, collector, shortcuts, data folder when asked).
  - `public static class CollectorTaskXml` — `string Build(string userId, string collectorDir)` (UTF-16 XML per Global Constraints).
- Install order exactly as the spec's steps 0–7 (step 7 = return `ViewerExe`; the App starts it). Unticked options leave existing things alone.

- [ ] **Step 1: Write the failing tests** with temp folders and a fake `IInstallSystem` recording calls:
  - `Install_Fresh_CopiesBothFolders_CreatesShortcutsAndTask`.
  - `Install_RemovesTheDownloadMark` — create `file:Zone.Identifier` on a source file (NTFS temp dir; skip test when ADS unsupported) → absent on the installed copy.
  - `Install_ViewerRunning_RefusesBeforeCopying` (no `.install` folders created, `Error == "Close the running AnotherViewer first."`).
  - `Install_Update_StopsCollectorBeforeSwap_AndSwaps`.
  - `Install_CopyFails_LeavesTheOldInstallUntouched` (make a destination file read-only/locked to force failure; old `app` content unchanged, no `.install`/`.old` left).
  - `Install_UntickedOptions_LeaveExistingThingsAlone` (existing collector folder kept, no task removal, no shortcut calls).
  - `Install_CleansLeftoversFirst`.
  - `CollectorTaskXml_MatchesTheScriptSettings` (asserts each element value from Global Constraints).
  - `UninstallTargets_ListsOnlyTheRootShortcutsAndOptionallyData`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~InstallerTests` — build error.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; full suite passes.
- [ ] **Step 5: Commit** — `git commit -m "feat: in-process installer for the release zip"`

---

### Task 3: Dialogs, uninstall, README

**Files:**
- Create: `AnotherViewer.App/InstallDialog.xaml` (+ `.cs`), `AnotherViewer.App/WindowsInstallSystem.cs` (`IInstallSystem`: process main-module path compare, `schtasks.exe` with the XML written to a temp file, `WScript.Shell` via `Type.GetTypeFromProgID` + `dynamic`)
- Modify: `AnotherViewer.App/App.xaml.cs` (in `OnStartup`, after logging is set up: `InstallPrompt.Decide`; when not `None`, set `ShutdownMode = OnExplicitShutdown`, show the dialog, then restore `OnLastWindowClose` or `Shutdown()` after starting the installed viewer)
- Modify: `AnotherViewer.App/MainWindow.xaml` (+ `.cs`): Help > `Uninstall…`, visible only when `InstallLayout.TryResolve(AppContext.BaseDirectory, …)` is true
- Modify: `README.md` ("Install for friends" per the spec, incl. SmartScreen *More info* → *Run anyway*; the scripts section marked as for developers)

Uninstall flow: confirmation listing `Installer.UninstallTargets(includeData)` with the data checkbox off by default → `UninstallExceptRoot` → start `powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command "Wait-Process -Id {pid} -ErrorAction SilentlyContinue; Remove-Item -LiteralPath '{root}' -Recurse -Force"` (`CreateNoWindow`, working dir `%TEMP%`) → `Shutdown()`.

- [ ] **Step 1: Implement** the dialog (three variants, checkboxes, dismiss checkbox writing `InstallPrompt.DismissKey` to settings), `WindowsInstallSystem`, startup wiring, uninstall.
- [ ] **Step 2: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 3: Check by hand with a real release zip** (run the release workflow manually, download the `release-dry-run` artifact; or publish locally into `app\`/`collector\` of a temp folder): on a test Windows user account or after backing up `%USERPROFILE%\AnotherViewer` — fresh install creates folders, shortcuts, task (`schtasks /Query /TN "AnotherViewer Collector"`), the installed viewer starts, no SmartScreen prompt on it; running the zip again shows "already installed"; Help > Uninstall… removes folder, shortcuts and task and keeps `%APPDATA%\TsmViewer`.
- [ ] **Step 4: README**, then commit — `git commit -m "feat: install from the release zip, uninstall from Help"`
