# Backlog

Agreed 2026-12-09, triaged 2026-12-10, reviewed 2026-12-20. Items 1 to 13 have a design in
`docs/superpowers/specs/` and an implementation plan in `docs/superpowers/plans/`; later items were small enough to
go without.

## Done

| # | Item | Plan | PR |
|---|------|------|----|
| 1 | **Export to TSM:** group import and shopping strings from the grids' context menus | `2026-12-10-tsm-export.md` | #36 |
| 2+10 | **Ledger and wealth:** real profit and loss per item from TSM's accounting, net worth over time | `2026-12-10-ledger-wealth.md` | #37 |
| 4 | **Vendor flips:** columns, view and alert rule | `2026-12-10-vendor-flips.md` | #38 |
| 3 | **Disenchant value:** columns and view, from TSM's tables read at runtime | `2026-12-10-disenchant-value.md` | #39 |
| 6 | **Crafting depth:** craft-or-buy intermediates, recipes you know, shopping list for N crafts | `2026-12-10-crafting-depth.md` | #40 |
| 5 | **Collector tray icon** | `2026-12-10-collector-tray.md` | #41 |
| 12 | **First-time install from the release zip;** uninstall from Help | `2026-12-10-first-install.md` | #42 |
| 8 | **History chart:** rolling typical range and the model's forecast | `2026-12-10-chart-range-forecast.md` | #43 |
| 13 | **Signed updates:** ECDSA signature on every release zip, checked before installing (first signed release v1.7.0) | `2026-12-10-signed-updates.md` | #44 |
| 14 | **Command palette (Ctrl+K):** jump to a view, run an action or open an item. F5, Ctrl+F and Ctrl+1 to 7 already existed | none | #50 |
| 15 | **Saved views for the Items tab:** search, class, sort and columns under a name (Analysis already had views) | _no plan; small change_ | #51 |
| 16 | **Farming tab:** herbs, ore, leather, cloth, meat and elementals with the Analysis numbers and value per day (fishing added in #54). No drop chances yet (no Forever loot data) | none | #53 |
| 17 | **Data health window** (File menu or Ctrl+K): snapshots per day, longest gap, database size and growth, thinning note, "Back up database"; alert refresh moved off the UI thread; accessibility names on the main grids, your own sales and purchases on an item's Overview tab, Farming and Crafting CSV export | none | #56 |
| 18 | **Tooltips** on columns, controls and rows across the app | none | #55 |
| 19 | **Whole-project review (2026-12-20):** bug fixes, cleanup and documentation, see below | none | _review PR_ |

## Later (needs more collected history)

- **Price model (ML):** on hold until about 4 to 8 weeks of hourly history exist (11 days on 2026-12-20, no
  `model.json` yet). Keep *Keep full history* on until then.

- **Weekday / hour-of-day price patterns** (heatmap per item). Needs weeks of history.
- **Model honesty panel:** how past model alerts turned out after their horizon. Needs 2+ weeks of alerts.

## Ideas (added 2026-12-11, not yet designed)

- **Price-change digest on startup:** a summary of what moved most since the last session. _Small to medium._
- **Compare items on one chart:** 2 to 4 items normalized to percent change. _Medium._
- **Alert snooze and quiet hours.** _Small to medium._
- **Batch crafting planner:** plan crafts across professions with one merged shopping list, exported to TSM. _Medium._
- **Ledger profit over time:** by day, week or month, with a goal line. _Medium._
- **Pop-out multi-window layout.** _Large._
- **Farming drop chances:** needs a loot source that matches the Forever game (classic emulator data does not). _Unknown size._

## Dropped

- ~~Cross-realm comparison~~: Forever has no realms.
- ~~Commodity depth~~: no commodity order-book data in this game.
- ~~Discord / ntfy alerts~~: Windows toasts are enough.
- ~~Store changed values only~~ (skip unchanged values in `InsertDatasetValues`): the database was ~11 MB when this was decided; with full history it grows about 8.6 MB per day (99 MB after 11 days, measured 2026-12-20), which is still fine. Skipping values would bias the 7-day stats and the "6 snapshots" rule.
- ~~Search filter/sort off the UI thread~~: typing more of a search already only filters the rows shown.
- _Measured 2026-12-09, not needed:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL (~60 ms for one realm's 7-day query).

## Repo hygiene

_Done 2026-12-09._

## Review 2026-12-20: open suggestions

Fixed in the review PR: see its description. These were found but left for later, roughly by value:

- **Gold log owner key:** gold logs are stored under the bare character name, so two characters with the same name
  on different factions would share one log. Harmless on Forever today (one realm); key by "Name - Faction - Realm"
  with a migration if that changes.
- **Net worth region:** `NetWorthValuer` takes the first region scope it finds; fine with one region.
- **Shared recipe and TSM file caches:** `recipes.csv` is parsed by Crafting, Farming and Ledger on every refresh,
  and `TradeSkillMaster.lua` by Crafting, Ledger and the ledger sync. One cache keyed by path and write time would
  remove the repeats.
- **Detail overview after reload:** the disenchant, forecast and "My sales" rows can show the previous run's values
  until the item is selected again, because the Analysis and Ledger refreshes finish after the details are built.
- **Overlapping refreshes:** Analysis (model, disenchant table) and Crafting (TSM file) update caches from
  overlapping background runs; guard them with a lock or swap one immutable value.
- **Thinning cost over years:** each daily thinning starts from the oldest point and scans `samples` without an
  index on `download_time`; remember a "thinned up to" mark per zone once the database is large.
- **Duplicated code:** the saved-view logic of Items and Analysis, the grid sort helpers in Ledger, Crafting,
  Analysis and Farming, and repeated XAML (row style with context menu, quality name cell, signed percent cell,
  toolbar bands) could each be shared.
- **UI:** theme the Expander and ProgressBar for Dark; show a focus edge on check boxes and combo boxes; build row
  tooltips on hover only; show an empty-state text in the Alerts and Watchlist grids and hide the empty shopping
  list headings; keep a dot for the nav badges when the left panel is folded; validate the Crafts box; cap the
  Crafting recipe panel so the grid stays visible in a 900 x 500 window.
- **Release workflow:** split test and publish into two jobs so the tests never run with a write token.
