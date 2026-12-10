# Disenchant Value Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show each armour/weapon item's expected disenchant value and profit in the Analysis tab, using TSM's own disenchant tables read from the user's install.

**Architecture:** A read-only reader parses `Disenchant.lua` (`DATA.Forever`) and `NonDisenchantable.lua` into a `DisenchantTable`. Item level is added to `ItemMeta` via the item-data download. A pure calculator values an item against the realm's current prices; `AnalysisEngine` gets the result per row.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-disenchant-value-design.md`

**Prerequisite:** `docs/superpowers/plans/2026-12-10-vendor-flips.md` is implemented (this plan mirrors its `OnlyVendorFlips` filter and adds columns after `VendorProfit`).

## Global Constraints

- Never copy TSM's Lua data into the repo, tests or output. Test fixtures are hand-written, small, with made-up numbers.
- Read-only on the WoW folder.
- Table section: `DATA.Forever` only. Class map: `Disenchant.ITEM_CLASSES.ARMOR` → 4, `WEAPON` → 2, others ignored.
- Value = Σ material price × `amountOfMats` of the matching entry (class, quality, `minItemLevel ≤ ilvl ≤ maxItemLevel`). Material price = realm `MarketValue` > 0, else `MinBuyout` > 0, else unpriced → whole value null.
- DE Profit = `floor(DeValue × 0.95) − MinBuyout`, only when > 0 and `MinBuyout > 0`, else null.
- `item_meta.csv` header becomes `id,quality,class,subclass,sellprice,itemlevel`; a 5-column file still loads with item level 0 (= unknown).
- Built-in view: `new AnalysisView("Disenchant flips", 0, 0, false, false, null, "DeProfit", true, Array.Empty<string>(), OnlyDisenchantFlips: true)` appended after `Vendor flips`.

## Review Focus

- TSM not installed / files moved: no columns values, view status says where it looked, nothing throws (Task 1, Task 3).
- Old `item_meta.csv` without item level: values blank, status says to re-download the item data (Task 2, Task 3).
- An item at an item-level boundary (exactly `minItemLevel` or `maxItemLevel`) matches; one outside every range is blank (Task 2).
- One material in the matching entry unpriced: the whole value is blank, not a partial sum (Task 2).
- An item in the non-disenchantable list with class 4 and quality 2: blank (Task 2).

---

### Task 1: Read TSM's disenchant tables

**Files:**
- Create: `AnotherViewer.Core/Disenchant/DisenchantTable.cs`
- Test: `AnotherViewer.Tests/DisenchantTableTests.cs`

**Interfaces:**
- Produces (namespace `AnotherViewer.Core.Disenchant`):
  - `public sealed record DisenchantSource(int MaterialId, int ClassId, int Quality, int MinItemLevel, int MaxItemLevel, double AmountOfMats);`
  - `public sealed class DisenchantTable` — `IReadOnlyList<DisenchantSource> Sources`, `IReadOnlySet<int> NonDisenchantable`, `bool IsEmpty`;
    `static DisenchantTable Parse(string disenchantLua, string? nonDisenchantableLua)`;
    `static DisenchantTable? Load(string? appDataPath, out string lookedIn)` — `<flavour>\Interface\AddOns\TradeSkillMaster\LibTSMData\Destroy\Disenchant.lua` and `…\Item\NonDisenchantable.lua`; null when the first is missing; `lookedIn` = the folder.
