# Analysis upgrades, item metadata and alerts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add profit/day and trust flags to the Analysis tab, item metadata (quality, class, vendor price) from wago.tools, and a collector-evaluated watchlist with stored alerts, viewer UI and optional Windows toasts.

**Architecture:** Pure logic lives in `TsmViewer.Core` (`AnalysisEngine`, `AlertEvaluator`, `CsvItemMetaProvider`, `ToastPlanner`) and is unit-tested. `HistoryStore` gets watchlist/alert tables in the same `history.db`. `SnapshotCollector` evaluates rules after each stored snapshot and hands new alerts to an `IAlertNotifier`. The viewer reads alerts and edits rules through new view models in `TsmViewer.Core/ViewModels`, with thin WPF bindings in `TsmViewer.App`.

**Tech Stack:** net11.0 / net11.0-windows, WPF, System.Data.SQLite, CommunityToolkit.Mvvm, xUnit, a Windows toast package for the collector (chosen in Task 9).

**Spec:** `docs/superpowers/specs/2026-12-09-analysis-metadata-alerts-design.md`

**Setup (before Task 1):** create a branch `feature/analysis-metadata-alerts` from `main`. Run tests with `dotnet test TsmViewer.Tests` (baseline: 135 pass). Commit steps below run only when the user has OK'd committing.

## Global Constraints

- Do not build cross-realm comparison, predictions, crafting margins, weekday patterns, icons, email/phone notifications, or any UI item on `BACKLOG.md`.
- No new network access beyond the existing user-triggered wago.tools download (size cap, atomic write, only on user action, build version in the URL).
- Read-only on the WoW folder; `net11.0`; existing stack only plus the toast package.
- Viewer and collector may run together; all DB writes are short transactions (WAL and 30 s timeout already configured).
- Existing 135 tests keep passing; each part ships with xUnit tests in the existing style.
- Indicators are descriptive, never predictions; Profit/day is labelled an indicator and an upper bound (region volume).
- Thresholds (named constants in `AnalysisEngine`): ThinMarket = `NumAuctions` < 3 or `SoldPerDay` < 1; Spike = `ZScore` >= 2; Dip = `ZScore` <= -2; InflatedValue = stats with >= `PriceStats.MinSamples` points and `MarketValue` > 1.5 × median of the 7-day `minBuyout` series.
- Toasts: `Settings.ToastsEnabled` default `true`; at most 5 individual toasts per snapshot plus one summary toast for the rest; toast failure is logged and never stops collection.
- Alert retention: read alerts deleted after 30 days, unread after 180 days (during `Thin`).
- Alerts fire on false→true; state stays true until the condition clears; the scan rule skips `ThinMarket` items; the scan rule defaults to disabled.

## Review Focus

1. **Zero or missing price.** `minBuyout` of 0/null means "no auctions". It must never trigger a `Below` alert or a scan match. (Task 7)
2. **Item missing from a snapshot.** An item absent from the new snapshot must not re-arm its rule (no repeated alert when it returns). (Task 7)
3. **Variant item keys** (`i:123::i1`). Metadata lookup maps to the base item; watch rules match the exact row key. (Tasks 3, 7)
4. **Partial or odd metadata CSV.** A missing column or short rows must degrade (skip that field), never throw. (Tasks 3, 4)
5. **`ClearAll` and thinning vs. rules.** Clearing history must keep the watchlist, scan rule and alerts; thinning must not touch rules. (Task 6)

---

### Task 1: Profit/day, median and trust flags in the analysis engine

**Files:**
- Modify: `TsmViewer.Core/Analysis/PriceStats.cs`, `TsmViewer.Core/Analysis/ItemAnalysis.cs`
- Test: `TsmViewer.Tests/AnalysisTests.cs` (extend)

**Interfaces:**
- Produces: `PriceStats.Median` (`double`, median of the series values); `[Flags] enum AnalysisFlags { None=0, ThinMarket=1, Spike=2, Dip=4, InflatedValue=8, RegionFallback=16 }`; `ItemAnalysis` gains `double? ProfitPerDay`, `AnalysisFlags Flags`, `string FlagsText` (comma-separated display names, empty when none), `bool IsHidden` (true if `Flags` has `ThinMarket|Spike|InflatedValue`); `AnalysisFilter` gains `bool HideFlagged = false`.
- Existing `AnalysisEngine.Analyze(ItemRow, PriceStats?)` keeps its signature.

