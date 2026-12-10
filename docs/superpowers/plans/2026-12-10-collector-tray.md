# Collector Tray Icon Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The background collector shows a tray icon with status, Open viewer, Check now, notifications and pause switches, logs folder and Exit.

**Architecture:** Core gains a thread-safe `CollectorStatus` that `SnapshotCollector` updates, plus `RequestCheck()` and `Paused`; a pure `TrayText` builds the tooltip and status line. The collector runs its loop on a background thread and a WinForms `NotifyIcon` message loop on the main STA thread.

**Tech Stack:** .NET 11 (`net11.0-windows10.0.17763.0`), WinForms `NotifyIcon`, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-collector-tray-design.md`

## Global Constraints

- Tooltip texts exactly: `AnotherViewer collector – last snapshot {HH:mm}`, `AnotherViewer collector – waiting for AppData.lua`, `AnotherViewer collector – paused`; never longer than 63 characters (truncate).
- Status line: `Last snapshot {HH:mm} ({N} items)` / `No snapshot yet` / `AppData.lua not found` / `Last check failed: {message}` (message cut to 60 chars with `…`). Times are local; a snapshot not from today shows `dd.MM. HH:mm`.
- Pause is not saved; Windows notifications toggles and saves `Settings.ToastsEnabled` (`settings.Load()` first, then save).
- Viewer path: `Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "app", "AnotherViewer.App.exe"))`.
- No tray with `--once`, `--test-toast` or `--no-tray`.
- No network access; read-only on the WoW folder (unchanged).

## Review Focus

- Exit while a collection is running: the collection finishes, the loop ends, the icon is removed, the process exits with 0 (Task 2).
- Log-off/shutdown: SIGTERM cancels the loop and closes the message loop; no ghost icon (Task 2).
- No shell available (tray can't be created): logged, collection continues headless (Task 2).
- Pause on, file changes: nothing collected; unpause → the next cycle collects (Task 1).
- Check now while waiting for a missing AppData.lua at startup: looks again immediately (Task 1, Task 2).

---

### Task 1: Status, pause and check-now in Core

**Files:**
- Create: `AnotherViewer.Core/CollectorStatus.cs` (`CollectorStatus` + `TrayText`)
- Modify: `AnotherViewer.Core/SnapshotCollector.cs`
- Test: `AnotherViewer.Tests/CollectorStatusTests.cs`

**Interfaces:**
- Produces:
  - `public sealed class CollectorStatus` — thread-safe (lock); `DateTimeOffset? LastSnapshot`, `int LastItemCount`, `string? LastError`, `bool WaitingForFile`, `bool Paused`; `void Snapshot(DateTimeOffset at, int items)` (clears `LastError` and `WaitingForFile`), `void Failed(string message)`, `void Waiting()`.
  - `public static class TrayText` — `string Tooltip(CollectorStatus s)`, `string StatusLine(CollectorStatus s, DateTimeOffset now)`.
  - `SnapshotCollector`: `CollectorStatus Status { get; }` (new instance by default, settable via init), `bool Paused { get; set; }` (mirrors `Status.Paused`), `void RequestCheck()` (sets the loop's wake event; safe before/after `Run`).
- Behaviour: `CollectIfChanged` returns false immediately while `Paused`; on a new snapshot calls `Status.Snapshot(now, itemCount)` (item count = rows built for the rule run); on its catch calls `Status.Failed(ex.Message)`. `Run` skips `CollectIfChanged`/`ThinIfDue` while paused; `RequestCheck` triggers a cycle without the 3-second debounce.

- [ ] **Step 1: Write the failing tests**
  - `Tooltip_ShowsTheLastSnapshotTime`, `Tooltip_WaitingAndPaused`, `Tooltip_NeverExceeds63Chars`.
  - `StatusLine_TodayYesterdayAndErrors` (exact strings from Global Constraints; long error truncated with `…`).
  - `CollectIfChanged_WhilePaused_CollectsNothing_ThenCollectsAfterUnpause` (temp AppData fixture as in existing collector tests).
  - `CollectIfChanged_UpdatesStatus`, `CollectIfChanged_Failure_SetsLastError` (unreadable path).
  - `RequestCheck_WakesRunImmediately` — `Run` with a 10-minute poll on a background thread; change nothing in the file but call `Reconfigure` to a second fixture, then `RequestCheck()`; within 2 s a snapshot is stored; cancel.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~CollectorStatusTests` — build error.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; full suite passes.
- [ ] **Step 5: Commit** — `git commit -m "feat: collector status, pause and check-now"`

---

### Task 2: Tray icon in the collector

**Files:**
- Modify: `AnotherViewer.Collector/AnotherViewer.Collector.csproj` (`<UseWindowsForms>true</UseWindowsForms>`)
- Create: `AnotherViewer.Collector/CollectorTray.cs`
- Modify: `AnotherViewer.Collector/Program.cs` (`[STAThread]` on `Main`; `--no-tray` in `Options`; run `collector.Run` on a background thread when the tray is on; the startup "waiting for AppData.lua" loop also runs on that thread and waits on a wake handle that Check now sets; `Status.Waiting()` while waiting)
- Modify: `README.md` (Background collection: the tray icon and its menu, `--no-tray`)

**Interfaces:**
- Consumes: Task 1.
- Produces: `internal sealed class CollectorTray : IDisposable` — `CollectorTray(CollectorStatus status, Action checkNow, Action<bool> setPaused, SettingsManager settings, Action exit, ILogger logger)`; `static string ViewerPath`.

Shutdown wiring (the order matters):
1. Exit menu item → `stop.Cancel()`.
2. A continuation on the background loop thread's completion → `tray.Dispose()` (sets `Visible = false`, disposes the icon) and `Application.ExitThread()` via the tray's `SynchronizationContext`.
3. SIGTERM/SIGINT already cancel `stop`, so log-off goes the same way; also handle `Application.ApplicationExit` and `SystemEvents.SessionEnding` → `stop.Cancel()`.
4. `Main` returns after `Application.Run(context)` and the loop thread has joined (≤ 30 s, then return anyway).
If creating the `NotifyIcon` throws, log a warning and run `collector.Run` on the main thread as today.

- [ ] **Step 1: Implement** `CollectorTray` per the spec's menu (status item refreshed in `ContextMenuStrip.Opening`; tooltip refreshed by a 30 s WinForms `Timer` and after each menu action; Windows notifications item: `settings.Load(); settings.Current.ToastsEnabled = !settings.Current.ToastsEnabled; settings.Save();`; Open viewer hidden when `!File.Exists(ViewerPath)`; double-click = Open viewer when it exists; Open logs folder = `Process.Start("explorer.exe", dir)`).
- [ ] **Step 2: Wire `Program.cs`** per the shutdown wiring above.
- [ ] **Step 3: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 4: Check by hand** — `dotnet run --project AnotherViewer.Collector`: icon appears; tooltip shows the last snapshot; Check now logs a cycle; Pause → tooltip `paused`; Windows notifications toggles `ToastsEnabled` in `%APPDATA%\TsmViewer\settings.json`; Exit removes the icon and the process ends; `--no-tray` runs without an icon; `--once` exits without one.
- [ ] **Step 5: README**, then commit — `git commit -m "feat: collector tray icon"`
