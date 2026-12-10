# Vendor flips — design

Agreed 2026-12-10. Backlog item 4 from the 2026-12-10 review. Short design (a small change).

## Why

On the Classic-era "Forever" game people list greys and vendor trash below what a vendor pays. Buying such a listing and
selling it to a vendor is a sure profit (vendors take no cut and buy without limit). The viewer already loads each item's
vendor sell price (`ItemRow.VendorSellPrice` from `item_meta.csv` or the WoW client cache) but never compares it with the
auction price.

## Goals

- Analysis tab: columns **Vendor Price** (`VendorSellPrice`) and **Vendor Profit** (`VendorSellPrice − MinBuyout`, per
  item, shown only when > 0; null otherwise). Sortable, hideable like every column.
- A filter **Only vendor flips** (rows with a Vendor Profit), part of a view, and a built-in view **Vendor flips**:
  min sold/day 0, min market 0, only profitable off, hide flagged off, all classes, sort Vendor Profit descending,
  only vendor flips on, no hidden columns.
- A third global alert rule on the Watchlist tab: **Alert on vendor flips**, minimum profit per item in gold
  (default 0.1 g = 1000 copper, off by default). Edge-triggered like the scan rule; message
  `<name>: min buyout <price> is <profit> below the vendor price (<vendor price>)`.

## Non-goals / anti-goals

- No guess at how many listings are below the vendor price: only the minimum buyout's listing is known to be (the app
  sees the number of auctions, not their prices). The README says so.
- An item without a vendor price, or without auctions, is never a vendor flip (missing data is not a price).

## Approaches considered

- **Columns + filter + built-in view in the Analysis tab, plus an alert rule — chosen.**
- A separate tab — rejected: would duplicate the Analysis grid.
- Alerts only — rejected: nothing to browse now.

## Decisions

- `ItemAnalysis` gets `long? VendorPrice` and `long? VendorProfit`, computed in `AnalysisEngine.Analyze(ItemRow, PriceStats?)`.
- `AnalysisView` gets a trailing optional `bool OnlyVendorFlips = false` (saved user views without it load unchanged);
  `SameSetup` compares it; `AnalysisFilter` gets `OnlyVendorFlips`.
- Alert rule: `VendorRule(bool Enabled, long MinProfitCopper)` stored like `ScanRule` (table `vendor_rule`, single row),
  `AlertKind.Vendor` appended to the enum, rule key `vendor|scope|item`. Evaluated in `AlertEvaluator.Evaluate` (new
  optional parameter) and passed by `RuleRunner`. Rows missing a vendor price or a positive min buyout keep their state.
- With no item data loaded (no row has a vendor price), the Vendor flips view's status line says to download the item
  data in Settings.

## Left to the builder

Column order (suggest after Flip Profit), checkbox placement in the filter row, toast wording (uses `ToastPlanner` as is).