- [ ] **Step 1: Write failing tests** in `AnalysisTests.cs`:
  - `Median_OddAndEvenCounts`: series 1,3,2 → 2; series 1,2,3,4 → 2.5.
  - `ProfitPerDay_IsFlipProfitTimesSoldPerDay`: item minBuyout 800000, marketValue 1000000, regionSoldPerDay 5000 (=5/day) → FlipProfit 150000, ProfitPerDay 750000; null when `regionSoldPerDay` missing.
  - `ThinMarket_FlaggedForFewAuctionsOrLowSales`: numAuctions 2 → flagged; numAuctions 10 and soldPerDay 0.5 → flagged; numAuctions 10 and soldPerDay 5 → not.
  - `RegionFallback_UsesRegionValueWhenMarketMissing`: no marketValue, regionMarketValue 1000000, minBuyout 800000 → `DealPercent` 20, flag `RegionFallback`; with marketValue present → no flag.
  - `SpikeAndDip_FromZScore`: stats with z=2.5 → `Spike`; z=-2.5 → `Dip`; z=1.9 → none.
  - `InflatedValue_WhenMarketAboveOnePointFiveTimesMedian`: stats with 8 points, median 1000, marketValue 1600 → flagged; 1400 → not; 5 points → not (below `MinSamples`).
  - `IsHidden_IgnoresDipAndRegionFallback`; `HideFlagged_FilterRemovesHiddenRows`.
- [ ] **Step 2: Run** `dotnet test TsmViewer.Tests --filter "FullyQualifiedName~Analysis|FullyQualifiedName~PriceStats"` → FAIL (compile errors).
- [ ] **Step 3: Implement** in `PriceStats.cs` (`Median` computed in `Compute`, positional record extended at the end) and in `ItemAnalysis.cs`: `AnalysisFlags`, new record members, `AnalysisEngine` constants (`ThinMinAuctions = 3`, `ThinMinSoldPerDay = 1.0`, `SpikeZ = 2.0`, `InflatedFactor = 1.5`), flag computation in `Analyze(item, stats)`, region fallback when `MarketValue` is missing and `RegionMarketValue` is present (Deal/Flip use the region value), `HideFlagged` in `AnalysisFilter.Apply`. Update any positional constructions of `PriceStats`/`ItemAnalysis` in existing tests.
- [ ] **Step 4: Run** the full suite `dotnet test TsmViewer.Tests` → PASS.
- [ ] **Step 5: Commit** `feat(analysis): profit/day, median and trust flags`.

---

### Task 2: Analysis tab columns, flags text and "Hide flagged"

**Files:**
- Modify: `TsmViewer.Core/ViewModels/AnalysisViewModel.cs`, `TsmViewer.App/MainWindow.xaml` (Analysis tab, lines ~124-200)
- Test: `TsmViewer.Tests/AnalysisTests.cs` (AnalysisViewModel tests, extend)

**Interfaces:**
- Consumes: Task 1 (`ProfitPerDay`, `FlagsText`, `AnalysisFilter.HideFlagged`).
- Produces: `AnalysisViewModel.HideFlagged` (bool, default `true`, re-filters on change); sort key `"ProfitPerDay"`.

- [ ] **Step 1: Write failing tests:** `HideFlagged_DefaultTrue_HidesThinMarketRows`, `HideFlagged_False_ShowsThem`, `SortBy_ProfitPerDay_DescendingFirst_NullsLast`.
- [ ] **Step 2: Run** `--filter AnalysisViewModel` → FAIL.
- [ ] **Step 3: Implement** the property, pass `HideFlagged` into the `AnalysisFilter`, add `["ProfitPerDay"]` to `NumericSorts`. In XAML add a "Hide flagged" `CheckBox` bound to `Analysis.HideFlagged` next to "Only profitable", a "Profit/day" column (price format via `PriceConverter`, `SortMemberPath="ProfitPerDay"`, tooltip "Flip profit × region sales per day; an upper bound") and a "Flags" text column bound to `FlagsText`.
- [ ] **Step 4: Run** full suite → PASS; start the app (`dotnet run --project TsmViewer.App`), open Analysis, confirm columns, sorting and the checkbox work.
- [ ] **Step 5: Commit** `feat(analysis): profit/day and flags columns, hide-flagged filter`.

---

### Task 3: Item metadata model, CSV provider and wiring

