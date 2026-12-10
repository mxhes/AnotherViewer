# Export to TSM Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Right-clicking selected rows in the Items, Analysis, Crafting and Watchlist grids copies a TSM group import string or a TSM shopping search string (with a max price per item) to the clipboard.

**Architecture:** A pure formatter in Core (`TsmExport`) builds both strings from item keys and optional max prices. `MainViewModel` gets two commands that collect the selected rows of whichever grid was right-clicked, work out each item's max price per the spec's table, call the formatter and copy through `IShellActions.CopyText`. The window adds the menu entries and reports the Crafting and Watchlist selections the way it already does for Items and Analysis.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-tsm-export-design.md`

## Global Constraints

- The app only ever reads the WoW folder: nothing is written there; output goes to the clipboard only.
- Group string: `group:AnotherViewer` + backtick + `<name>` then `,i:<id>` per item. Group names keep only letters, digits, spaces, `-`, `(`, `)`; every other character becomes a space; runs of spaces collapse; trimmed; empty → `Export`.
- Shopping string: `i:<id>/<money>` per item joined with `;`; `i:<id>` alone when there is no max price.
- Money text: floor to whole copper; units `g`, `s`, `c`; zero units left out; at least `1c` (0 or less → `1c`). `15000` → `1g50s`, `8000` → `80s`, `20005` → `2g5c`, `7` → `7c`.
- Item keys: `15510` → `i:15510`; `i:285282::i1` → `i:285282`; keys `ItemKeys.TryGetItemId` rejects (pets `p:…`, junk) are skipped; duplicates removed, first occurrence and grid order kept.
- Max prices: Items none; Analysis `floor(market × 0.95)` with market = `MarketValue` if > 0 else `RegionMarketValue` if > 0 else none; Crafting each material's `MaterialCost.UnitPrice` (none if null); Watchlist `BelowGold × 10000` (none if null).
- Group names: Items `Items`; Analysis `Analysis - <selected view name>`; Crafting `Crafting - <first recipe name>` plus ` and N more` for N further recipes; Watchlist `Watchlist`.
- No global state (`NoGlobalStateTests`): pass instances.

## Review Focus

- A row whose item is a pet or has an unparseable key mixed into the selection: skipped, the rest still exported, the count in the status reflects only exported items (Task 1, Task 2).
- Selection containing nothing exportable (only pets, or an empty grid): nothing copied, status says "Nothing to export" (Task 2).
- Right-click on a row that is not part of the current multi-selection: only that row is exported, as in Explorer (Task 2).
- A view or recipe name containing a backtick or comma (`Ore, cheap`): never produces `` `` `` or a stray comma in the group path (Task 1).
- Two selected recipes sharing a material: the material appears once, with the first recipe's unit price (Task 2).

---

### Task 1: `TsmExport` formatter

**Files:**
- Create: `AnotherViewer.Core/Export/TsmExport.cs`
- Test: `AnotherViewer.Tests/TsmExportTests.cs`

**Interfaces:**
- Produces (namespace `AnotherViewer.Core.Export`):
  - `public sealed record TsmExportItem(string ItemKey, long? MaxPriceCopper);`
  - `public static class TsmExport`
    - `string? TsmItemString(string itemKey)` — `i:<id>` or null when not exportable.
    - `string MoneyText(long copper)`
    - `string CleanGroupName(string name)`
    - `string GroupString(string groupName, IEnumerable<string> itemKeys)`
    - `string ShoppingString(IEnumerable<TsmExportItem> items)`
    - `int CountExportable(IEnumerable<string> itemKeys)` — distinct exportable items (for the status line).

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("15510", "i:15510")]
[InlineData("i:285282::i1", "i:285282")]
[InlineData("p:1234:25:3", null)]
[InlineData("", null)]
public void TsmItemString_MapsKeys(string key, string? expected) => Assert.Equal(expected, TsmExport.TsmItemString(key));

[Theory]
[InlineData(15000, "1g50s")] [InlineData(8000, "80s")] [InlineData(20005, "2g5c")]
[InlineData(7, "7c")] [InlineData(0, "1c")] [InlineData(-5, "1c")] [InlineData(10000, "1g")]
public void MoneyText_Formats(long copper, string expected) => Assert.Equal(expected, TsmExport.MoneyText(copper));

[Fact]
public void GroupString_PutsItemsUnderAnotherViewer_WithoutDuplicates() =>
    Assert.Equal("group:AnotherViewer`Analysis - Quick flips,i:2770,i:2772",
        TsmExport.GroupString("Analysis - Quick flips", new[] { "2770", "2772", "2770", "p:1:1:1" }));

[Theory]
[InlineData("Ore, cheap`one", "Ore cheap one")]
[InlineData("  ``  ", "Export")]
[InlineData("Crafting - Bolt (x2)", "Crafting - Bolt (x2)")]
public void CleanGroupName_KeepsOnlySafeCharacters(string name, string expected) =>
    Assert.Equal(expected, TsmExport.CleanGroupName(name));

