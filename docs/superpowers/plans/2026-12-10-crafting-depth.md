# Crafting Depth Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Recipe costs that craft intermediates when cheaper, a "recipes I know" filter, and a saved shopping list for N crafts that subtracts what the user owns and copies into TSM.

**Architecture:** A pure `CraftPlanner` resolves each item's cheapest unit cost (buy vs recursive craft) and expands a list of crafts into crafts-first + buy lines. `CraftingEngine.Compute` takes the planner's unit costs. TSM's known recipes and inventory come from the ledger plan's reader, extended with the crafts table.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-crafting-depth-design.md`

**Prerequisites:** ledger plan Task 1 (`AnotherViewer.Core/Ledger/TsmSavedVariables.cs`) and export plan Task 1 (`AnotherViewer.Core/Export/TsmExport.cs`) are implemented.

## Global Constraints

- Unit cost of an item = min(buy, craft) when both known; tie → buy; only one known → that one; neither → unpriced.
- Buy = material's `MinBuyout` or `MarketValue` per `MaterialPriceBasis`, > 0 only.
- Craft = cheapest complete recipe for the item ÷ `ProductCount`, excluding `Recipe.HasCooldown` recipes and recipes whose product is already on the current resolution path (loop); when "only known" is on, only known spell ids.
- With "Craft intermediates when cheaper" off, results equal today's `CraftingEngine` output exactly (regression test).
- Owned = Σ Bags + Bank + Mail of characters whose faction and realm match the selected scope (`Normal-Horde`); not Auction.
- Crafts of an intermediate = `ceil(stillNeeded ÷ ProductCount)`; owned intermediates are used first.
- Material line text: `craft {PriceFormatter.Format(craft)} (buy {PriceFormatter.Format(buy)})` or `buy {…}` or `craft {…}` (no buy price).
- Settings: `bool CraftIntermediates = true`, `bool OnlyKnownRecipes = false`, `List<ShoppingEntry> ShoppingList` with `public sealed record ShoppingEntry(int SpellId, int Crafts)`.
- Shopping copy uses `TsmExport.ShoppingString` with each buy line's item id and its unit buy price as the max price.

## Review Focus

- A loop in the recipe data (A from B, B from A): no stack overflow, both bought (Task 1).
- An intermediate only craftable by a cooldown recipe: bought, never crafted (Task 1).
- "Only known" on, TSM file not found: grid empty with a status saying why, not silently every recipe hidden (Task 3).
- Shopping list with a recipe whose spell id vanished after a recipes re-download: entry dropped on load, no crash (Task 3).
- Owned more than needed: to-buy 0, cost 0, not negative (Task 2).

---

### Task 1: `CraftPlanner` — cheapest unit cost

**Files:**
- Create: `AnotherViewer.Core/Crafting/CraftPlanner.cs`
- Modify: `AnotherViewer.Core/Crafting/CraftingEngine.cs` (`MaterialCost` gains trailing `long? BuyPrice = null, long? CraftPrice = null, bool Crafted = false` and `string SourceText`; `Compute` gains trailing optional `CraftPlanner? planner = null` — when given, each material's `UnitPrice` = planner's unit cost)
- Test: `AnotherViewer.Tests/CraftPlannerTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record UnitCost(long? Buy, long? Craft, Recipe? Via) { public long? Best { get; } public bool Crafted { get; } }` — `Best`/`Crafted` per Global Constraints.
  - `public sealed class CraftPlanner` — `CraftPlanner(IReadOnlyList<Recipe> recipes, IReadOnlyDictionary<int, ItemRow> realmItemsById, MaterialPriceBasis basis, bool craftIntermediates, IReadOnlySet<int>? knownSpellIds)`; `UnitCost CostOf(int itemId)` (memoised).
- [ ] **Step 1: Write the failing tests** (hand-made recipes and rows):
  - `CostOf_PrefersCraftingWhenCheaper` — Bolt: buy 165, craft = 2 × Cloth 50 → `Best == 100`, `Crafted`.
  - `CostOf_BuysOnATie`, `CostOf_DividesByProductCount`, `CostOf_PicksTheCheapestRecipe`.
  - `CostOf_ResolvesTwoLevelsDeep`.
  - `CostOf_LoopIsBought_NoStackOverflow`.
  - `CostOf_NeverCraftsThroughACooldownRecipe`.
  - `CostOf_OnlyKnown_IgnoresUnknownRecipes`.
  - `CostOf_UnpricedAndUncraftable_IsNull`.
  - `Compute_WithoutPlanner_IsUnchanged` and `Compute_WithPlanner_UsesTheCheaperCost` (`CraftResult.Cost`, `Profit`, the material's `SourceText == "craft 1s 0c (buy 1s 65c)"` per `PriceFormatter.Format`).
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~CraftPlannerTests` — build error.
- [ ] **Step 3: Implement** depth-first with an on-path set for loops and a memo for finished items (an item resolved while a loop was cut stays correct because the cut only removes the looping recipe).
- [ ] **Step 4: Run** — PASS; full suite passes.
- [ ] **Step 5: Commit** — `git commit -m "feat: craft intermediates when cheaper"`