**Files:**
- Create: `TsmViewer.Core/Models/ItemMeta.cs`, `TsmViewer.Core/IItemMetaProvider.cs`, `TsmViewer.Core/CsvItemMetaProvider.cs`, `TsmViewer.Core/ItemClasses.cs`
- Modify: `TsmViewer.Core/Models/ItemRow.cs`, `TsmViewer.Core/ItemTableBuilder.cs`, `TsmViewer.Core/ItemDataLoader.cs`, `TsmViewer.Core/SettingsManager.cs`
- Test: `TsmViewer.Tests/ItemMetaTests.cs` (create)

**Interfaces:**
- Produces:
  - `public sealed record ItemMeta(int Quality, int ClassId, int SubclassId, long SellPrice);`
  - `public interface IItemMetaProvider { bool TryGetMeta(string itemKey, out ItemMeta meta); }`
  - `CsvItemMetaProvider(string? csvPath)` with `int Count`; header `id,quality,class,subclass,sellprice`; variant keys map to the base item via `ItemKeys.TryGetItemId`; a missing/unreadable file or short rows give an empty/partial provider, never an exception; non-numeric cells in a row skip that row.
  - `ItemRow.Meta` (`ItemMeta?`, settable), `ItemRow.Quality` (`int?`), `ItemRow.ClassId` (`int?`), `ItemRow.VendorSellPrice` (`long?`).
  - `ItemTableBuilder.SetItemMetaProvider(IItemMetaProvider?)`; `BuildScope` fills `Meta`.
  - `static class ItemClasses { IReadOnlyList<(int Id, string Name)> All; string NameOf(int id); }` with the standard WoW item classes (0 Consumable, 1 Container, 2 Weapon, 3 Gem, 4 Armor, 5 Reagent, 6 Projectile, 7 Trade Goods, 8 Item Enhancement, 9 Recipe, 10 Money, 11 Quiver, 12 Quest, 13 Key, 14 Permanent, 15 Miscellaneous, 16 Glyph, 17 Battle Pet, 18 WoW Token, 19 Profession); unknown id → `"Class {id}"`.
  - `Settings.ItemMetaCsvPath` (string, default empty).

- [ ] **Step 1: Write failing tests** in `ItemMetaTests.cs`: `Provider_ReadsRows` (assert all four fields for item 100); `Provider_MapsVariantKeyToBaseItem` (`i:100::i1`); `Provider_MissingFile_IsEmpty`; `Provider_ShortAndGarbageRows_AreSkipped` (a row `5,abc,1,1,0` and a row `6,3` skipped, valid row kept); `ItemTableBuilder_FillsMetaOnRows`; `ItemClasses_NameOfKnownAndUnknown`.
- [ ] **Step 2: Run** `--filter ItemMeta` → FAIL.
- [ ] **Step 3: Implement** the types above, using `CsvRecordReader`. In `ItemDataLoader.LoadAsync`, call `SetItemMetaProvider` with a `CsvItemMetaProvider` for `Settings.ItemMetaCsvPath` (or `null` when unset) before building the table.
- [ ] **Step 4: Run** full suite → PASS.
- [ ] **Step 5: Commit** `feat(meta): item metadata model, CSV provider and row wiring`.

---

### Task 4: Download metadata from wago.tools

**Files:**
- Modify: `TsmViewer.Core/ItemNamesDownloader.cs`, `TsmViewer.App/SettingsDialog.xaml.cs`, `TsmViewer.App/SettingsDialog.xaml` (button tooltip/status text)
- Test: `TsmViewer.Tests/ItemNamesDownloaderTests.cs` (extend)

**Interfaces:**
- Consumes: Task 3 (`Settings.ItemMetaCsvPath`, CSV layout).
- Produces:
  - `ItemNamesDownloader.ItemEndpoint` = `https://wago.tools/db2/Item/csv`; `BuildUri(string? buildVersion, Uri endpoint)` overload (same build-pattern check).
  - `static Dictionary<int,(int Class,int Subclass)> ReadClassTable(TextReader item)`: columns `ID`, `ClassID`, `SubclassID`; throws `InvalidDataException` if `ID`/`ClassID` is missing.
  - `static int ConvertToMetaCsv(TextReader itemSparse, IReadOnlyDictionary<int,(int Class,int Subclass)> classes, TextWriter destination)`: writes `id,quality,class,subclass,sellprice`; quality from `OverallQualityID`, sell price from `SellPrice`; items missing from `classes` get class/subclass `-1`; returns rows written; a missing `OverallQualityID`/`SellPrice` column writes `0` for it (no throw); missing `ID` throws.
  - `static string DefaultMetaDestination` (`%APPDATA%\TsmViewer\item_meta.csv`); `NamesDownloadResult` gets a trailing optional `int MetaCount = 0`.
  - `DownloadAsync` additionally downloads the `Item` table (same size cap, atomic temp-file write) and writes `item_meta.csv` next to the names file; a failure of the metadata part leaves names saved and reports `MetaCount = 0` (it must not fail the names download).

