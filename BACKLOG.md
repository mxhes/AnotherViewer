# Backlog

Agreed 2026-12-09, triaged 2026-12-10. Each planned item has a design in `docs/superpowers/specs/` and an
implementation plan in `docs/superpowers/plans/` (all dated 2026-12-10).

## Done (2026-12-10)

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
| 14 | **Command palette (Ctrl+K):** jump to a view, run an action or open an item. F5, Ctrl+F and Ctrl+1 to 7 already existed | none | this PR |
| 15 | **Saved views for the Items tab:** search, class, sort and columns under a name (Analysis already had views) | _no plan; small change_ | #51 |
| 16 | **Farming tab:** herbs, ore, leather, cloth, meat and elementals with the Analysis numbers and value per day. No drop chances yet (no Forever loot data) | none | this PR |

## Deferred

- **Signed updates** (13, `2026-12-10-signed-updates.md`): implemented in draft PR #44, not merged. It waits for the
  maintainer to create the signing key and the `RELEASE_SIGNING_KEY` secret (plan Task 3); merging it without the
  public key in `UpdateSignature.TrustedKeys` would make every viewer refuse every update.

## Ideas (proposed 2026-12-11, not yet triaged)

Small first: 1, 3 and 5. Best medium: 7.

1. **Saved views and filter presets** (small): name and switch search, class filter, sort and columns (Items, Analysis).
2. **Price-change digest on startup** (small to medium): biggest movers since the last open, for watchlist and ledger items.
3. **Keyboard shortcuts and command palette** (small): Ctrl+F, Ctrl+1..6 tabs, F5, Ctrl+K jump to item or tab.
4. **Compare items side by side** (medium): 2 to 4 items on one chart, normalized to percent change (History).
5. **Alert snooze and quiet hours** (small to medium): snooze an alert, optional toast quiet window (Alerts, collector).
6. **Crafting batch planner** (medium): merge shopping lists across crafts, subtract owned, one TSM shopping string.
7. **Ledger profit over time** (medium): realized profit per day/week/month with an optional gold-per-week goal line.
8. **Pop-out windows** (large): chart or grids in separate windows for a second monitor.

## Later (needs more collected history)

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
- ~~Store changed values only~~ (skip unchanged values in `InsertDatasetValues`): the database is ~11 MB; it would bias the 7-day stats and the "6 snapshots" rule.
- ~~Search filter/sort off the UI thread~~: typing more of a search already only filters the rows shown.
- _Measured 2026-12-09, not needed:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL (~60 ms for one realm's 7-day query).

## Repo hygiene

_Done 2026-12-09._