[Fact]
public void ShoppingString_WritesMaxPrices_AndBareItemsWithoutOne() =>
    Assert.Equal("i:2770/1g50s;i:2772",
        TsmExport.ShoppingString(new[] { new TsmExportItem("2770", 15000), new TsmExportItem("2772", null), new TsmExportItem("2770", 1) }));

[Fact]
public void CountExportable_CountsDistinctItems() =>
    Assert.Equal(2, TsmExport.CountExportable(new[] { "1", "i:1::i2", "2", "p:3:1:1" }));
```

Note the `"i:1::i2"` case: it maps to `i:1`, the same item as `"1"`, so it is a duplicate.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~TsmExportTests`
Expected: build error, `TsmExport` does not exist.

- [ ] **Step 3: Implement `TsmExport` in `AnotherViewer.Core/Export/TsmExport.cs`**

Use `ItemKeys.TryGetItemId(key, out id) && id > 0` for the mapping. De-duplicate on the mapped `i:<id>` string. `GroupString` = `"group:AnotherViewer`" + CleanGroupName(name)` followed by `,` + each item (a group with no items is just the group part). Put a `<summary>` on the class naming both TSM source files from the spec as the reference for the formats.

- [ ] **Step 4: Run the tests to verify they pass**

Run: `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~TsmExportTests`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add AnotherViewer.Core/Export/TsmExport.cs AnotherViewer.Tests/TsmExportTests.cs
git commit -m "feat: TSM group and shopping string formatter"
```

---

### Task 2: Export commands in the view models

**Files:**
- Modify: `AnotherViewer.Core/ViewModels/MainViewModel.cs` (commands next to `CopyItemNameCommand`)
- Modify: `AnotherViewer.Core/ViewModels/CraftingViewModel.cs` (selected rows)
- Modify: `AnotherViewer.Core/ViewModels/WatchlistViewModel.cs` (selected rows)
- Test: `AnotherViewer.Tests/TsmExportCommandTests.cs`

**Interfaces:**
- Consumes: `TsmExport`, `TsmExportItem` (Task 1); existing `IShellActions.CopyText(string)`, `MainViewModel.SetSelectedRows(IEnumerable<ItemRow>)`, `AnalysisViewModel.SetSelectedRows(IEnumerable<ItemAnalysis>)` / `SelectedRows`, `AnalysisViewModel.SelectedView.Name`, `CraftResult.Materials` / `RecipeName`, `WatchRowViewModel.ItemKey` / `BelowGold`.
- Produces:
  - `CraftingViewModel`: `IReadOnlyList<CraftResult> SelectedRows { get; }`, `void SetSelectedRows(IEnumerable<CraftResult> rows)`
  - `WatchlistViewModel`: `IReadOnlyList<WatchRowViewModel> SelectedRows { get; }`, `void SetSelectedRows(IEnumerable<WatchRowViewModel> rows)`
  - `MainViewModel`: `IRelayCommand<object> CopyTsmGroupCommand`, `IRelayCommand<object> CopyTsmShoppingCommand`. The parameter is the right-clicked row: an `ItemRow` (Items grid), `ItemAnalysis` (Analysis), `CraftResult` (Crafting) or `WatchRowViewModel` (Watchlist); its type picks the grid. `CanExecute` is true for those four types.

Rows exported = that grid's `SelectedRows` if they contain the clicked row (reference equality), otherwise just the clicked row. After copying, `BottomStatusText` = `Copied N items as a TSM group` / `Copied N items as a TSM shopping search` (N from `CountExportable`); when N is 0 nothing is copied and `BottomStatusText` = `Nothing to export: the selected rows have no items TSM can import.`

- [ ] **Step 1: Write the failing tests**

Build the view model as `MainViewModelTests` does (`FakeLoader`, `FakeDialogs`, null store) and pass a recording `IShellActions` fake (records `CopyText` calls). Tests:

```csharp
[Fact] // Analysis: break-even max price from market value, region fallback, none without either
public void Shopping_FromAnalysis_UsesMarketValueTimes095()
// rows: A market 10000 → "i:A/95s"; B market null, region 20000 → "i:B/1g90s"; C neither → "i:C"
// copied == "i:1/95s;i:2/1g90s;i:3" (keys "1","2","3"), status "Copied 3 items as a TSM shopping search"

[Fact] // Crafting: materials of both selected recipes, each once, first unit price wins; group name lists the rest
public void Group_FromCrafting_ExportsMaterialsOnce()
// recipes "Copper Bar" (mat 2770 @ 100) and "Bronze Bar" (mats 2770 @ 999, 3576 @ 50)
// group copied == "group:AnotherViewer`Crafting - Copper Bar and 1 more,i:2770,i:3576"
// shopping copied == "i:2770/1s;i:3576/50c"