- [ ] **Step 1: Write failing tests** (string readers/writers, fake `HttpMessageHandler` as in the existing tests): `ReadClassTable_ParsesRows`; `ReadClassTable_MissingClassColumn_Throws`; `ConvertToMetaCsv_WritesQualityClassSubclassSellPrice` (assert exact output text for 2 items, one with `-1` class); `ConvertToMetaCsv_MissingSellPriceColumn_WritesZero`; `Download_WritesBothFiles`; `Download_MetaFailure_StillSavesNames` (Item request returns 500).
- [ ] **Step 2: Run** `--filter ItemNamesDownloader` → FAIL.
- [ ] **Step 3: Implement** per the interfaces. Order: fetch `Item` table first into the dictionary, then stream `ItemSparse` once into both the names writer (existing `ConvertToCompactCsv` logic) and the meta writer.
- [ ] **Step 4: Dialog:** after a successful download set `Settings.ItemMetaCsvPath` when `MetaCount > 0`, and show "Saved N names and M item records" (names-only text when `MetaCount == 0`, noting metadata was unavailable). Update the confirmation prompt text to mention both tables.
- [ ] **Step 5: Run** full suite → PASS; manual: click Download in Settings against the real site once, confirm `item_meta.csv` exists and has a sane first row.
- [ ] **Step 6: Commit** `feat(meta): download item class/quality/sell price from wago.tools`.

---

### Task 5: Metadata in the UI (quality colour, class filter, vendor price)

**Files:**
- Create: `TsmViewer.App/Converters/QualityBrushConverter.cs`
- Modify: `TsmViewer.Core/ViewModels/MainViewModel.cs`, `TsmViewer.Core/ViewModels/AnalysisViewModel.cs`, `TsmViewer.Core/Analysis/ItemAnalysis.cs` (`AnalysisFilter.ClassId`), `TsmViewer.Core/ViewModels/ItemDetailViewModel.cs`, `TsmViewer.App/MainWindow.xaml`, `TsmViewer.App/App.xaml` (converter resource)
- Test: `TsmViewer.Tests/ViewModelTests.cs`, `TsmViewer.Tests/AnalysisTests.cs` (extend)

**Interfaces:**
- Consumes: Task 3 (`ItemRow.ClassId`, `Quality`, `VendorSellPrice`, `ItemClasses`), Task 1 (`AnalysisFilter`).
- Produces: `MainViewModel.HasMeta` (bool, true when any loaded row has `Meta`), `MainViewModel.ClassChoices` (`IReadOnlyList<ClassChoice>` where `record ClassChoice(int? Id, string Name)`, first entry `(null,"All classes")`, then only classes present in the data), `MainViewModel.SelectedClass` (`ClassChoice?`, re-filters); same three members on `AnalysisViewModel` (`HasMeta`, `ClassChoices`, `SelectedClass`) feeding `AnalysisFilter.ClassId` (`int? ClassId = null`); `ItemAnalysis.ClassId`, `ItemAnalysis.Quality`; detail overview line "Vendor price".

- [ ] **Step 1: Write failing tests:** `SelectedClass_FiltersItemTable`, `ClassChoices_OnlyContainsPresentClasses_AndAll`, `NoMeta_HasMetaFalse_NoFilterEffect`, `AnalysisFilter_ClassId_FiltersRows`, `SelectedClass_SurvivesReload` (same class id still selected after `LoadAsync`; reset to "All" if the class vanished).
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implement** view model members. `QualityBrushConverter` maps quality 0-8 to the standard colours (0 grey `#9d9d9d`, 1 white, 2 green `#1eff00`, 3 blue `#0070dd`, 4 purple `#a335ee`, 5 orange `#ff8000`, 6 artifact `#e6cc80`, 7 heirloom `#00ccff`, 8 `#00ccff`), `null` → default foreground. XAML: name columns in both grids use a `DataGridTemplateColumn` (or cell style) with `Foreground` bound through the converter; a class `ComboBox` (visible only when `HasMeta`) on the item-table search bar and the Analysis filter bar; show vendor price (gold format via `PriceFormatter`) in the details Overview when present.
- [ ] **Step 4: Run** full suite → PASS; manual check in the app with a seeded `item_meta.csv` (class filter narrows both tabs, names coloured).
- [ ] **Step 5: Commit** `feat(meta): quality colours, class filter and vendor price in the UI`.