- [ ] **Step 1: Write the failing tests** with a made-up fixture containing `DATA.Vanilla`, `DATA.Forever` (two materials, three entries incl. a `PROFESSION` one) and `DATA.BCC`:
  - `Parse_ReadsOnlyTheForeverSection` (count = 2 ARMOR/WEAPON entries from Forever; Vanilla/BCC values absent).
  - `Parse_MapsArmorTo4AndWeaponTo2_IgnoresProfession`.
  - `Parse_ReadsNonDisenchantableIds`.
  - `Load_MissingInstall_ReturnsNullAndSaysWhere`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~DisenchantTableTests` — build error.
- [ ] **Step 3: Implement**: locate `DATA.Forever = {`, brace-match its body (honour strings/comments), regex each `["i:(\d+)"]` block and each `{class = Disenchant.ITEM_CLASSES.(\w+), quality = (\d+), minItemLevel = (\d+), maxItemLevel = (\d+), … amountOfMats = ([\d.]+)` entry (invariant culture). Non-disenchantable: every `["i:(\d+)"]` key.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** — `git commit -m "feat: read TSM's disenchant tables from the install"`

---

### Task 2: Item level and the calculator

**Files:**
- Modify: `AnotherViewer.Core/Models/ItemMeta.cs` (add trailing `int ItemLevel = 0`)
- Modify: `AnotherViewer.Core/ItemNamesDownloader.cs` (`ItemLevel` column from ItemSparse → sixth meta column; header per Global Constraints)
- Modify: `AnotherViewer.Core/CsvItemMetaProvider.cs` (read the optional sixth column)
- Create: `AnotherViewer.Core/Disenchant/DisenchantCalculator.cs`
- Test: `AnotherViewer.Tests/DisenchantCalculatorTests.cs`, extend `AnotherViewer.Tests/ItemNamesDownloaderTests.cs` and the `CsvItemMetaProvider` tests

**Interfaces:**
- Produces:
  - `public sealed record DisenchantResult(long Value, IReadOnlyList<(int MaterialId, double Amount, long Price)> Materials);`
  - `public static class DisenchantCalculator` — `DisenchantResult? Value(ItemRow item, DisenchantTable table, IReadOnlyDictionary<int, ItemRow> realmItemsById)`; `long? Profit(DisenchantResult? result, long minBuyout)`.
- [ ] **Step 1: Write the failing tests**:
  - `Value_SumsAmountTimesPrice_ForTheMatchingEntry` (exact value, rounded to the nearest copper).
  - `Value_UsesMarketThenMinBuyout`.
  - `Value_MatchesAtBothItemLevelBounds`, `Value_OutsideEveryRange_IsNull`.
  - `Value_AnyMaterialUnpriced_IsNull`.
  - `Value_NonDisenchantable_IsNull`, `Value_WrongClassOrNoItemLevel_IsNull`.
  - `Profit_AppliesTheCutAndIsNullWhenNotPositive` — value 10000, buyout 9000 → 500; buyout 9500 → null; buyout 0 → null.
  - `Meta_ReadsItemLevel_AndOldFilesStillLoad`; downloader test: the ItemSparse fixture with an `ItemLevel` column writes it as the sixth column.
- [ ] **Step 2: Run** — build errors / failures.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the new tests and the full suite — all pass.
- [ ] **Step 5: Commit** — `git commit -m "feat: item level in item data, disenchant value calculator"`

---

### Task 3: Analysis columns, view, details, README

**Files:**
- Modify: `AnotherViewer.Core/Analysis/ItemAnalysis.cs` (`ItemAnalysis.DeValue`, `DeProfit` trailing `long?`; `AnalysisFilter.OnlyDisenchantFlips`)
- Modify: `AnotherViewer.Core/ViewModels/AnalysisView.cs` (`OnlyDisenchantFlips` trailing optional bool, `SameSetup`, columns `new AnalysisColumn("DeValue", "DE Value")`, `new AnalysisColumn("DeProfit", "DE Profit")` after `VendorProfit`, built-in view)
- Modify: `AnotherViewer.Core/ViewModels/AnalysisViewModel.cs` (load the table once per AppData path via `DisenchantTable.Load`; compute per row in the background analysis; `NumericSorts`; `OnlyDisenchantFlips` property; status text: `TSM's disenchant data not found in <folder>.` or `No item levels known: download the item data again in Settings.`)
- Modify: the item details view model and `MainWindow.xaml` Overview (one `Disenchant:` line, hidden when null), Analysis grid columns and the filter checkbox
- Modify: `README.md` (Analysis: the columns, the view, that the data is read from the TSM install, re-download note)
- Test: `AnotherViewer.Tests/DisenchantAnalysisTests.cs`

- [ ] **Step 1: Write the failing tests**: `Analysis_FillsDeValueAndProfit`, `DisenchantFlipsView_ShowsOnlyRowsWithProfit_SortedDescending`, `DisenchantFlipsView_WithoutTsm_SaysWhereItLooked`, `DisenchantFlipsView_WithoutItemLevels_SaysToRedownload`, `OldSavedView_WithoutTheFlag_LoadsUnmodified`.
- [ ] **Step 2: Run** `--filter FullyQualifiedName~DisenchantAnalysisTests` — fail.
- [ ] **Step 3: Implement**, XAML and README.
- [ ] **Step 4: Build and all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 5: Check in the app** — re-download item data in Settings, Analysis > View > Disenchant flips lists green/blue gear with a DE Profit; an item's details show the disenchant line.
- [ ] **Step 6: Commit** — `git commit -m "feat: disenchant value and Disenchant flips view"`
