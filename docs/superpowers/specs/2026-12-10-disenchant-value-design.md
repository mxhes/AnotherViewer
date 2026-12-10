# Disenchant value — design

Agreed 2026-12-10. Backlog item 3 ("destroy value") from the 2026-12-10 review, reduced to disenchanting (the game has
no milling or prospecting). Short design.

## Why

Green and blue armour and weapons are often listed below what their disenchant materials sell for. The user flips,
crafts and farms; knowing the disenchant value answers both "buy this to disenchant?" and "disenchant or sell my drop?".

## Source data (verified in the installed TSM v4.15.12)

- `…\_forever_\Interface\AddOns\TradeSkillMaster\LibTSMData\Destroy\Disenchant.lua` has a `DATA.Forever = { … }`
  table: per material (`["i:10940"] = { -- Strange Dust`), `sourceInfo` entries
  `{class = Disenchant.ITEM_CLASSES.ARMOR|WEAPON, quality = 2|3|4, minItemLevel, maxItemLevel, matRate, minAmount,
  maxAmount, amountOfMats}`. TSM's value (`LibTSMService/Source/Crafting/Crafting.lua`) = Σ over materials of
  material price × `amountOfMats` for the entry matching the item's class, quality and item level (`amountOfMats`
  already includes the rate).
- `…\LibTSMData\Item\NonDisenchantable.lua` lists items that can't be disenchanted (`["i:…"]` keys).
- The files are "All Rights Reserved": **read them at runtime from the user's install, read-only; never copy them into
  the repo or ship them.** TSM's folder is the flavour folder's `Interface\AddOns\TradeSkillMaster`
  (`WowPaths.FlavourDirectory`).
- ARMOR = item class 4, WEAPON = item class 2 (the `PROFESSION` class is not used in the Forever table and is ignored).
- Item level is not known to the viewer yet: wago.tools `ItemSparse` has an `ItemLevel` column; the item-data download
  adds it to `item_meta.csv` as a sixth column `itemlevel`. Old 5-column files still load (item level unknown).

## Approaches considered

- **Read TSM's tables at runtime — chosen** (correct for this game, follows TSM updates, licence-safe).
- Copy TSM's tables into the repo — rejected: licence.
- Build tables from wowhead-style sources — rejected: unreliable for a custom game.

## Decisions

- Analysis columns **DE Value** (expected materials × material price; price = realm market value, else min buyout of the
  material) and **DE Profit** (`floor(DE Value × 0.95) − MinBuyout`, shown only when > 0 and MinBuyout > 0).
- Blank (null) when: the item is not class 2/4, quality not in the table, is in the non-disenchantable list, has no item
  level, no matching entry, or any of the entry's materials is unpriced. Missing data never reads as zero.
- Built-in Analysis view **Disenchant flips**: min sold/day 0, min market 0, only profitable off, hide flagged off, all
  classes, sort DE Profit descending, a filter `OnlyDisenchantFlips` on (same mechanism as `OnlyVendorFlips`).
- Item details (Overview) shows `Disenchant: 1.85 × Strange Dust, 0.10 × Lesser Magic Essence … ≈ <value>` when known.
- Status text in the view when nothing can be valued: TSM's disenchant data not found (where it looked), or no item
  levels (re-download the item data in Settings).
- No alert rule now.

## Depends on

The vendor-flips plan (the `OnlyVendorFlips` filter pattern and column ordering). Implement that first.

## Left to the builder

Reader internals (a small brace-matching scanner, as in the ledger reader), column order (after Vendor Profit),
the details wording.
