# Crafting tab (design)

Date: 2026-12-09. Status: awaiting approval.

## Intent

The user wants to know what is worth crafting. Two questions, both asked in the conversation: "what is the most profitable thing to craft right now?" (a ranked list) and "is this particular recipe worth making?" (a single-recipe check). Flipping already has a tab; crafting does not, and the viewer already holds every price needed: this is a join between a recipe table and the prices the app has loaded.

## Goals

- A new **Crafting** tab with a grid of recipes ranked by profit per craft (default), for the selected realm (the tab follows the realm selector like the Analysis tab).
- Per recipe: the product, the profession, the cost of the materials, the value of the product, the profit after the 5% auction house cut, the margin, the product's region sales per day and profit per day (an upper bound, as in the Analysis tab), plus a warning column.
- A **search box** that finds a recipe by recipe name, product name or material name, so a single recipe can be checked without scrolling.
- A **breakdown panel** for the selected recipe: each material with its count, unit price and line total, then the material total, the product value, the 5% cut and the profit. Materials without a price are listed as such.
- Filters like the Analysis tab: minimum region sales per day, only profitable, hide flagged, profession dropdown, hide recipes with unpriced materials.
- Recipe data comes from a **one-time download** from wago.tools for the user's own game build, stored next to the item names. Network access happens only after an explicit yes, as with the item names today.

## Non-goals (first version)

- Saved views, a column picker, sparklines or CSV export for this tab (the Analysis tab has them; copy later if wanted).
- Skill levels, recipe cooldowns, "skill-up value", reagent procs, specialisations, or what the player already owns.
- Treating a material as craftable ("or make it yourself"): materials are priced at the auction house only.
- Vendor prices for materials: the item tables give what a vendor pays for an item, not what it charges, so vendor-sold reagents show as unpriced.
- Detecting which recipes the player knows.

## Anti-goals

- No recipe may look profitable because a price was silently missing or zero. A missing material price makes the recipe "incomplete" (shown, flagged, hidden by default), never cheap.
- A missing, damaged or outdated recipe file must not break the viewer or any other tab. The Crafting tab then says how to download the data.
- The tab must not make startup or realm switching slower in a way the user can notice (about 2,350 recipes against about 8,000 priced items).

## Approaches considered

- **A. A Crafting tab** (chosen): a ranked grid plus a breakdown panel and a search. Reuses the Analysis tab's filter and sort patterns. Biggest option, but the only one that answers both questions.
- **B. Crafting columns in the Analysis tab:** least new screen, but most rows would be empty, flips and crafts would mix in one list, and materials are not rows, so the single-recipe check has no place.
- **C. A crafting-cost section in the item detail only:** smallest, but it cannot answer "what should I craft?".

## Data source (checked against the live tables for the user's build)

wago.tools serves these tables for the user's build, using the same URL pattern as the item names (`https://wago.tools/db2/<Table>/csv?build=<build>`):

| Table | Used for |
|---|---|
| `SpellEffect` | `Effect` = 24 (create item) gives the product: `EffectItemType`, quantity `EffectBasePointsF`, owner `SpellID` |
| `SpellReagents` | materials: `Reagent_0..7` and `ReagentCount_0..7` per `SpellID` |
| `SkillLineAbility` | which skill line (profession) teaches the spell: `Spell`, `SkillLine` |
| `SkillLine` | profession names |
| `SpellName` | recipe names (`ID`, `Name_lang`) |

About 4.7 MB in total. Joining them gives about 2,350 recipes that have materials, a created item and a profession. Product ids match the item names the viewer already uses (for example Copper Bar, Bolt of Runecloth).

Observed in the data, to be handled deliberately:
- Quantity per craft is `EffectBasePointsF`: mostly 1, sometimes 2 to 5, and 100 or 200 for ammunition. 94 recipes have 0; treat 0 as 1. One spell has two create-item effects: skip it (not a normal recipe).
- Only `DifficultyID` 0 appears for create-item effects.
- The build parameter is the one the item-names downloader already resolves from the TSM data path.

