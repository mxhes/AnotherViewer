# Analysis upgrades, item metadata and alerts: design

Date: 2026-12-09. Status: awaiting approval. Build order: A (profit/day + trust flags), B (item metadata), C (watchlist + alerts).

## Intent

The user trades on the auction house (Forever flavour, so scopes are not "realms" in the usual sense; do not build cross-realm features). The Analysis tab ranks flips by raw margin, which favours thin, inflated markets. They want:

1. Rankings that reflect how fast an item sells and warn when a number is untrustworthy.
2. Item class/quality/vendor price, so they can filter and read the tables faster.
3. To be told about opportunities even while the viewer is closed.

## Goals

- A: new indicator "Profit/day", trust flags, a "hide flagged" filter.
- B: quality colour, class filter, vendor sell price, from the existing user-triggered wago.tools download.
- C: watchlist with price-below/above rules, one global scan rule, alerts recorded by the collector, shown in the viewer, optional Windows toast (toggle).

## Non-goals

Cross-realm comparison, predictions, crafting margins, weekday patterns, icons, email/phone notifications, any UI item on `BACKLOG.md`. No new network access beyond the existing user-triggered download.

## Anti-goals

- Alert spam (a rule firing on every snapshot).
- The collector or viewer failing because the other holds the database.
- Indicators presented as predictions or as exact (rate scaling is still unverified, see `Fixedplan.md` item 2).

## Approaches (picked: collector-evaluated, stored in history.db)

| | Where rules run | Trade-off |
|---|---|---|
| **A (picked)** | Collector, after each snapshot; rules and alerts in `history.db` | Works with viewer closed; live rule edits; two new tables + toast registration |
| B | Viewer on load | Simple, but nothing fires while the viewer is closed |
| C | Collector, alerts in a JSON file | No new tables, but two writers on one file |

## Part A: Profit/day and trust flags (`TsmViewer.Core/Analysis`)

- `ProfitPerDay = FlipProfit × SoldPerDay` (region sales/day, already scaled by `FieldCatalog.Divisor`). Null if either is missing. Builder's call, mine: `SaleRate` is not multiplied in (it is the chance an auction sells, not a volume). Labelled as an indicator and upper bound (region volume, not this scope's).
- `PriceStats` gains `Median`. Flags are computed in `AnalysisEngine` and exposed as `ItemAnalysis.Flags` (a flags enum plus a display string):
  - `ThinMarket`: `NumAuctions` < 3 or `SoldPerDay` < 1.
  - `Spike`: stats present and `ZScore` >= 2 (price currently far above its 7-day mean; the "deal" may be a blip). Also flag <= -2 as `Dip` (informational, not hidden).
  - `InflatedValue`: stats have >= `MinSamples` points and `MarketValue` > 1.5 × median of the 7-day `minBuyout` series.
  - `RegionFallback`: `MarketValue` missing, so `DealPercent`/`FlipProfit` use `RegionMarketValue`. (Today those are null in that case; with the fallback they are computed from the region value and flagged.)
- Thresholds are named constants in `AnalysisEngine`, covered by tests. They are my proposals.
- Analysis tab: new columns Profit/day and Flags; new checkbox "Hide flagged" (hides `ThinMarket`, `Spike`, `InflatedValue`; not `Dip`/`RegionFallback`). Default sort stays Flip profit.

## Part B: Item metadata

- `ItemNamesDownloader` additionally downloads the `Item` table (ClassID, SubclassID) and reads Quality (`OverallQualityID`) and SellPrice from `ItemSparse` in the same pass over the existing download. Output: `%APPDATA%\TsmViewer\item_meta.csv` (`id,quality,class,subclass,sellprice`); `item_names.csv` stays as is so existing setups keep working. Same safeguards (size cap, atomic write, only on user action, build version in the URL). Column names are looked up by header like today; if a column is missing, metadata for that field is skipped, not an error.
- New `IItemMetaProvider` / `CsvItemMetaProvider` (variant keys like `i:123::i1` map to the base item, as for names). `ItemRow` gets nullable `Quality`, `ClassId`, `SubclassId`, `VendorSellPrice`.
- UI: item name coloured by quality in both grids; a class dropdown ("All" + fixed WoW item class names) on the item table and Analysis tab; vendor sell price shown in the item details Overview. The class name table is a static map in Core. Without `item_meta.csv` everything behaves as today (no colour, class filter hidden).
- The existing "download item names" button/flow triggers both downloads; its text/confirmation mentions both.

## Part C: Watchlist and alerts

**Storage** (`HistoryStore`, created idempotently like the existing schema):
- `watch(scope, item_key, below_copper NULL, above_copper NULL, enabled, PRIMARY KEY(scope,item_key))`
- `scan_rule(id=1, enabled, min_deal_percent, min_sold_per_day)` (single global rule; default disabled)
- `alert(id, created_utc, scope, item_key, kind, message, value, is_read)`; kinds: `below`, `above`, `scan`
- `rule_state(rule_key PRIMARY KEY, active)` where `rule_key` = `below|scope|item`, `above|scope|item`, `scan|scope|item`

**Evaluation** (`AlertEvaluator`, pure, in Core): inputs are the new snapshot's `ItemRow`s (built by `ItemTableBuilder`), the rules, and `rule_state`; outputs are new alerts and the new state. An alert fires on false→true; the state stays true until the condition clears, then re-arms. Scan rule matches use `AnalysisEngine` (deal %, `SoldPerDay`) and skip items flagged `ThinMarket`. `SnapshotCollector.CollectIfChanged` calls it after a successful insert, writing alerts + state in one transaction, and logs each alert. Rules are read fresh from the DB on every snapshot.

**Toast**: `Settings.ToastsEnabled` (default true, my call) with a checkbox in the Settings dialog. The collector shows a toast per new alert, capped at 5 per snapshot with one summary toast for the rest. Toast failures are logged and never stop collection. Toasts need an AppUserModelID registered through a Start Menu shortcut: `Install-Collector.ps1` creates it, the collector project moves to a Windows target framework and uses a toast notification package (e.g. `Microsoft.Toolkit.Uwp.Notifications`/`CommunityToolkit.WinUI.Notifications`); the builder picks the package and verifies it works unpackaged on net11.0.

**Viewer**:
- A "Watchlist" tab: rows of watched items with editable below/above prices (gold), enabled flag, remove; a "Scan rule" box (enabled, min deal %, min sold/day).
- "Add to watchlist" (button in item details and a context action on both grids) creates an entry with empty prices.
- An "Alerts" area: a banner "N new alerts" (unread count) and an alert list (time, item, message), double-click opens the item, "Mark all read". Refreshed after each load and every 60 s.
- `AlertsViewModel`/`WatchlistViewModel` in `TsmViewer.Core/ViewModels`, behind `HistoryStore`, unit-tested like the existing view models.

**Housekeeping**: `Thin` also deletes read alerts older than 30 days and unread ones older than 180 days.

## Constraints

- Viewer and collector may run together; all DB writes are short transactions (WAL, timeout already configured).
- Read-only on the WoW folder; `net11.0`; existing stack only plus the toast package.
- Existing 135 tests keep passing; each part ships with tests (xUnit, existing style).

## Left to the builder

Exact column widths/headers, wording of alert messages and toast text, the toast package, how the watch flag gets onto grids (icon vs. context menu), SQL details.

## Risks

- Toast registration on unpackaged .NET may need a workaround; if it can't be made reliable, the viewer banner still works and the toggle is hidden (decision to be raised with the user).
- Rate fields are unverified (`Fixedplan.md` item 2), so Profit/day and scan-rule sold/day inherit that uncertainty.
