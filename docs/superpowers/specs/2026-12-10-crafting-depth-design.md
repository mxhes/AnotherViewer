# Crafting depth — design

Agreed 2026-12-10. Backlog item 6 from the 2026-12-10 review, reduced (no quality tiers or concentration: the game is
Classic-era). Short design.

## Why

The user crafts. Today a recipe's cost uses only the auction price of each material, even when the material (Bolt of
Silk Cloth, Heavy Leather…) is cheaper to craft; profit is understated and the user has to work out the real path. There
is also no way to see what to buy for several crafts.

## Goals

1. **Craft-or-buy intermediates (changes the cost — user's choice A).** Each material's unit cost is the cheaper of
   buying it (at the selected *Materials at* basis) and crafting it (recursively). Recipe cost, profit, margin and
   profit/day use it. Checkbox **Craft intermediates when cheaper**, on by default.
2. **Only recipes I know.** Checkbox filtering the grid to recipes a character of the selected realm-faction knows
   (from TSM's file). When on, intermediates are crafted only through known recipes.
3. **Shopping list.** Add a recipe with a number of crafts; the list holds several recipes and is saved. It shows the
   intermediates to craft first, then the materials to buy: needed, owned, to buy, unit price, line cost, total.
   **Copy as TSM shopping search** (export plan's format).

## Non-goals / anti-goals

- No quality tiers, concentration, crafting stats, or skill-up planning.
- A missing price never looks cheap: an uncraftable unpriced material keeps the recipe *Incomplete* as today.
- Never assume the user can craft something they can't when "Only recipes I know" is on.

## Decisions (designer's calls, approved with the design)

- Craft cost of an item = the cheapest *complete* recipe producing it ÷ its `ProductCount`; cooldown recipes are never
  used as intermediates; a loop (item already on the current path) is not crafted; depth is bounded by the loop rule.
- When buy and craft are both known, the cheaper wins; a tie buys. When only one is known, it's used.
- The material line shows `craft 1.20g (buy 1.65g)` / `buy 1.65g`; a crafted material can be expanded to its own
  materials (one level per expand).
- Known recipes: TSM's `f@<faction> - <realm>@internalData@crafts` table: keys `c:<spellId>`, each with `players`
  (`["Name"] = true`). Matches `Recipe.SpellId`.
- Owned = bags + bank + mail of the realm-faction's characters (not auction listings), from TSM's file; 0 with a note
  when the file is not found.
- Shopping-list expansion follows the same craft-or-buy choices as the cost. Needed quantities are whole items: crafts of
  an intermediate = ceil(needed ÷ ProductCount). Owned intermediates are used before crafting more; owned materials
  before buying.
- The list is saved in `settings.json` as `ShoppingList: [{ "spellId": 123, "crafts": 10 }]`; unknown spell ids are
  dropped on load.

## Depends on

- Ledger plan, Task 1 (`TsmSavedVariables` reader) — extended here with the crafts table.
- Export plan, Task 1 (`TsmExport.ShoppingString`, `TsmExportItem`).

## Left to the builder

Layout of the shopping list (suggest a third panel or sub-tab in Crafting), expand control, wording.