---

### Task 6: Watchlist and alert storage in HistoryStore

**Files:**
- Create: `TsmViewer.Core/Alerts/AlertModels.cs`
- Modify: `TsmViewer.Core/HistoryStore.cs`
- Test: `TsmViewer.Tests/AlertStoreTests.cs` (create)

**Interfaces:**
- Produces (namespace `TsmViewer.Core.Alerts`):
  - `enum AlertKind { Below, Above, Scan }`
  - `record WatchRule(string Scope, string ItemKey, long? BelowCopper, long? AboveCopper, bool Enabled)`
  - `record ScanRule(bool Enabled, double MinDealPercent, double MinSoldPerDay)`; `static ScanRule ScanRule.Default` = (false, 20, 5)
  - `record NewAlert(string Scope, string ItemKey, AlertKind Kind, string Message, long Value)`
  - `record AlertRecord(long Id, DateTimeOffset CreatedUtc, string Scope, string ItemKey, AlertKind Kind, string Message, long Value, bool IsRead)`
- `HistoryStore` new methods (tables `watch`, `scan_rule`, `alert`, `rule_state` created idempotently in `InitializeDatabase`, never touched by migration):
  - `IReadOnlyList<WatchRule> GetWatches()`; `void UpsertWatch(WatchRule rule)`; `void RemoveWatch(string scope, string itemKey)`
  - `ScanRule GetScanRule()` (default when no row); `void SaveScanRule(ScanRule rule)`
  - `HashSet<string> GetActiveRuleKeys()`
  - `void SaveEvaluation(IReadOnlyList<NewAlert> alerts, IReadOnlySet<string> activeKeys, DateTimeOffset now)`: one transaction inserting the alerts and replacing all `rule_state` rows with `activeKeys` (stored with `active = 1`)
  - `IReadOnlyList<AlertRecord> GetAlerts(int limit, bool unreadOnly)` (newest first); `int CountUnreadAlerts()`; `void MarkAllAlertsRead()`
  - `int PurgeAlerts(DateTimeOffset now)`: deletes read alerts older than 30 days and unread older than 180 days; `Thin` calls it and `ThinResult` is unchanged.

- [ ] **Step 1: Write failing tests** (temp db like `SnapshotCollectorTests`): `Watch_UpsertGetRemove_RoundTrips` (including null below/above and update of an existing key); `ScanRule_DefaultThenSaved`; `SaveEvaluation_InsertsAlertsAndReplacesState_Atomically`; `Alerts_UnreadCountAndMarkAllRead`; `GetAlerts_NewestFirstAndLimited`; `PurgeAlerts_ByAgeAndReadState` (read 31 days old removed, read 29 days kept, unread 181 days removed, unread 179 kept); `ClearAll_KeepsWatchlistScanRuleAndAlerts` (Review Focus 5); `Thin_PurgesOldAlerts_ButNotWatchlist`; `OpenOldDatabase_CreatesAlertTables` (database made with the compact schema before this change gains the tables).
- [ ] **Step 2: Run** `--filter AlertStore` → FAIL.
- [ ] **Step 3: Implement** with the existing connection-per-call style; `AlertKind` stored as its name.
- [ ] **Step 4: Run** full suite → PASS.
- [ ] **Step 5: Commit** `feat(alerts): watchlist, scan rule and alert storage`.

---

### Task 7: AlertEvaluator (pure logic)

**Files:**
- Create: `TsmViewer.Core/Alerts/AlertEvaluator.cs`
- Test: `TsmViewer.Tests/AlertEvaluatorTests.cs` (create)

