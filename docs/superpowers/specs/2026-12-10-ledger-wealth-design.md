# Ledger and wealth — design

Agreed 2026-12-10. Backlog items 2 (real profit and loss) and 10 (portfolio value) from the 2026-12-10 review, built
together because both read the same TSM file.

## Why

The user flips, crafts and farms on the "Forever" game (Classic-era, one realm "Normal", Horde; two characters, one a
bank character; TSM v4.15.12). The viewer shows what *should* be profitable; it cannot show what actually was. TSM
already records every sale, purchase, expiry, gold change and the current inventory in its SavedVariables. The user
wants two answers from it:

1. **Which items are actually worth my time?** — per item, what came in and went out.
2. **Am I getting richer over time?** — gold plus the value of what I own, as a line over time.

## Goals

- A new **Ledger** tab with two views: **Items** (per-item profit and loss) and **Wealth** (net worth over time).
- The ledger history is kept in `history.db`, so it survives TSM trimming its own accounting data.
- Read-only on the WoW folder, like everything else.

## Non-goals

- No editing of TSM data; no writing to the WoW folder.
- No per-craft cost allocation (TSM does not record which craft used which materials). Only an *estimate* column.
- No guild bank, no other realms or game flavours, no cross-account merging.
- Not a replacement for TSM's in-game ledger; it's a view for deciding what to spend time on.

## Anti-goals

- A number that looks exact but is guessed. Anything estimated is labelled "estimate" and blank when it cannot be
  computed (same rule as the Crafting tab: a missing price must never look cheap or free).
- Double-counting: re-importing the same file twice, or the viewer and the collector both importing, must never add
  rows twice. Gold moved between the user's own characters is not income.

## Source data (verified in the user's file and the installed TSM v4.15.12 source)

File: `<flavour folder>\WTF\Account\<account>\SavedVariables\TradeSkillMaster.lua`, where the flavour folder is the one
the AppData file lives in (`WowPaths.FlavourDirectory`, e.g. `…\World of Warcraft\_forever_`). Several accounts → the
most recently written file; a setting `TsmSavedVariablesPath` (empty = automatic) overrides it.

The file is one Lua table of `["<scope>@<name>@<section>@<key>"] = value` entries. Scope prefixes: `r@<realm>` (realm),
`s@<character> - <faction> - <realm>` (character), `f@<faction> - <realm>`, `g@ ` (global). Needed keys:

| Key | Value | Use |
|---|---|---|
| `r@<realm>@internalData@csvSales` | CSV string, header `itemString,stackSize,quantity,price,otherPlayer,player,time,source` | sales |
| `r@<realm>@internalData@csvBuys` | same header | purchases |
| `r@<realm>@internalData@csvExpired` | `itemString,stackSize,quantity,player,time` | expired auctions |
| `r@<realm>@internalData@csvCancelled` | same as expired | cancelled auctions |
| `r@<realm>@internalData@csvIncome` / `csvExpense` | `type,amount,otherPlayer,player,time` | gold income/expense (e.g. `Money Transfer`, `Repair Bill`) |
| `s@<char>@internalData@money` | copper | gold now |
| `s@<char>@internalData@goldLog` | CSV `minute,copper` (minute = unix seconds / 60) | gold over time |
| `s@<char>@internalData@bagQuantity`, `bankQuantity`, `mailQuantity`, `auctionQuantity` | table `["i:123"] = count` | inventory now |
| `g@ @internalData@warbankQuantity`, `warbankMoney`, `warbankGoldLog` | as above (account-wide) | inventory/gold now |

CSV values: newlines are written as `\n` inside the Lua string. `price` is **per item, already after the auction house
cut** for auction sales (`LibTSMService/Source/Ledger/Mail.lua`: `floor((bid - ahcut) / quantity + 0.5)`); never subtract
the cut again. `quantity` is the number of items in the record. `time` is unix seconds. `source` is e.g. `Auction`,
`Vendor`, `Trade`, `COD`. Item strings are TSM's (`i:3822`, `i:11967::1:12726`); map them to the viewer's item keys with
the same base-item rule as the rest of the app (`ItemKeys.TryGetItemId`, base item).

The user's own characters are the `s@…` entries' character names. Realm and faction come from the character key
(`Name - Horde - Normal`). The viewer's realm scope (`Normal-Horde`) maps to realm `Normal`, faction `Horde`.

## Approaches considered

- A. Parse the TSM file on every load, compute in memory, store only daily net-worth points — rejected: the ledger would
  only reach back as far as TSM keeps it, and TSM trims old accounting data (`accountingTrimmed`).
- **B. Import into `history.db` — chosen.** New ledger and gold-log rows are copied into the database (duplicates
  skipped); a net-worth point is stored once per day. The Ledger tab reads the database. History survives TSM's
  trimming and sits next to the price history.
- C. Read through TSM's desktop app or an API — not possible: no accounting API exists.

## Decisions

### Import (Core)

- A read-only reader for `TradeSkillMaster.lua` that extracts only the keys above (the file is ~700 KB; no Lua
  interpreter; same spirit as `AppDataParser`). Unknown or malformed entries are skipped and counted, never fatal.
- **When:** the collector imports whenever the TSM file changes (watched like the AppData file, plus its poll); the
  viewer imports on load and when the file changes if no collector is running (same rule as alert evaluation).
