# TSM Viewer: Current Status

Replaces the earlier audit. Checked against the code on 2026-12-09. Build is clean, 109 tests pass. The app was launched and checked through UI Automation (load, realm, search, sort, details); it has not been checked visually (layout, resizing).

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
- **History chart with overlays** (Details > History): tick any of the item's fields to overlay them (realm solid, region dashed; region fields are read from the region scope), pick a timeframe (24 h / 7 / 30 / 90 days / all), optional "Index to 100" to compare different scales, price fields in gold on the left axis and counts on a right axis. Logic lives in `HistoryChartData`/`FieldCatalog` (tested). Checked visually by exporting the plot to PNG against a seeded history database (`TSMVIEWER_HISTORY_DB` overrides the database path for testing).
- **Robustness fixes:** a refresh requested during a load is queued instead of dropped; automatic reloads no longer pop modal errors when TSM is mid-write; the sort order survives reloads, searches and realm switches (`ItemSort`, all columns, nulls last); the stale-data notice is judged on the selected realm's own datasets; one shared price format (`PriceFormatter`); "Export History CSV" now exports the selected item's stored history (`HistoryCsv`) while File > Export CSV (Ctrl+E) exports the item table; unexpected UI errors are logged and shown in a dialog instead of crashing.
- Shortcuts F5, Ctrl+E, Ctrl+F. Settings dialog reverts on Cancel. Clear History works. File logging to `%APPDATA%\TsmViewer\logs\`. Friendly messages for missing file, locked file and zero datasets.

**Tests:** parser, Base36, item table, history store, path locator, item names, regression tests, and a real-file smoke test that skips without a WoW install.

## Open

| # | Item | Notes |
|---|---|---|
| 1 | Verify the UI by running it | Scrolling about 8k rows, sorting, realm switch, watcher refresh, chart with real history. Nothing here has been seen on screen. |
| 2 | Item names: fill the gap | The WoW client cache (read-only) names about 46% of the items (3,659 of 7,959 on this machine); the rest show `Item <id>`. To cover everything, use Settings > Item Names CSV > **Download...** (fetches the ItemSparse table from wago.tools for your game build, after a confirmation, and saves a compact `id,name` CSV to `%APPDATA%\TsmViewer\item_names.csv`), or set the path of your own CSV manually. |
| 3 | Rate scaling: exact match | `regionSoldPerDay` and `regionSalePercent` are shown as raw / 1000 (as in the TSM tooltip). Checked on 4 items: right magnitude on all, but the game's tooltip is 10-36% lower than the file, probably because the game loaded older data. Re-check after a full game restart. |
| 4 | MVVM | All logic is in `MainWindow.xaml.cs`. `CommunityToolkit.Mvvm` is referenced but unused. Optional refactor. |

## Not started (your longer-term goals)

- **History size:** about 120 bytes per stored point, so full-resolution days are the expensive part. If TSM updates realm data about hourly (roughly 50k points per update), expect on the order of 100 MB/day before thinning; check the real update rate after a few days and shorten `HistoryFullResolutionDays` or move to a compact schema (integer item/field IDs) if needed.
- **Analysis:** trends, moving averages, price spreads (for example min buyout vs market value vs region value).
- **Predictions or machine learning:** out of scope in the plan for v1. It needs weeks or months of snapshots first, and the field scaling in item 3 verified.
