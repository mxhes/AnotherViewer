# Backlog

Agreed 2026-12-09. Not scheduled; pulled in when wanted.

## Features

- **Per-weekday / hour-of-day price patterns.** Needs weeks of collected history first.
- ~~Cross-realm comparison~~ dropped: Forever has no realms.
- **First-time install from the release zip** (Start Menu shortcut and collector logon task for people who only have the zip). Updates already work from it; `Install-App.ps1` / `Install-Collector.ps1` still build from source.

### From the 2026-12-10 review (ideas from TSM, Saddlebag Exchange, Undermine Exchange, Oribos Exchange, Auctionator/Journalator, CraftSim)

Roughly by value for effort:

1. **Export to the game:** a TSM group import string or an Auctionator shopping-list string from the selected Analysis/Crafting rows, the watchlist or the model picks.
2. **Real profit and loss:** read TSM's own SavedVariables (`TradeSkillMaster.lua`: sales, purchases, expired, cancelled) for a ledger: realized profit per item, sell-through, and how your actual flips compare with what the Analysis tab predicted.
3. **Destroy value:** disenchant / mill / prospect value as a reference price, and "below destroy value" as a scan rule.
4. **Vendor flips:** flag items whose minimum buyout is below their vendor sell price (the vendor price is already loaded).
5. **More alert channels:** Discord webhook or ntfy.sh; a tray icon for the collector (unread count, pause, open viewer).
6. **Crafting depth:** reagent quality tiers, concentration/multicraft, craft-vs-buy for intermediate materials (recursive cost), shopping list for N crafts.
7. **Weekday / hour-of-day patterns** (heatmap per item; see above).
8. **Bands and forecasts on the history chart:** rolling median +/- 1 sd; the model's predicted price at its horizon.
9. **Model honesty panel:** how past model alerts actually turned out after their horizon.
10. **Portfolio value:** gold tied up in bags/bank/alts at market value, over time (TSM's per-character data).
11. **Commodity depth:** cost of buying N units by walking the order book, if the data allows it.

## Optimizations and code quality

- _Deferred, not worth it unless the database grows:_ store changes only (skip unchanged values in `InsertDatasetValues`). The real database is ~11 MB; it would bias the 7-day stats and the "6 snapshots" rule, and need step-forward fill in queries and thinning.

- _Measured 2026-12-09, not needed now:_ caching `QueryFieldForScope` / computing `PriceStats` in SQL. On the real database (252k points) the 7-day query for one realm takes ~60 ms (7,381 items, 50k points).
- Move search filter/sort off the UI thread if item counts grow (typing more of a search already only filters the rows shown, since 2026-12-10)
- **Signed updates:** sign the release zip (minisign or Authenticode) and check it against a public key built into the viewer, so a compromised GitHub account cannot ship an update. Needs a signing key kept as a repository secret, so it waits for the maintainer to create one.

## Repo hygiene

_Done 2026-12-09._
