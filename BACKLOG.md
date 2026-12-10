# Backlog

Agreed 2026-12-09. Not scheduled; pulled in when wanted.

## Features

- **Per-weekday / hour-of-day price patterns.** Needs weeks of collected history first.
- ~~Cross-realm comparison~~ dropped: Forever has no realms.
- **First-time install from the release zip** (Start Menu shortcut and collector logon task for people who only have the zip). Updates already work from it; `Install-App.ps1` / `Install-Collector.ps1` still build from source.

## Optimizations and code quality

- _Deferred, not worth it unless the database grows:_ store changes only (skip unchanged values in `InsertDatasetValues`). The real database is ~11 MB; it would bias the 7-day stats and the "6 snapshots" rule, and need step-forward fill in queries and thinning.

- _Measured 2026-12-09, not needed now:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL. On the real database (252k points) the 7-day query for one realm takes ~60 ms (7,381 items, 50k points).
- Move search filter/sort off the UI thread if item counts grow

## Repo hygiene

_Done 2026-12-09._