- **De-duplication:** TSM records have no id, and two identical records (same item, price, player, second) can be real.
  Key each record by all its fields plus its *occurrence number* among identical records in the file (0, 1, 2…) and
  insert with `INSERT OR IGNORE` on that key. Re-importing the same file adds nothing; a trimmed file adds nothing and
  deletes nothing.
- **Gold log:** imported per character into the database the same way (key: character, minute).
- **Net worth:** at most one point per realm-faction per local day: total gold (characters of that realm-faction +
  warbank) and inventory value (all locations, all those characters + warbank), stored with the count of items and how
  many had no price. See "Calls settled" 2 and 3 for prices and timing.
- **Valuing inventory:** per item, the realm market value, falling back to the region market value, falling back to the
  vendor sell price (`ItemMeta.SellPrice`); items with none of these count as "unpriced" (value 0, counted separately
  and shown). Items on the auction house are valued the same way (not at their listing price).

### Ledger tab — Items view

One row per item (base item) for the selected realm, over the chosen period:

| Column | Definition |
|---|---|
| Sold | quantity sold |
| Revenue | Σ quantity × price over sales |
| Bought | quantity bought |
| Spend | Σ quantity × price over purchases |
| **Net cash** | revenue − spend |
| Avg sell / Avg buy | revenue ÷ sold, spend ÷ bought (blank when 0) |
| Sell-through | units sold at auction ÷ (units sold at auction + expired + cancelled); blank when the denominator is 0 |
| Last sale | newest sale time |
| Sources | the sale sources seen, e.g. `Auction, Vendor` |
| **Est. craft profit** | for items that are a recipe product in `recipes.csv`: units sold × (avg sell − the recipe's current material cost per item, from the Crafting tab's calculation at the selected *Materials at* basis). Blank when not a product or when the recipe is incomplete (unpriced material). Header says "(estimate)". |

- **Filters:** period (Last 7 days, Last 30 days, All), source (All, Auction, Vendor, Other), character (All or one),
  search by name or id. Default: Last 30 days, All, All.
- **Totals** line above the grid: revenue, spend, net cash, gold income and expenses from `csvIncome`/`csvExpense`
  **excluding** `Money Transfer` between the user's own characters, and repair bills as one total.
- Sorting like the other grids (numeric columns descending first). Double-click opens the item's details. The new
  export context menu (TSM export plan) can be added later; not required here.
- Before the first import or when no TSM file is found, the tab says why and where it looked.

### Ledger tab — Wealth view

- A line chart (OxyPlot, as the History chart): **gold** over time (sum of the imported gold logs of the realm-faction's
  characters, step-wise: each character's last known value carried forward), and **net worth** (the daily points) from
  the first point on.
- Above it: today's gold, inventory value, net worth, change over 7 and 30 days (blank until there are points that far
  back), and "N items unpriced".
- A small table of where the value sits: per character and location (bags, bank, mail, auction, warbank).

### Settings, README

- Setting `TsmSavedVariablesPath` (empty = automatic) in `Settings` and the Settings dialog, next to the AppData path.
- README section "Ledger" describing the above, including that sale prices are already after the cut and that net worth
  builds up from the day the feature is installed.

## Constraints

- No global state (`NoGlobalStateTests`); pass instances.
- Schema additions only (`CREATE TABLE IF NOT EXISTS`); `ClearAll` (clear price history) must not delete ledger, gold
  log or net-worth data; thinning must not touch them.
- Viewer and collector may run at the same time: imports must be idempotent and safe concurrently (one transaction per
  import; `INSERT OR IGNORE`; the net-worth day row replaced with an upsert).

## Calls settled after the builder check (designer's calls, flagged for the user)

1. **Trades between the user's own characters are not income or spend.** A sale or purchase whose `otherPlayer` is one
   of the user's own characters (any `s@…` character name on the account) is imported but marked *internal* and left
   out of every Items column and total (Sold, Revenue, Bought, Spend, averages, sell-through, estimate). Same rule as
   `Money Transfer`. A later-added character makes earlier rows with that name internal too (the flag is computed at
   read time from the current character list, not stored).
2. **Net-worth valuation uses the database, identically in both processes.** Prices come from `history.db`: the newest
   stored `marketValue` of the realm scope, else the newest `regionMarketValue` of the region scope, else the vendor
   sell price from `item_meta.csv` (`Settings.ItemMetaCsvPath`), else unpriced. Viewer and collector call the same Core
   code, so whichever writes last writes the same number for the same data. The collector does not need the WoW client
   cache.
3. **A net-worth point is taken when the TSM file changed, dated by the file.** Holdings are only known when TSM writes
   the file (logout, `/reload`). The point's day is the local day of the file's last write time; a later change on the
   same day replaces it. Days without play have no point; the chart draws a step line between points, and the 7- and
   30-day changes compare with the newest point at or before that many days ago.
4. **Est. craft profit uses the minimum-buyout basis and the cheapest recipe.** The Crafting tab's default *Materials at*
   (`MaterialPriceBasis.MinBuyout`) is used; the Ledger does not follow the Crafting tab's selector. When several
   recipes make the item, the one with the lowest complete material cost per item is used; if none is complete, the
   column is blank.
5. **Faction:** imported records keep their `player`. The Items view shows records whose `player` is a character of the
   selected realm-faction, plus records whose `player` is not a known character (kept rather than silently dropped).

## Left to the builder

Table and column names, class names, the reader's internals, chart styling, the exact layout of the tab, how the Items
and Wealth views are switched (sub-tabs or a toggle).
