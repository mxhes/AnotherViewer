# Backlog

Agreed 2026-12-09. Not scheduled; pulled in when wanted.

## Features

- **Crafting margins** (recipe-based profit). Needs a recipe data source (e.g. wago.tools tables). Large; its own project.
- **Per-weekday / hour-of-day price patterns.** Needs weeks of collected history first.
- ~~Cross-realm comparison~~ dropped: Forever has no realms.

## UI

- Column chooser, saved filters and presets (e.g. "Profitable, >=5 sold/day, >=50g")
- Multi-select export; export the Analysis table
- "Data is N h old" badge and a collector-running indicator
- Chart: hover tooltips, zoom/pan, volume overlay, min/mean/max bands, compare series
- Sparklines in the Analysis grid
- Dark theme
- Context menu: copy item name/link, open on Wowhead

## Optimizations and code quality

- Store changes only (skip unchanged values in `InsertDatasetValues`; step-forward fill in queries and thinning)
- Watchers (`MainViewModel.ArmWatcher`, `SnapshotCollector.Run`) also listen to `Created`/`Renamed`
- Collector: `CancellationToken` for clean shutdown
- Remove static global state (`ItemTableBuilder._itemNameProvider`, `SettingsManager.CurrentSettings`)
- Cache `QueryFieldForScope` per (realm, snapshot time) or compute `PriceStats` in SQL
- `HistoryStore`: dispose `queryCommand` in `QueryHistory`, real `Dispose`, structured logging instead of interpolated strings, call `PerformMaintenance` or drop it, `VACUUM` after `ClearAll`
- Move search filter/sort off the UI thread if item counts grow

## Repo hygiene

- Update README (Features list lacks Analysis/History/Collector; `TsmViewerpp` install-path typo; confirm `net11.0`)
- Move plan docs (`TSM_Auction_Data_Viewer_Plan_v2.md`, `Fixedplan.md`) to `docs/`
- GitHub Actions workflow running `dotnet test` on Windows
- Clean leftover `obj/*_wpftmp*` artifacts locally
