# Export to TSM (group import and shopping search) — design

Agreed 2026-12-10. Backlog item 1 from the 2026-12-10 review. Short design (a small change).

## Why

The viewer finds things worth doing (deals, crafts, watched prices), but acting on them in game means typing items into
TSM one by one. The user flips, crafts and farms on the "Forever" game (Classic-era, TSM v4.15.12 installed; Auctionator
is not installed). Getting the viewer's picks into TSM with one paste closes that gap.

## Goals

- From the selected rows of the **Items**, **Analysis**, **Crafting** and **Watchlist** grids, copy to the clipboard:
  - **Copy as TSM group** — a TSM group import string. Paste it in TSM's *Import Group* dialog.
  - **Copy as TSM shopping search** — a TSM shopping search string with a max price per item. Paste it in TSM's
    Shopping search box; only auctions at or below each item's max price are shown.
- A status line says what was copied ("Copied 12 items as a TSM shopping search").

## Non-goals / anti-goals

- Never write into the WoW folder or TSM's SavedVariables (the app only ever reads the WoW folder; TSM would overwrite
  the file at logout anyway).
- No Auctionator format (not installed). No file export (the clipboard is the whole point).
- No TSM operations in the group (only items).

## Formats (verified in the installed TSM v4.15.12 source)

**Group import** (`LibTSMTypes/Source/ImportExport/GroupImport.lua`, `_DecodeGroupExportHelper`): comma-separated parts;
`group:<path>` sets the group the following items go into; items are `i:<id>`. Subgroups are separated by a backtick;
a comma inside a group name is written as two backticks. Example:

```
group:AnotherViewer`Analysis - Quick flips,i:2770,i:2772,i:3575
```

Group path: `AnotherViewer` + backtick + a name for what was exported (see below). Group names are kept to letters,
digits, spaces, `-`, `(`, `)`; anything else is replaced by a space (TSM rejects paths starting/ending with a backtick or
containing a double backtick, so a backtick in a name must never reach the string).

**Shopping search** (`LibTSMApp/Source/Shopping/Internal/FilterSearch.lua` splits on `;`;
`LibTSMService/Source/Item/ItemFilter.lua` parses each part): `i:<id>/<maxPrice>` per item, joined with `;`. A single
price is a max price (`Money.FromString`: `g`/`s`/`c` denominations, no icons). Example:

```
i:2770/1g50s;i:2772/80s;i:3575/2g5c
```

Price text: whole copper, floor of the computed value, zero units left out (`1g50s`, `80s`, `2g5c`, `7c`); at least
`1c`. An item without a max price is written as just `i:<id>`.

**Item keys:** a plain id `15510` → `i:15510`; a variant key `i:285282::i1` → its base item `i:285282` (TSM's import
pattern only accepts digits, `-` and `:` after the prefix, and the viewer's prices are per base item for these
anyway). Pets and anything `ItemKeys.TryGetItemId` rejects are skipped. Duplicates are removed (first one kept, order
of the grid kept). If nothing exportable is selected, nothing is copied and the status says so.

## Max price per source ("worth buying below")

| Grid | What is exported | Max price | Group name |
|---|---|---|---|
| Items | the selected item rows | none | `Items` |
| Analysis | the selected rows | flip break-even: market value × 0.95 (market value falls back to region value, as in the Analysis tab); none if neither exists | `Analysis - <view name>` |
| Crafting | the **materials** of the selected recipes (all materials, each once) | the unit price the profit was calculated with (`MaterialCost.UnitPrice`, i.e. min buyout or market value per *Materials at*); none if unpriced | `Crafting - <first recipe name>` (+ ` and N more` when several) |
| Watchlist | the selected watched items | the "below" price; none if not set | `Watchlist` |

"Selected rows" means the grid's highlighted rows; with none highlighted, the row that was right-clicked.

## Approaches considered

- **A. Clipboard from the grids' context menus — chosen.** Fast, nothing to install, keeps the WoW folder read-only.
- B. Write the group into TSM's SavedVariables — rejected: breaks the read-only rule; TSM overwrites the file at logout.
- C. Save to a file — rejected: no better than the clipboard; the user would copy from the file anyway.

## Shape of the code (builder's call within this)

- A pure, tested formatter in Core (e.g. `Core/Export/TsmExport.cs`): `GroupString(groupName, itemKeys)`,
  `ShoppingString(items with optional max copper)`, `MoneyText(copper)`, item-key mapping, de-duplication,
  group-name cleaning.
- View-model commands next to the existing `CopyItemNameCommand` etc., using `IShellActions.CopyText`.
- Context-menu entries in `MainWindow.xaml` for the four grids; the window reports the grids' selections as it already
  does for exports (`SetSelectedRows`); Crafting and Watchlist need the same.

## Left to the builder

Exact command names, menu wording beyond the two labels above, where the status message appears (the existing bottom
status line is fine).