**Interfaces:**
- Consumes: Task 6 models; Task 1 `AnalysisEngine.Analyze(item, null)` and `AnalysisFlags.ThinMarket`.
- Produces: `record EvaluationResult(IReadOnlyList<NewAlert> Alerts, IReadOnlySet<string> ActiveKeys)`; `static class AlertEvaluator { static EvaluationResult Evaluate(IReadOnlyList<ItemRow> items, IReadOnlyList<WatchRule> watches, ScanRule scan, IReadOnlySet<string> activeKeys); static string RuleKey(AlertKind kind, string scope, string itemKey); }` where `RuleKey` is `"below|scope|itemKey"`, `"above|…"`, `"scan|…"`.
- Rules: a watch rule applies to the row with the same `Scope` and exact `ItemKey`. `Below` condition: `MinBuyout > 0` and `< BelowCopper`. `Above`: `MinBuyout > 0` and `> AboveCopper`. Scan condition: `Enabled`, `DealPercent >= MinDealPercent`, `SoldPerDay >= MinSoldPerDay`, and no `ThinMarket` flag. A condition true and key not active → emit alert and add key; true and active → no alert; false → remove key. Items missing from `items` leave their keys unchanged. Disabled watches and keys whose watch no longer exists (or scan disabled) are removed from the result. `NewAlert.Message` e.g. `"{Name}: min buyout 12g 50s is below 15g"` (use `PriceFormatter`); `Value` = current `MinBuyout` (scan: same).

- [ ] **Step 1: Write failing tests:** `Below_FiresOnce_ThenQuiet_ThenRearmsAfterClearing` (3 evaluations in sequence feeding back `ActiveKeys`); `Above_Fires`; `ZeroOrNullMinBuyout_NeverTriggersBelow` (Review Focus 1); `ItemMissingFromSnapshot_KeepsStateAndDoesNotRefire` (Review Focus 2: fire, evaluate with the item absent, evaluate with the item present and still true → no second alert); `VariantKey_WatchMatchesExactKeyOnly` (Review Focus 3); `DisabledWatch_NeverFires_AndKeyRemoved`; `RemovedWatch_PrunesItsKeys`; `ScanRule_FiresForGoodDeal_SkipsThinMarket_AndDisabledDoesNothing`; `ScopeIsolation_SameKeyDifferentScope`; `BothNullPrices_NoAlert`.
- [ ] **Step 2: Run** `--filter AlertEvaluator` → FAIL.
- [ ] **Step 3: Implement** as a pure function (no I/O, no clock).
- [ ] **Step 4: Run** full suite → PASS.
- [ ] **Step 5: Commit** `feat(alerts): rule evaluator with edge-triggered alerts`.

---

### Task 8: Collector evaluates rules and notifies

**Files:**
- Create: `TsmViewer.Core/Alerts/IAlertNotifier.cs`, `TsmViewer.Core/Alerts/ToastPlanner.cs`
- Modify: `TsmViewer.Core/SnapshotCollector.cs`, `TsmViewer.Core/SettingsManager.cs` (`ToastsEnabled`), `TsmViewer.Collector/Program.cs`
- Test: `TsmViewer.Tests/SnapshotCollectorTests.cs` (extend), `TsmViewer.Tests/ToastPlannerTests.cs` (create)

**Interfaces:**
- Consumes: Tasks 6, 7.
- Produces:
  - `interface IAlertNotifier { void Notify(IReadOnlyList<NewAlert> alerts); }`
  - `SnapshotCollector.Notifier` (`IAlertNotifier?`, settable). After a successful `InsertDatasetValues` in `CollectIfChanged`: build rows with `ItemTableBuilder.BuildItemTable(datasets)`, load rules and active keys from the store, call `AlertEvaluator.Evaluate`, call `store.SaveEvaluation`, then call `Notifier` (exceptions from the notifier are caught and logged; evaluation/alert failures are caught and logged and never turn a stored snapshot into a failure — `CollectIfChanged` still returns `true`). Each alert is also logged at Information.
  - `Settings.ToastsEnabled` (bool, default `true`).
  - `record ToastMessage(string Title, string Body)`; `static class ToastPlanner { const int MaxToasts = 5; static IReadOnlyList<ToastMessage> Plan(IReadOnlyList<NewAlert> alerts); }`: ≤5 alerts → one toast each; more → the first 5 individually plus one summary toast "N more alerts" (6 toasts max); empty → empty.
  - `Program.cs`: sets the item-name provider (`CsvItemNameProvider` from `Settings.ItemNamesCsvPath`) so messages show names; wires `Notifier` from Task 9 later (leave a `null` notifier for now).

