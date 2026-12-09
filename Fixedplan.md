# TSM Viewer: Current Status

Replaces the earlier audit. Checked against the code on 2026-12-09. Build is clean, 76 tests pass. The app was launched and checked through UI Automation (load, realm, search, sort, details); it has not been checked visually (layout, resizing).

Stack (deliberate, see the plan §3): `net11.0`, WPF, `System.Data.SQLite`, OxyPlot, CsvHelper.

## Done

**Core (`TsmViewer.Core`)**
- `AppDataParser`: parses the real `AppData.lua`. Fields are aligned with row values (an off-by-one bug was fixed), skipped rows are counted, the APP_INFO version is kept, and reads retry on locked files.
- `Base36`, `HistoryStore` (SQLite snapshots with `INSERT OR IGNORE`, chart query, `ClearAll`), `PathLocator` (any folder under the WoW directory), `SettingsManager`, `CsvItemNameProvider`.
- `ItemTableBuilder`: one row per realm and item. Region data is joined onto realm rows, APP_INFO and empty scopes are excluded, and lookups are indexed.

**App (`TsmViewer.App`)**
- Auto-detects the data file, or uses the path from Settings. A picker appears when several installs exist.
- Realm dropdown, search by name, item key or ID (250 ms debounce), numeric sorting with nulls last, price converter.
- Status bar with item count, skipped rows, per-dataset times, and the stale-data (24 h) notice.
- Detail panel: Overview, History (OxyPlot, field and timeframe dropdowns, "not enough snapshots" message) and Raw tabs.
- Every load saves a history snapshot. Loading runs off the UI thread and keeps selection, realm and search text. The file watcher is re-armed on each file change with a 1 s debounce.
- CSV export of the current view: raw copper plus gold-decimal columns, UTF-8 with BOM.
- Item names: WoW client cache first (`Cache\ADB\<locale>\DBCache.bin`, read-only), then an optional CSV (simple `id,name` or wago.tools-style columns, quoted fields, variant keys like `i:123::i1` map to the base item).
- **Background collector** (`TsmViewer.Collector`, runs hidden): watches `AppData.lua`, saves a snapshot to the shared `history.db` whenever TSM rewrites the file, polls every 5 minutes as a safety net, single instance. `scripts/Install-Collector.ps1` publishes it and registers a logon task (installed here as the task "TsmViewer Collector"; the executable lives in `%USERPROFILE%\TsmViewer\collector` because Task Scheduler could not launch it from `%LOCALAPPDATA%`). History DB uses WAL so the viewer and collector can run together.
- **History thinning** (`HistoryStore.Thin`, `RetentionPolicy`): per series, the last 7 days stay at full resolution, 7-90 days keep the latest point per UTC day, older keeps the latest per week. Day/week-aligned cutoffs, chunked transactions, idempotent, never deletes a lone point. The collector runs it at start and then at most once every 24 h. Days are configurable (`HistoryFullResolutionDays`, `HistoryDailyDays` in `settings.json`). Measured: 1.08M rows thinned in about 5 s, 132 MB -> 16 MB.
- Shortcuts F5, Ctrl+E, Ctrl+F. Settings dialog reverts on Cancel. Clear History works. File logging to `%APPDATA%\TsmViewer\logs\`. Friendly messages for missing file, locked file and zero datasets.

**Tests:** parser, Base36, item table, history store, path locator, item names, regression tests, and a real-file smoke test that skips without a WoW install.

## Open

| # | Item | Notes |
|---|---|---|
| 1 | Verify the UI by running it | Scrolling about 8k rows, sorting, realm switch, watcher refresh, chart with real history. Nothing here has been seen on screen. |
| 2 | Item names: fill the gap | The WoW client cache (read-only) names about 46% of the items (3,659 of 7,959 on this machine); the rest show `Item <id>`. To cover everything, download an ItemSparse CSV export (e.g. from wago.tools; columns `ID` and `Display_lang` are recognised) and set its path in Settings. |
| 3 | `regionSoldPerDay` and `regionSalePercent` scaling | Stored and exported raw. Needs checking against the in-game TSM tooltip before use. |
| 4 | MVVM | All logic is in `MainWindow.xaml.cs`. `CommunityToolkit.Mvvm` is referenced but unused. Optional refactor. |
| 5 | Sort order after reload or realm switch | The numeric sort is reset on reload and not reapplied after filtering. |
| 6 | Stale notice | Uses the newest dataset overall, not the selected realm. |

## Not started (your longer-term goals)

- **History size:** about 120 bytes per stored point, so full-resolution days are the expensive part. If TSM updates realm data about hourly (roughly 50k points per update), expect on the order of 100 MB/day before thinning; check the real update rate after a few days and shorten `HistoryFullResolutionDays` or move to a compact schema (integer item/field IDs) if needed.
- **Analysis:** trends, moving averages, price spreads (for example min buyout vs market value vs region value).
- **Predictions or machine learning:** out of scope in the plan for v1. It needs weeks or months of snapshots first, and the field scaling in item 3 verified.