---

### Task 2: Known recipes, inventory and the shopping list (Core)

**Files:**
- Modify: `AnotherViewer.Core/Ledger/TsmSavedVariables.cs` (`TsmSavedData` gains trailing `IReadOnlyDictionary<string, IReadOnlyDictionary<int, IReadOnlySet<string>>> KnownRecipes` — key `"<faction> - <realm>"`, value spell id → player names — parsed from `f@<faction> - <realm>@internalData@crafts`)
- Create: `AnotherViewer.Core/Crafting/ShoppingList.cs`
- Modify: `AnotherViewer.Core/SettingsManager.cs` (settings from Global Constraints)
- Test: `AnotherViewer.Tests/ShoppingListTests.cs`, extend `AnotherViewer.Tests/TsmSavedVariablesTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record CraftStep(Recipe Recipe, int Crafts);`
  - `public sealed record BuyLine(int ItemId, string Name, int Needed, int Owned, int ToBuy, long? UnitPrice, long? LineCost);`
  - `public sealed record ShoppingPlan(IReadOnlyList<CraftStep> CraftFirst, IReadOnlyList<BuyLine> Buy, long? Total, bool Incomplete);`
  - `public static class ShoppingList` — `ShoppingPlan Build(IEnumerable<ShoppingEntry> entries, IReadOnlyList<Recipe> recipes, CraftPlanner planner, IReadOnlyDictionary<int, int> owned, Func<int, string> nameOf)`; `IReadOnlyDictionary<int, int> Owned(TsmSavedData? data, string scope)`; `IReadOnlySet<int> KnownSpellIds(TsmSavedData? data, string scope)`.
- [ ] **Step 1: Write the failing tests**:
  - `Parse_ReadsKnownRecipes` (fixture `f@Horde - Normal@internalData@crafts` with `["c:1249958"] = { … ["players"] = { ["Main"] = true, }, }`).
  - `Build_CraftsIntermediatesFirst_AndBuysTheRest` — 10 crafts needing 20 Bolts (crafted, 2 Cloth each) → `CraftFirst` 20 Bolt crafts, buy 40 Cloth.
  - `Build_UsesOwnedIntermediatesBeforeCrafting` — 5 Bolts owned → 15 Bolt crafts, 30 Cloth.
  - `Build_OwnedMoreThanNeeded_BuysZero` — `ToBuy == 0`, `LineCost == 0`.
  - `Build_RoundsCraftsUpForMultiProductRecipes`.
  - `Build_UnpricedMaterial_MarksIncomplete_TotalNull`.
  - `Owned_SumsBagsBankMail_OfTheScopeOnly` (an Alliance character and auction listings excluded).
- [ ] **Step 2–4:** fail, implement, pass (`--filter FullyQualifiedName~ShoppingListTests|FullyQualifiedName~TsmSavedVariablesTests`).
- [ ] **Step 5: Commit** — `git commit -m "feat: known recipes, owned items and the shopping list"`

---

### Task 3: Crafting tab UI, README

**Files:**
- Modify: `AnotherViewer.Core/ViewModels/CraftingViewModel.cs` (`CraftIntermediates`, `OnlyKnownRecipes` saved to settings; build a `CraftPlanner` in `UpdateAsync` and pass it to `Compute`; read TSM data via `TsmSavedVariables.FindFile`/`ReadFile` off the UI thread once per file write time; `ShoppingEntries`, `ShoppingPlan`, `AddToShoppingList(CraftResult, int crafts)`, `RemoveFromShoppingList(ShoppingEntry)`, `ClearShoppingList()`, `CopyShoppingSearch()` → `TsmExport.ShoppingString` + the existing clipboard service; drop unknown spell ids on load; status `Only recipes you know: TradeSkillMaster.lua not found.` when needed)
- Modify: `AnotherViewer.App/MainWindow.xaml` (+ `.xaml.cs`): two checkboxes in the Crafting filter row; material grid column "Source" bound to `SourceText`, expandable crafted materials; "Add to shopping list" button with a crafts box on the selected recipe; Shopping list panel with craft-first list, buy grid (Item, Needed, Owned, To buy, Unit, Cost), total, Copy and Clear buttons
- Modify: `README.md` (Crafting: intermediates, known recipes, shopping list)
- Test: extend `AnotherViewer.Tests/CraftingViewModelTests.cs`

- [ ] **Step 1: Write the failing tests**: `Toggles_AreSavedToSettings`, `OnlyKnown_WithoutTsmFile_SaysWhy`, `ShoppingList_IsSavedAndReloaded_DroppingUnknownSpells`, `CopyShoppingSearch_WritesTheTsmString`.
- [ ] **Step 2–3:** fail, implement, XAML, README.
- [ ] **Step 4: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 5: Check in the app** — a Tailoring recipe using Bolt of Silk Cloth shows `craft … (buy …)` when crafting is cheaper; add it ×10 to the list; the list shows Bolts to craft first and cloth to buy minus what's in your bags; Copy pastes into TSM's shopping search.
- [ ] **Step 6: Commit** — `git commit -m "feat: crafting depth UI and shopping list"`