- [ ] **Step 1: Write failing tests:** `Collector_WithWatchRule_StoresAlertOnce` (Lua fixture from existing tests with item 15510 minBuyout below a rule; two `CollectIfChanged` calls with different download times and unchanged condition → exactly 1 alert); `Collector_NotifierGetsNewAlertsOnly` (fake notifier records calls); `Collector_NotifierThrows_SnapshotStillStored_ReturnsTrue`; `Collector_NoRules_NoAlertsNoNotifierCall`; `ToastPlanner_Empty`, `ToastPlanner_FiveAlerts_FiveToasts`, `ToastPlanner_EightAlerts_FiveToastsPlusSummaryOfThree`.
- [ ] **Step 2: Run** `--filter "SnapshotCollector|ToastPlanner"` → FAIL.
- [ ] **Step 3: Implement** per the interfaces.
- [ ] **Step 4: Run** full suite → PASS.
- [ ] **Step 5: Commit** `feat(alerts): collector evaluates rules and records alerts`.

---

### Task 9: Windows toasts from the collector

**Files:**
- Create: `TsmViewer.Collector/ToastNotifier.cs`
- Modify: `TsmViewer.Collector/TsmViewer.Collector.csproj`, `TsmViewer.Collector/Program.cs`, `scripts/Install-Collector.ps1`

**Interfaces:**
- Consumes: Task 8 (`IAlertNotifier`, `ToastPlanner`, `Settings.ToastsEnabled`).
- Produces: `ToastNotifier : IAlertNotifier` that shows each `ToastPlanner.Plan(...)` message as a Windows toast; `Program.cs` assigns it to `collector.Notifier` only when `SettingsManager.CurrentSettings.ToastsEnabled`; settings are re-read from disk before each notify so the viewer's toggle applies without restarting the collector (`SettingsManager.LoadSettings()` then check the flag).

