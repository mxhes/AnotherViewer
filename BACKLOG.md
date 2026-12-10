# Backlog

Agreed 2026-12-09, triaged 2026-12-10. Planned items have a design in `docs/superpowers/specs/` and an implementation
plan in `docs/superpowers/plans/` (all dated 2026-12-10), written so a separate session can implement them.

## Planned (implement in this order)

| # | Item | Plan | Needs first |
|---|------|------|-------------|
| 1 | **Export to TSM:** group import and shopping strings from the grids' context menus | `2026-12-10-tsm-export.md` | – |
| 2+10 | **Ledger and wealth:** real profit and loss per item from TSM's accounting, net worth over time | `2026-12-10-ledger-wealth.md` | – |
| 4 | **Vendor flips:** columns, view and alert rule | `2026-12-10-vendor-flips.md` | – |
| 3 | **Disenchant value** (no milling/prospecting in this game): columns and view, from TSM's tables read at runtime | `2026-12-10-disenchant-value.md` | vendor flips |
| 6 | **Crafting depth** (reduced): craft-or-buy intermediates, recipes you know, shopping list for N crafts | `2026-12-10-crafting-depth.md` | ledger Task 1, export Task 1 |
| 5 | **Collector tray icon** (Discord/ntfy dropped: a toast is enough) | `2026-12-10-collector-tray.md` | – |
| 12 | **First-time install from the release zip:** the viewer installs itself; uninstall from Help | `2026-12-10-first-install.md` | – |
| 8 | **History chart:** rolling typical range and the model's forecast | `2026-12-10-chart-range-forecast.md` | – |
| 13 | **Signed updates:** own ECDSA signature, key in a GitHub secret | `2026-12-10-signed-updates.md` | the maintainer creates the key (plan Task 3) |

## Later (needs more collected history)

- **Weekday / hour-of-day price patterns** (heatmap per item). Needs weeks of history.
- **Model honesty panel:** how past model alerts turned out after their horizon. Needs 2+ weeks of alerts.

## Dropped

- ~~Cross-realm comparison~~: Forever has no realms.
- ~~Commodity depth~~: no commodity order-book data in this game.
- ~~Discord / ntfy alerts~~: Windows toasts are enough.
- ~~Store changed values only~~ (skip unchanged values in `InsertDatasetValues`): the database is ~11 MB; it would bias the 7-day stats and the "6 snapshots" rule.
- ~~Search filter/sort off the UI thread~~: typing more of a search already only filters the rows shown.
- _Measured 2026-12-09, not needed:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL (~60 ms for one realm's 7-day query).

## Repo hygiene

_Done 2026-12-09._