[Fact] public void Shopping_FromWatchlist_UsesTheBelowPrice()        // BelowGold 1.5 → "i:<id>/1g50s"; null → "i:<id>"
[Fact] public void RightClickOutsideTheSelection_ExportsOnlyThatRow()
[Fact] public void OnlyPets_CopiesNothing_AndSaysSo()                // CopyText not called; status starts "Nothing to export"
[Fact] public void Group_FromItems_UsesTheItemsGroupName()           // "group:AnotherViewer`Items,i:…"
```

Create `ItemAnalysis` rows with `AnalysisEngine.Analyze(row, null)`; `CraftResult`/`MaterialCost`/`Recipe` with their constructors (see `CraftingEngineTests` for a helper); `WatchRowViewModel` via `WatchlistViewModel.Reload` as `WatchlistViewModelTests` does.

- [ ] **Step 2: Run the tests to verify they fail**

Run: `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~TsmExportCommandTests`
Expected: build errors (missing members).

- [ ] **Step 3: Add `SelectedRows`/`SetSelectedRows` to `CraftingViewModel` and `WatchlistViewModel`**, same shape as `AnalysisViewModel`'s.

- [ ] **Step 4: Add the two commands to `MainViewModel`**

One private method `CopyTsm(object? clicked, bool shopping)` that switches on the parameter type, builds `(string groupName, List<TsmExportItem> items)` per the Global Constraints table, then calls `TsmExport.GroupString` (item keys only) or `TsmExport.ShoppingString`, and `_shell.CopyText`.

- [ ] **Step 5: Run the tests to verify they pass**

Run: `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~TsmExportCommandTests`
Expected: all pass.

- [ ] **Step 6: Commit**

```bash
git add AnotherViewer.Core/ViewModels AnotherViewer.Tests/TsmExportCommandTests.cs
git commit -m "feat: copy selected rows as a TSM group or shopping search"
```

---

### Task 3: Menu entries, selection reporting, README

**Files:**
- Modify: `AnotherViewer.App/MainWindow.xaml` (row context menus of `ItemsDataGrid`, `AnalysisGrid`, `CraftingGrid`, `WatchlistGrid`)
- Modify: `AnotherViewer.App/MainWindow.xaml.cs` (`SelectionChanged` handlers for `CraftingGrid` and `WatchlistGrid`)
- Modify: `README.md` (new section "Export to TSM")

**Interfaces:**
- Consumes: `CopyTsmGroupCommand`, `CopyTsmShoppingCommand`, `CraftingViewModel.SetSelectedRows`, `WatchlistViewModel.SetSelectedRows` (Task 2).

- [ ] **Step 1: Add the menu entries**

In the existing Items and Analysis row context menus add a separator and `Copy as TSM group` / `Copy as TSM shopping search`, bound like the existing entries (`PlacementTarget.Tag.<Command>`, `CommandParameter="{Binding}"` — for Analysis also `{Binding}`, the `ItemAnalysis` row, not `{Binding Item}`). `CraftingGrid` and `WatchlistGrid` get a row context menu with the same two entries, built the same way (row style setter, `Tag` = the main view model as the other grids do). Set `SelectionMode="Extended"` on `CraftingGrid` and `WatchlistGrid` if not already. Crafting's existing single-selection binding (`SelectedRecipe`) must keep working.

- [ ] **Step 2: Report the Crafting and Watchlist selections**

`CraftingGrid_SelectionChanged` → `_vm.Crafting.SetSelectedRows(CraftingGrid.SelectedItems.OfType<CraftResult>())`; `WatchlistGrid_SelectionChanged` → `_vm.Watchlist.SetSelectedRows(WatchlistGrid.SelectedItems.OfType<WatchRowViewModel>())`.

- [ ] **Step 3: README**

Section "Export to TSM": the two menu entries, which grids, what the max price is per grid (the spec's table in one sentence each), where to paste each in game (TSM *Groups > Import*; TSM *Shopping* search box), and that nothing is written to the WoW folder.

- [ ] **Step 4: Build and run all tests**

Run: `dotnet build AnotherViewer.sln --nologo -v q` then `dotnet test AnotherViewer.Tests --nologo -v q`
Expected: `Build succeeded`, 0 warnings; all tests pass.

- [ ] **Step 5: Check it in the app**

Start the viewer (`dotnet run --project AnotherViewer.App`), select a few Analysis rows, right-click > Copy as TSM shopping search, and paste into a text editor: the string matches the formats above (`i:<id>/<money>` joined by `;`).

- [ ] **Step 6: Commit**

```bash
git add AnotherViewer.App README.md
git commit -m "feat: TSM export entries in the grid context menus"
```