- [ ] **Step 1: Spike first (decision gate).** Switch the collector to a Windows target framework (`net11.0-windows10.0.17763.0`) and add a toast package (try `CommunityToolkit.WinUI.Notifications`, fall back to `Microsoft.Toolkit.Uwp.Notifications`). Write a throwaway `--test-toast` flag in `Program.cs` that shows one toast. Verify it appears from the published, unpackaged exe after the shortcut in Step 2 exists.
- [ ] **Step 2: AppUserModelID registration.** `Install-Collector.ps1` creates a Start Menu shortcut for the published collector exe with the AppUserModelID the package expects (use the package's documented unpackaged-app registration); `-Remove` deletes it. Re-run the script to publish and verify the test toast shows.
- [ ] **Step 3: Gate.** If toasts cannot be shown reliably, STOP and ask the user (fallback: viewer banner only, toggle hidden). Otherwise continue.
- [ ] **Step 4: Implement** `ToastNotifier` (try/catch around each toast, log failures), remove `--test-toast` or keep it documented in the file header (`--test-toast` is acceptable and listed in the usage comment).
- [ ] **Step 5: Verify:** `dotnet build TsmViewer.sln` clean; with a seeded watch rule and a changed fixture file, run the installed collector and see the toast; with `ToastsEnabled=false` in `settings.json` no toast but the alert row is stored.
- [ ] **Step 6: Commit** `feat(alerts): Windows toasts from the collector`.

---

### Task 10: Watchlist view model and tab

**Files:**
- Create: `TsmViewer.Core/ViewModels/WatchlistViewModel.cs`
- Modify: `TsmViewer.Core/ViewModels/MainViewModel.cs`, `TsmViewer.Core/ViewModels/ItemDetailViewModel.cs`, `TsmViewer.App/MainWindow.xaml`, `TsmViewer.App/MainWindow.xaml.cs`
- Test: `TsmViewer.Tests/WatchlistViewModelTests.cs` (create)

**Interfaces:**
- Consumes: Task 6 store methods.
- Produces:
  - `WatchRowViewModel : ObservableObject` with `Scope`, `ItemKey`, `Name` (readonly), `double? BelowGold`, `double? AboveGold`, `bool Enabled` (changing any persists via the store).
  - `WatchlistViewModel(HistoryStore? store, ILogger? logger = null)`: `ObservableCollection<WatchRowViewModel> Rows`, `bool Contains(string scope, string itemKey)`, `void Add(ItemRow item)` (no duplicate; empty prices; enabled), `void Remove(WatchRowViewModel row)`, `void Reload(Func<string,string,string?> nameLookup)`, scan-rule properties `ScanEnabled`, `ScanMinDealPercent`, `ScanMinSoldPerDay` (persisting), `IRelayCommand<ItemRow>`-style commands `AddCommand`, `RemoveCommand`.
  - `MainViewModel.Watchlist` property (created in the constructor from `store`); `MainViewModel` calls `Watchlist.Reload` after each `LoadAsync` (names via the loaded rows); `ItemDetailViewModel` gets `CanWatch`/`AddToWatchlistCommand` hooks via `MainViewModel` (button "Add to watchlist" in the details panel and a context-menu item "Add to watchlist" on both grids).
  - Gold ↔ copper conversion: `gold × 10000`, rounded; empty/invalid input → `null`.

- [ ] **Step 1: Write failing tests:** `Add_CreatesRuleWithoutPrices_AndIsIdempotent`; `EditingBelowGold_PersistsCopper` (12.5 → 125000); `ClearingPrice_PersistsNull`; `Remove_DeletesFromStore`; `ScanRuleEdits_Persist`; `Reload_ShowsStoredRules_WithNames`; `NullStore_IsInert_NoThrow`.
- [ ] **Step 2: Run** `--filter Watchlist` → FAIL.
- [ ] **Step 3: Implement** view models, then the "Watchlist" `TabItem` in `MainWindow.xaml`: editable `DataGrid` (name, scope, below gold, above gold, enabled, Remove button) above a "Scan rule" panel (enable checkbox, min deal %, min sold/day).
- [ ] **Step 4: Run** full suite → PASS; manual: add an item from the grid context menu, edit prices, restart the viewer, rules persist.
- [ ] **Step 5: Commit** `feat(alerts): watchlist view model and tab`.

---

### Task 11: Alerts list, unread banner, settings toggle, docs

**Files:**
- Create: `TsmViewer.Core/ViewModels/AlertsViewModel.cs`
- Modify: `TsmViewer.Core/ViewModels/MainViewModel.cs`, `TsmViewer.App/MainWindow.xaml`, `TsmViewer.App/MainWindow.xaml.cs`, `TsmViewer.App/SettingsDialog.xaml`, `TsmViewer.App/SettingsDialog.xaml.cs`, `README.md`
- Test: `TsmViewer.Tests/AlertsViewModelTests.cs` (create), `TsmViewer.Tests/ViewModelTests.cs` (extend)

**Interfaces:**
- Consumes: Task 6 store methods, `MainViewModel.ShowItem`.
- Produces:
  - `AlertsViewModel(HistoryStore? store, ILogger? logger = null)`: `IReadOnlyList<AlertRecord> Alerts` (newest 200), `int UnreadCount`, `string BannerText` ("3 new alerts", empty when 0), `bool HasUnread`, `void Refresh()`, `IRelayCommand MarkAllReadCommand`.
  - `MainViewModel.Alerts` (property); `MainViewModel.OpenAlert(AlertRecord a)` finds the row with `Scope == a.Scope && ItemKey == a.ItemKey` in the loaded items and calls `ShowItem` (no-op with a status message if the item is gone); `MainViewModel` calls `Alerts.Refresh()` after each load.
  - `SettingsDialog`: checkbox "Windows notifications for alerts" bound to `Settings.ToastsEnabled` (reverts on Cancel like other settings).
  - `App`: a `DispatcherTimer` (60 s) calls `Alerts.Refresh()`.

- [ ] **Step 1: Write failing tests:** `Refresh_LoadsUnreadCountAndBanner` (seed alerts via `SaveEvaluation`); `MarkAllRead_ClearsBannerKeepsList`; `OpenAlert_SelectsMatchingItem`; `OpenAlert_ItemGone_DoesNotThrow`; `NullStore_BannerEmpty`; `Load_RefreshesAlerts` (MainViewModel with a fake loader).
- [ ] **Step 2: Run** `--filter "AlertsViewModel|ViewModelTests"` → FAIL.
- [ ] **Step 3: Implement** the view model and UI: a banner strip at the top of the main window ("N new alerts — View" switching to the Alerts tab; hidden when 0), an "Alerts" `TabItem` with a `DataGrid` (time local, scope, item, message, read state; double-click → `OpenAlert`) and a "Mark all read" button.
- [ ] **Step 4: Settings checkbox and README:** add the toggle; add a short "Watchlist and alerts" and "Item metadata" section to `README.md` (what the rules do, edge-triggered behaviour, collector must be running, how to download metadata, the toast toggle).
- [ ] **Step 5: Run** full suite → PASS (expect ~135 + new tests); `dotnet build TsmViewer.sln` clean; manual end to end: watch an item, run the collector against a changed fixture file, see the toast, open the viewer, see the banner, double-click the alert to open the item, "Mark all read".
- [ ] **Step 6: Commit** `feat(alerts): alerts list, unread banner and toast toggle`.
