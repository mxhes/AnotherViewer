# First-time install from the release zip — design

Agreed 2026-12-10. Backlog item 12 from the 2026-12-10 review.

## Why

The user shares AnotherViewer with friends. Friends download the release zip from GitHub; they have no source, no .NET
SDK and may never have used PowerShell. Today the install scripts (`scripts\Install-App.ps1`,
`scripts\Install-Collector.ps1`) only exist in the repo and build from source, so a friend can only run the viewer from
wherever they unzipped it: no collector at logon, no shortcuts — and (see below) updates would land in the unzip folder.

## Goals

- Unzip, double-click `app\AnotherViewer.App.exe`, press **Install**: the viewer installs itself, with no console window
  and no scripts the user has to run.
- Help menu **Uninstall…**.
- After installing, the existing self-updater works unchanged on the installed copy.

## Non-goals

- No MSI/MSIX/Inno installer, no entry under Windows "Apps & features", no code signing (that is backlog item 13).
- No admin rights, no machine-wide install, no choice of install folder (always `%USERPROFILE%\AnotherViewer`).
- The repo scripts stay for developers.

## Anti-goals

- Deleting anything outside the install folder, the two shortcuts and the scheduled task. Settings, history and logs in
  `%APPDATA%\TsmViewer` are kept unless the user explicitly ticks their deletion on uninstall.
- Silently installing or updating: the prompt is shown, and "No" is remembered.
- A broken half-install when copying fails: the old install (if any) stays usable.

## Current state (verified)