The download is converted once to a compact file, `recipes.csv` in `%APPDATA%\TsmViewer`, one line per recipe: spell id, name, profession id, profession name, product item id, product count, materials as `itemId:count` pairs. A new setting `RecipesCsvPath` (empty = none) points to it. The Settings dialog gets a second download button next to the item-names one, with the same confirmation text pattern, listing what is fetched and where it is saved.

## How the numbers are computed

For the selected realm, from the loaded item rows:

- **Material unit price:** min buyout. A choice **Material price: Min buyout | Market value** sits in the tab's filter bar (default min buyout, because the player buys at the current lowest price, as in the flip logic). A material with no positive price makes the recipe incomplete.
- **Product value:** market value, falling back to the region market value (same rule and same "region fallback" flag as the Analysis tab). No positive value means the recipe has no profit and is left out of the ranked list; the status line counts how many were left out.
- **Cost** = sum over materials of count x unit price. **Revenue** = product count x product value, times 0.95 (rounded to whole copper, like the flip profit). **Profit** = revenue minus cost. **Margin** = profit / cost.
- **Sales per day, profit per day and flags** for the product come from the same analysis the Analysis tab uses (`AnalysisEngine.Analyze` on the product's item row), so "thin market", "spike", "inflated value" mean the same thing in both tabs, and "Hide flagged" hides the same items. Profit per day uses profit per craft x the product's region sales per day, labelled as an upper bound like today.
- Item ids in the recipe file match item rows by item key (the part the app already uses for plain items).

## The tab

Layout, top to bottom: a filter bar (Search, Profession, Material price, Min region sold/day, Only profitable, Hide flagged, Hide incomplete); a status line ("2,350 recipes; 1,904 priced; ..." plus the how-to-download hint when there is no recipe file); the grid; the breakdown panel for the selected row (below the grid, collapsible if space is tight). Columns: Recipe/Product, Profession, Cost, Value, Profit, Margin, Profit/day, Sold/day, Flags. Sorting follows the Analysis tab (click a header; best values first; missing values last). Prices render with the gold/silver/copper colours and profit with the up/down colours of the current theme. Jumping from a row to its product in the Items tab is not part of this version.

Defaults: Only profitable on, Hide flagged on, Hide incomplete on, Min region sold/day 10, sorted by profit descending.

## Structure (for the plan)

- `AnotherViewer.Core`: `Recipe` and `RecipeCsv` (reader for the compact file, tolerant of damaged lines), `RecipesDownloader` (fetch the five tables, convert, write; tested with fake HTTP like `ItemNamesDownloader`), `CraftingEngine` (pure: recipes + item rows + options -> `CraftResult` list with a per-material breakdown), `CraftingViewModel` (filters, search, sort, selection, status; async update like `AnalysisViewModel`), settings field `RecipesCsvPath`.
- `AnotherViewer.App`: the tab and breakdown panel in `MainWindow.xaml`, the Settings button and handler, wiring in `MainWindow.xaml.cs`. No logic in code-behind.
- Tests: Core only, TDD: converter from wago-shaped fixtures, the CSV round trip and damaged lines, the engine (cost, quantity > 1, the 5% cut rounding, region fallback, missing material, missing product, zero quantity), view model (filters, search across recipe/product/material names, sort, selection breakdown, no recipe file).

## What is left to the builder (my calls, marked)

- *My call:* skill line to profession mapping. A recipe can be taught by several skill lines; take the first that is a real profession and name it by `SkillLine.DisplayName_lang`; recipes with none are listed under "Other".
- *My call:* the recipe file is a plain CSV (like the item files) rather than a database table, because it is replaced as a whole and read once per run.
- *My call:* a realm switch recomputes off the UI thread, the same pattern as the Analysis tab.
- Exact column widths, header texts and the breakdown panel's styling follow the existing tabs and themes.
- Verify the product-quantity reading (`EffectBasePointsF`) on a few well-known multi-output recipes during implementation; if it proves wrong for a group, the engine is the only place to adjust.
