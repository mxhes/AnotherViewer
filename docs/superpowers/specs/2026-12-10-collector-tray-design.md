# Collector tray icon — design

Agreed 2026-12-10. Backlog item 5 from the 2026-12-10 review, reduced by the user: **no Discord/ntfy** ("a toast is
always enough"); the collector gets a tray icon. Short design.

## Why

The collector runs invisibly at logon; the only sign of it is its log. The user wants it to live in the tray: visible,
with quick access to the viewer and its main switches.

## Goals

- Tray icon while the collector runs (not for `--once` or `--test-toast`; `--no-tray` turns it off for headless use).
- Tooltip: `AnotherViewer collector – last snapshot HH:mm` / `– waiting for AppData.lua` / `– paused` (≤ 63 chars).
- Double-click: open the viewer.
- Menu:
  - status line (disabled): `Last snapshot HH:mm (N items)`, or `No snapshot yet`, or the last error (`AppData.lua not
    found`, `Last check failed: <message>` truncated);
  - **Open viewer** — `<collector folder>\..\app\AnotherViewer.App.exe`; hidden when it doesn't exist;
  - **Check now** — wakes the loop immediately;
  - **Windows notifications** (checked) — toggles `Settings.ToastsEnabled` in `settings.json` (same switch as the
    viewer's);
  - **Pause collecting** (checked) — no snapshots, no thinning, no alerts until unticked or the collector restarts
    (not saved);
  - **Open logs folder** — `FileLoggerProvider.DefaultDirectory` in Explorer;
  - **Exit** — stops the collector (until the next logon).
- The icon is removed on every way out: Exit, Ctrl+C/SIGTERM, log-off/shutdown, the updater stopping the process
  (it sends a close; a hard kill can't be handled — Windows removes the icon on mouse-over).

## Non-goals

Discord, ntfy or any network notification (dropped by the user); a tray icon for the viewer; settings UI in the tray.

## Approaches considered

- **WinForms `NotifyIcon` in the collector — chosen:** built into .NET (`UseWindowsForms`), no new package; the
  collection loop keeps running on a background thread, the tray's message loop on the main STA thread.
- A separate tray helper process — rejected: two processes to install, start and keep in sync.
- A third-party tray library (H.NotifyIcon) — rejected: a dependency for what WinForms already does.

## Decisions

- Icon: the viewer's executable icon (`Icon.ExtractAssociatedIcon` of the viewer exe) when found, else
  `SystemIcons.Application`.
- Status state lives in Core (`CollectorStatus`), updated by `SnapshotCollector`; the tray reads it on menu open and
  every 30 s for the tooltip. Texts are built by a pure, tested Core class.
- Logging unchanged; a tray failure (no shell, e.g. in a service session) is logged and the collector keeps running
  without an icon.

## Left to the builder

Menu ordering details, separators, the exact error truncation length.
