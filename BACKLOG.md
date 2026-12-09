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

- _Deferred, not worth it unless the database grows:_ store changes only (skip unchanged values in `InsertDatasetValues`). The real database is ~11 MB; it would bias the 7-day stats and the "6 snapshots" rule, and need step-forward fill in queries and thinning.

- Remove static global state (`ItemTableBuilder._itemNameProvider`, `SettingsManager.CurrentSettings`)
- _Measured 2026-12-09, not needed now:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL. On the real database (252k points) the 7-day query for one realm takes ~60 ms (7,381 items, 50k points).
- Move search filter/sort off the UI thread if item counts grow

## Repo hygiene

_Done 2026-12-09._
