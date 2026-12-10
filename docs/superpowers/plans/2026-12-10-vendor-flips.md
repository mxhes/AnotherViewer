# Vendor Flips Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show items listed below their vendor sell price in the Analysis tab (columns, filter, built-in view) and alert on them.

**Architecture:** Two new fields on `ItemAnalysis` computed in `AnalysisEngine`; one new filter flag carried by `AnalysisView`/`AnalysisFilter`; a new single-row rule (`VendorRule`) stored and evaluated like the scan rule.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, System.Data.SQLite, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-vendor-flips-design.md`

## Global Constraints

- Vendor Profit = `VendorSellPrice − MinBuyout` per item, only when both are > 0 and the result is > 0; otherwise null. No auction-house cut.
- Built-in view `Vendor flips` = `new AnalysisView("Vendor flips", 0, 0, false, false, null, "VendorProfit", true, Array.Empty<string>(), OnlyVendorFlips: true)`, appended after `Dips`.
- `VendorRule.Default` = `new(false, 1000)`; UI shows the minimum in gold (0.1).
- Alert message: `{name}: min buyout {PriceFormatter.Format(minBuyout)} is {PriceFormatter.Format(profit)} below the vendor price ({PriceFormatter.Format(vendor)})`; alert `Value` = min buyout.
- Rule key `vendor|{scope}|{itemKey}` (`AlertEvaluator.RuleKey(AlertKind.Vendor, …)`); `AlertKind.Vendor` appended last.
- Saved user views without `OnlyVendorFlips` must load unchanged (JSON missing property → false).

## Review Focus

- Item without item data (no vendor price) or with min buyout 0: no Vendor Profit, never alerts, rule state kept (Task 1, Task 2).
- A user's saved view from before this change (JSON without `OnlyVendorFlips`): loads, `IsModified` false (Task 1).
- Vendor price equal to min buyout: not a flip (Task 1).
- Vendor rule switched off: its active keys are dropped so it can alert again when switched back on (Task 2).
- No item data loaded at all: Vendor flips view shows the "download the item data" status instead of an empty grid with no explanation (Task 3).

---

### Task 1: Analysis columns, filter and view

**Files:**
- Modify: `AnotherViewer.Core/Analysis/ItemAnalysis.cs` (`ItemAnalysis` + `AnalysisEngine.Analyze` + `AnalysisFilter`)
- Modify: `AnotherViewer.Core/ViewModels/AnalysisView.cs` (record field, `SameSetup`, `AnalysisColumns.All`, `AnalysisViews.BuiltIn`)
- Modify: `AnotherViewer.Core/ViewModels/AnalysisViewModel.cs` (`NumericSorts` entries `VendorPrice`, `VendorProfit`; property `OnlyVendorFlips` like `OnlyProfitable`; `ApplyView`/`CurrentSetup`/`ApplyFilter` carry it; status text when the selected view filters vendor flips and no analysed row has a `VendorPrice`)
- Test: `AnotherViewer.Tests/VendorFlipTests.cs`

**Interfaces:**
- Produces: `ItemAnalysis.VendorPrice` (`long?`), `ItemAnalysis.VendorProfit` (`long?`) as trailing optional record parameters; `AnalysisView.OnlyVendorFlips` (`bool`, trailing optional, default false); `AnalysisFilter.OnlyVendorFlips` (`bool`, default false); `AnalysisViewModel.OnlyVendorFlips` (`bool`); columns `new AnalysisColumn("VendorPrice", "Vendor Price")`, `new AnalysisColumn("VendorProfit", "Vendor Profit")` inserted after `FlipProfit`.

- [ ] **Step 1: Write the failing tests**
  - `Analyze_VendorProfit_IsVendorMinusBuyout` — vendor 500, buyout 300 → `VendorProfit == 200`, `VendorPrice == 500`.
  - `Analyze_NoVendorProfit_WhenEqualOrHigherOrMissing` — (500, 500) null; (500, 600) null; (null, 300) null; (500, 0) null.
  - `Filter_OnlyVendorFlips_KeepsRowsWithAVendorProfit`.
  - `BuiltInView_VendorFlips_ShowsThinMarketsAndSortsByVendorProfit` — via `AnalysisViewModel`: select the view, a thin-market flip is in `Rows`, first row has the highest Vendor Profit.
  - `OldSavedView_WithoutTheFlag_LoadsUnmodified` — deserialize a JSON view without `OnlyVendorFlips` through `SettingsAnalysisViewStore`; select it; `IsModified == false`.
  - `VendorFlipsView_WithoutItemData_SaysToDownloadIt` — `Status` contains `item data`.
- [ ] **Step 2: Run** `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~VendorFlipTests` — Expected: build errors.
- [ ] **Step 3: Implement** per the Interfaces block.
- [ ] **Step 4: Run** the same command — Expected: PASS; then the full suite — all pass (existing view tests may need the new built-in counted).
- [ ] **Step 5: Commit** — `git commit -m "feat: vendor price and vendor profit in the Analysis tab, Vendor flips view"`

---

### Task 2: Vendor alert rule

**Files:**
- Modify: `AnotherViewer.Core/Alerts/AlertModels.cs` (`AlertKind.Vendor`, `VendorRule`)
- Modify: `AnotherViewer.Core/HistoryStore.cs` (`vendor_rule` table, `GetVendorRule()`, `SaveVendorRule(VendorRule)`, mirroring `GetScanRule`/`SaveScanRule`)
- Modify: `AnotherViewer.Core/Alerts/AlertEvaluator.cs` (new optional parameter `VendorRule? vendor = null` after `priceStats`)
- Modify: `AnotherViewer.Core/Alerts/RuleRunner.cs` (read the rule, include it in the "nothing enabled" check, pass it)
- Test: `AnotherViewer.Tests/VendorAlertTests.cs`

**Interfaces:**
- Produces: `public sealed record VendorRule(bool Enabled, long MinProfitCopper) { public static VendorRule Default { get; } = new(false, 1000); }`; `HistoryStore.GetVendorRule()`, `HistoryStore.SaveVendorRule(VendorRule)`.

- [ ] **Step 1: Write the failing tests**
  - `VendorRule_FiresOnce_ThenRearmsAfterClearing` — profit 2000 ≥ 1000 alerts with the exact message; next snapshot same → no alert; profit 0 → key cleared; profit back → alerts again.
  - `VendorRule_BelowTheMinimum_DoesNotFire`.
  - `VendorRule_MissingVendorPriceOrNoAuctions_KeepsState`.
  - `VendorRule_Disabled_DropsItsKeys`.
  - `Store_SavesAndReadsTheVendorRule` (default when none saved).
- [ ] **Step 2: Run** `--filter FullyQualifiedName~VendorAlertTests` — build errors.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS; full suite passes.
- [ ] **Step 5: Commit** — `git commit -m "feat: alert on vendor flips"`

---

### Task 3: UI and README

**Files:**
- Modify: `AnotherViewer.App/MainWindow.xaml` (two Analysis grid columns with the existing price column style; `Only vendor flips` checkbox in the Analysis filter row; Watchlist: `Alert on vendor flips` checkbox + minimum profit (gold) box next to the scan rule)
- Modify: `AnotherViewer.Core/ViewModels/WatchlistViewModel.cs` (`VendorEnabled`, `VendorMinGold` properties saved through `SaveVendorRule`, like the scan rule)
- Modify: `README.md` (Analysis: the two columns and the view; Watchlist and alerts: the rule; the limit that only the cheapest listing is known to be below the vendor price)
- Test: extend `AnotherViewer.Tests/WatchlistViewModelTests.cs` with `VendorRule_IsLoadedAndSaved`.

- [ ] **Step 1: Write the failing Watchlist test**, run it (fails), implement the properties, run it (passes).
- [ ] **Step 2: XAML and README.**
- [ ] **Step 3: Build and full tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings), `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 4: Check in the app** — Analysis > View > Vendor flips lists items whose Vendor Profit is positive, highest first.
- [ ] **Step 5: Commit** — `git commit -m "feat: vendor flip columns, filter and alert in the UI"`