- Release zip: `app\` and `collector\` (self-contained win-x64) plus `Update-Install.ps1`.
- `InstallLayout.TryResolve` treats a folder named `app` as an install when a sibling `collector` exists **or** it sits
  in `%USERPROFILE%\AnotherViewer`. An unzipped release has a sibling `collector`, so today it counts as an install and
  the updater would update the unzip folder in place. Its doc comment claims otherwise.
- The updater runs `Update-Install.ps1` hidden (`powershell.exe -ExecutionPolicy Bypass -WindowStyle Hidden`), which
  waits for the viewer to exit, stops the collector and its task `AnotherViewer Collector`, swaps folders, restarts.
- `Install-Collector.ps1` registers the task: logon trigger for the current user, interactive, limited, restart 5× every
  5 min, no time limit, `IgnoreNew`, working directory = collector folder, exe in
  `%USERPROFILE%\AnotherViewer\collector` (not under AppData: Task Scheduler sometimes can't start from there).
- Shortcuts: `%APPDATA%\Microsoft\Windows\Start Menu\Programs\AnotherViewer.lnk` and `Desktop\AnotherViewer.lnk`.

## Approaches considered

- **A. The viewer installs itself — chosen** (user's pick): one double-click, no console, uninstall inside the app.
- B. `Install.cmd` + PowerShell in the zip — rejected: console window, extra Windows warning for a downloaded `.cmd`,
  script-based uninstall.
- C. MSI/Inno/MSIX — rejected for now: new build tooling; MSIX needs signing (item 13).

## Decisions

### When the prompt appears

At startup, before the main window, when the running viewer is **not** an install (new rule below) and the folder looks
like an unzipped release (`..\collector\AnotherViewer.Collector.exe` exists next to the running `app` folder). A
development build (`bin\Debug`, no sibling collector) never prompts.

New install rule: a viewer is installed when its `app` folder's parent is the install root
(`%USERPROFILE%\AnotherViewer`). The "sibling `collector` anywhere" case is dropped. (Source installs from the scripts
are already in the install root; tests updated accordingly.)

### The dialog

`Install AnotherViewer?` with the version, the target folder, and checkboxes (all on): **Start Menu shortcut**,
**Desktop shortcut**, **Start the background collector at logon**. Buttons: **Install**, **Run without installing**,
plus a checkbox **Don't ask again for this version in this folder**. Only that checkbox is remembered (settings list
`InstallPromptDismissed` of `"<full folder path>|<version>"` entries); "Run without installing" alone asks again next
start. The checkbox applies to all three dialog variants; a newer release unzipped into the same folder asks again.

If an install already exists:
- installed version older than this one → title `Update the installed AnotherViewer (v1.1.0 → v1.2.0)?`, same
  options;
- same or newer → `AnotherViewer v1.2.0 is already installed.` with **Start installed version** / **Run this copy**.
  "Start installed version" starts it (a second viewer window is fine; the viewer has no single-instance rule) and
  exits this copy.

### Install steps (one routine for a fresh install, an update and a partly existing root)

The unzipped viewer is never the installed one, so it can do the whole swap itself; `Update-Install.ps1` is not used
here.

0. **Running installed viewer:** if any `AnotherViewer.App` process runs from `<root>\app` (compare the process's
   main module path), show `Close the running AnotherViewer first.` with **Retry** / **Cancel**. Never kill it.
1. Delete leftovers `<root>\app.install`, `collector.install`, `app.old`, `collector.old` (and the updater's
   `*.failed`) if present.
2. Copy `app\` and, if the collector box is ticked, `collector\` to `<root>\app.install` / `<root>\collector.install`.
   Remove the "downloaded from the internet" mark from every copied file (delete the `Zone.Identifier` alternate data
   stream: `File.Delete(path + ":Zone.Identifier")`, ignoring "not found") — **user's decision**: only the copied files,
   only after the user chose Install.
3. If a collector is being installed: end the task (`schtasks /End /TN "AnotherViewer Collector"`, ignore failure) and
   stop `AnotherViewer.Collector` processes running from `<root>\collector`; wait up to 10 s for them to exit.
4. Swap per folder: existing `X` → `X.old`, `X.install` → `X`. On any failure: move back what was moved, delete the
   `.install` folders, show the error; the old install stays as it was. On success delete the `.old` folders.
5. Shortcuts via the `WScript.Shell` COM object (`CreateShortcut`, target = installed exe, working dir = its folder,
   description `AnotherViewer`) for the ticked boxes.
6. If the collector box is ticked: `schtasks.exe /Create /TN "AnotherViewer Collector" /XML <temp file> /F` with a task
   XML matching `Install-Collector.ps1`'s settings exactly; then `schtasks /Run`.
7. Start the installed viewer, exit this one.

On an update, an **unticked** box means "leave as is": an existing shortcut, task or collector folder is not removed.
A root that exists only partly (e.g. only `collector\`, or `app\` without an exe) is handled by the same routine; an
`app` folder without a readable exe version counts as older.

### Uninstall (Help > Uninstall…, only shown in an installed viewer)

Dialog: what will be removed (install folder, shortcuts, task) and a checkbox **Also delete settings, history and
logs (%APPDATA%\TsmViewer)**, off by default. On confirm: end and delete the task (`schtasks /End`, `/Delete /F`), stop
the collector process from the install folder, delete both shortcuts, then start a hidden PowerShell one-liner that
waits for this viewer's process to exit and deletes `<root>` (a running exe cannot delete its own folder), and exit.

### README

A "Install for friends" section: download the zip, *Extract all*, double-click `app\AnotherViewer.App.exe`, the
SmartScreen step (*More info* → *Run anyway*, because the files are unsigned), press Install. Uninstall via Help.

## Constraints

- No admin rights; everything per-user.
- Testable core: the decisions (is-install, prompt kind, task XML text, the list of paths uninstall removes) live in
  Core as pure code with tests; the WPF dialog and the file/COM/schtasks calls are thin.
- No global state.

## Calls settled after the builder check

Designer's calls unless marked: one in-process install routine instead of reusing `Update-Install.ps1` (avoids its
"collector only if it already exists" rule and a pending-state file); a running installed viewer is asked to be closed,
never killed; unticked boxes on an update leave things as they are; the "don't ask again" memory is per folder and
version; a partly existing root goes through the same routine. Removing the download mark from installed files is the
**user's decision**.

## Left to the builder

Dialog layout and wording beyond the strings above, how the temp staging is named, how errors are shown.
