# Ledger and Wealth Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Ledger tab that shows per-item profit and loss and net worth over time, from TSM's own `TradeSkillMaster.lua`, imported into `history.db` so the history survives TSM's trimming.

**Architecture:** A read-only reader turns the TSM SavedVariables file into plain records. A `LedgerStore` (same SQLite file as `HistoryStore`) keeps de-duplicated records, gold logs and daily net-worth points. `LedgerSync` imports when the file changed; the collector calls it every cycle, the viewer when no collector runs. Pure report code builds the Items rows and the Wealth series; a `LedgerViewModel` and a new tab show them.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, System.Data.SQLite, OxyPlot (already used by the History chart), xUnit.

**Spec:** `docs/superpowers/specs/2026-12-10-ledger-wealth-design.md` (read its "Source data" and "Calls settled" sections first)

## Global Constraints

- Read-only on the WoW folder. Never write next to `TradeSkillMaster.lua`.
- Sale/buy `price` is per item and, for auction sales, already after the AH cut: never apply `AnalysisEngine.AuctionHouseCut` to ledger prices.
- Import is idempotent and concurrency-safe: one transaction per import, `INSERT OR IGNORE` on full-record keys plus an occurrence number; the net-worth day row is upserted.
- `HistoryStore.ClearAll` and `Thin` must not touch the new tables (add a test).
- Item keys: TSM item strings map to the viewer's key with `ItemKeys.TryGetItemId` → the base id as a string (`"i:11967::1:12726"` → `"11967"`); records whose item string does not map are kept in the store but not shown in the Items view.
- Own characters = every character name in the file's `s@<name> - <faction> - <realm>@…` keys. "Internal" records (other party is an own character) are excluded from all Items figures; computed at read time.
- Viewer realm scope `Normal-Horde` ↔ realm `Normal`, faction `Horde` (`scope = $"{realm}-{faction}"`).
- Net-worth day = local date of the TSM file's last write time; one row per (scope, day), replaced by later imports that day.
- Valuation per item: newest stored `marketValue` (realm scope) > 0, else newest `regionMarketValue` (region scope) > 0, else `ItemMeta.SellPrice` > 0 from `Settings.ItemMetaCsvPath`, else unpriced (value 0, counted).
- Est. craft profit: `MaterialPriceBasis.MinBuyout`; cheapest complete recipe per product; blank otherwise.
- New setting `TsmSavedVariablesPath` (string, default empty = automatic).
- No global state (`NoGlobalStateTests`).

## Review Focus

- A TSM file that is half-written (TSM writing at logout) or contains a value the reader doesn't expect (nested table, escaped quote `\"` in a player name, `\\`): reader skips the bad entry, import of the rest proceeds, nothing throws into the collector loop (Task 1, Task 3).
- Importing the same file twice, and the viewer and collector importing the same file: row counts unchanged on the second import (Task 2, Task 3).
- TSM trims old records between two imports: earlier imported rows stay in the database (Task 2).
- Two genuinely identical sales in one second (same item, price, buyer): both kept (occurrence 0 and 1), and kept only once each on re-import (Task 2).
- No TSM file found, or the realm has no ledger yet: the tab shows a sentence saying where it looked, no exception (Task 6).

---

### Task 1: Read `TradeSkillMaster.lua`

**Files:**
- Create: `AnotherViewer.Core/Ledger/TsmSavedVariables.cs` (reader + records)
- Test: `AnotherViewer.Tests/TsmSavedVariablesTests.cs`

**Interfaces:**
- Produces (namespace `AnotherViewer.Core.Ledger`):
  - `public enum LedgerKind { Sale, Buy, Expired, Cancelled, Income, Expense }`
  - `public sealed record LedgerRecord(LedgerKind Kind, string Realm, string ItemString, int StackSize, int Quantity, long Price, string OtherPlayer, string Player, long Time, string Source);` — for Expired/Cancelled: `Price` 0, `OtherPlayer`/`Source` empty. For Income/Expense: `ItemString` empty, `StackSize`/`Quantity` 0, `Price` = amount, `Source` = the record's `type` (`Money Transfer`, `Repair Bill`, …).
  - `public sealed record TsmCharacter(string Name, string Faction, string Realm, long Money, IReadOnlyList<(long Minute, long Copper)> GoldLog, IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Inventory);` — Inventory keys: `"Bags"`, `"Bank"`, `"Mail"`, `"Auction"`; inner key = TSM item string.
  - `public sealed record TsmSavedData(IReadOnlyList<LedgerRecord> Records, IReadOnlyList<TsmCharacter> Characters, long WarbankMoney, IReadOnlyDictionary<string, int> WarbankInventory, IReadOnlyList<(long Minute, long Copper)> WarbankGoldLog, int SkippedEntries);`
  - `public static class TsmSavedVariables`
    - `TsmSavedData Parse(string content)`
    - `TsmSavedData ReadFile(string path)` — `FileShare.ReadWrite`, retries like `AppDataParser.ReadFileWithRetry`.
    - `string? FindFile(string? appDataPath, string? configuredPath)` — configured path if it exists; else under `WowPaths.FlavourDirectory(appDataPath)\WTF\Account\*\SavedVariables\TradeSkillMaster.lua`, the most recently written; else null.

- [ ] **Step 1: Write the failing tests** against a small inline fixture built from the spec's key table: two characters `Main - Horde - Normal` and `Bank - Horde - Normal`, `r@Normal@internalData@csvSales` with 3 rows (one `Auction` sale to a stranger, one `Auction` sale to `Bank`, one `Vendor` sale), `csvBuys` 1 row, `csvExpired` 1 row, `csvCancelled` header only, `csvIncome` with one `Money Transfer`, `csvExpense` with one `Repair Bill`, `goldLog` `"minute,copper\n29915372,10000\n29915374,0"`, `bagQuantity` `{ ["i:6948"] = 1, }`, `auctionQuantity` two items, `g@ @internalData@warbankMoney` = 0, plus unrelated keys with nested tables in between.
  - `Parse_ReadsAllRecordKinds` — counts per kind; the vendor sale has `Source == "Vendor"`, `Price` exact, `Time` exact.
  - `Parse_ReadsCharactersGoldAndInventory` — 2 characters, faction `Horde`, realm `Normal`, gold log points, `Inventory["Auction"]["i:7912"] == 15`.
  - `Parse_SkipsAMalformedRow_AndKeepsTheRest` — a sales row with 5 fields → `SkippedEntries == 1`, other rows read.
  - `Parse_HandlesEscapesInStrings` — a player name `O\"Neil` and a `\\` round-trip.
  - `Parse_TruncatedFile_DoesNotThrow` — content cut mid-string returns what was complete.
  - `FindFile_PrefersTheConfiguredPath_ThenTheNewestAccount` — temp folder `_forever_\Interface\AddOns\TradeSkillMaster_AppHelper\AppData.lua` and two `WTF\Account\A|B\SavedVariables\TradeSkillMaster.lua` with different write times.

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test AnotherViewer.Tests --nologo -v q --filter FullyQualifiedName~TsmSavedVariablesTests` — Expected: build error.

- [ ] **Step 3: Implement** a single-pass scanner: find each top-level `["<key>"] = ` and read its value as a Lua string (handle `\n`, `\"`, `\\`, `\t`), an integer, `true/false`, or a `{…}` table (brace-matched, honouring strings); only keys matching the spec's table are decoded (flat `["i:…"] = n` tables for quantities; CSV strings split on newline then comma — fields contain no commas). Everything else is skipped without decoding.

- [ ] **Step 4: Run to verify they pass** (same command) — Expected: PASS.

- [ ] **Step 5: Commit** — `git commit -m "feat: read TSM accounting, gold and inventory from TradeSkillMaster.lua"`

---

### Task 2: `LedgerStore` (tables in history.db)

**Files:**
- Create: `AnotherViewer.Core/Ledger/LedgerStore.cs`
- Modify: `AnotherViewer.Core/HistoryStore.cs` (expose `internal SQLiteConnection OpenConnection()` = the existing private `Open()`, and `public Dictionary<string, long> QueryLatestValues(string scope, string field)` = newest value per item key)
- Modify: `AnotherViewer.Core/AnotherViewer.Core.csproj` only if `InternalsVisibleTo` for the tests is missing
- Test: `AnotherViewer.Tests/LedgerStoreTests.cs`

**Interfaces:**
- Consumes: `LedgerRecord`, `LedgerKind` (Task 1).
- Produces:
  - `public sealed record NetWorthPoint(string Scope, DateOnly Day, long Gold, long ItemsValue, int ItemCount, int UnpricedCount, DateTimeOffset TakenUtc);`
  - `public sealed class LedgerStore(HistoryStore store)` (creates its tables in the constructor with `CREATE TABLE IF NOT EXISTS`):
    - `int ImportRecords(IEnumerable<LedgerRecord> records)` — returns rows actually added.
    - `int ImportGoldLog(string owner, IEnumerable<(long Minute, long Copper)> points)` — owner = character name or `"Warbank"`.
    - `void SaveNetWorth(NetWorthPoint point)` — upsert on (scope, day).
    - `IReadOnlyList<LedgerRecord> GetRecords(string realm, long fromTime)`
    - `IReadOnlyList<(long Minute, long Copper)> GetGoldLog(string owner)`
    - `IReadOnlyList<NetWorthPoint> GetNetWorth(string scope)` — ordered by day.

Occurrence numbering: within one import call, group records by all fields; the k-th identical record gets occurrence k. Primary key = all fields + occurrence.

- [ ] **Step 1: Write the failing tests**
  - `ImportRecords_Twice_AddsNothingTheSecondTime` — first returns N, second 0.
  - `ImportRecords_IdenticalRecords_KeepsBoth_Once` — two identical sales → 2 rows; re-import → still 2.
  - `ImportRecords_AfterTsmTrimmed_KeepsTheOldRows` — import {a,b,c}, then {b,c,d} → 4 rows.
  - `ImportGoldLog_IsIdempotent`, `SaveNetWorth_ReplacesTheSameDay`.
  - `ClearAllAndThin_DoNotTouchLedgerTables` — import, `store.ClearAll()`, `store.Thin(new RetentionPolicy(), farFuture)` → ledger rows, gold log and net worth unchanged.
  - `QueryLatestValues_ReturnsTheNewestPerItem`.

- [ ] **Step 2: Run to verify they fail** — `--filter FullyQualifiedName~LedgerStoreTests`, build error.
- [ ] **Step 3: Implement.** One transaction per import call.
- [ ] **Step 4: Run to verify they pass.**
- [ ] **Step 5: Commit** — `git commit -m "feat: ledger, gold log and net-worth tables in history.db"`

---

### Task 3: Valuation and `LedgerSync` (import when the file changed)

**Files:**
- Create: `AnotherViewer.Core/Ledger/NetWorthValuer.cs`, `AnotherViewer.Core/Ledger/LedgerSync.cs`
- Modify: `AnotherViewer.Core/SettingsManager.cs` (class `Settings`: add `TsmSavedVariablesPath`)
- Modify: `AnotherViewer.Collector/Program.cs` (call `LedgerSync` at start and in `BeforeCycle`)
- Modify: `AnotherViewer.Core/ViewModels/MainViewModel.cs` (after `EvaluateAlertsWithoutCollectorAsync`, when no collector runs, `await Task.Run(() => _ledger.ImportIfChanged())`)
- Test: `AnotherViewer.Tests/LedgerSyncTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 2; `CsvItemMetaProvider`; `HistoryStore.QueryLatestValues`, `HistoryStore.ListSeries`.
- Produces:
  - `public sealed class NetWorthValuer` — `NetWorthValuer(HistoryStore store, IItemMetaProvider? meta)`; `(long value, bool priced) Value(string scope, string tsmItemString, int count)`. Loads the realm `marketValue` and the region `regionMarketValue` maps once per scope (region scope = the scope that has a `regionMarketValue` series in `ListSeries`).
  - `public sealed class LedgerSync` — `LedgerSync(HistoryStore store, SettingsManager settings, ILogger? logger)`; `LedgerImportResult? ImportIfChanged(string? appDataPath)`; returns null when the file is missing or unchanged since the last import by this instance (compare last write time); never throws (logs).
  - `public sealed record LedgerImportResult(string File, int RecordsAdded, int GoldPointsAdded, IReadOnlyList<NetWorthPoint> NetWorth);`

`ImportIfChanged` imports records, every character's and the warbank's gold log, then one `NetWorthPoint` per realm-faction found among the characters: gold = Σ those characters' `Money` + `WarbankMoney`; items = all their inventory locations + warbank inventory valued with `NetWorthValuer`; day = `DateOnly.FromDateTime(lastWriteUtc.ToLocalTime())`.

- [ ] **Step 1: Write the failing tests** (temp folder with the Task 1 fixture as a real file, a temp `history.db` seeded via `InsertDatasetValues` with `marketValue` for one item and `regionMarketValue` for another, an `item_meta.csv` with a sell price for a third, a fourth unpriced):
  - `ImportIfChanged_ImportsOnce_UntilTheFileChanges` — second call null; after `File.SetLastWriteTimeUtc` +1 min, returns a result with `RecordsAdded == 0`.
  - `NetWorth_UsesMarketThenRegionThenVendor_AndCountsUnpriced` — exact `ItemsValue` and `UnpricedCount == 1`.
  - `NetWorth_DayIsTheFilesLocalDay`.
  - `MissingFile_ReturnsNull_WithoutThrowing`.
- [ ] **Step 2: Run to verify they fail.**
- [ ] **Step 3: Implement**, then wire the collector (one `LedgerSync` instance for the process; call after `CollectIfChanged` in each cycle and once at start, with `collector.File`) and the viewer (one instance in `MainViewModel`, only when `!_collectorProbe.IsRunning()`).
- [ ] **Step 4: Run all tests** — `dotnet test AnotherViewer.Tests --nologo -v q` — Expected: all pass.
- [ ] **Step 5: Commit** — `git commit -m "feat: import the TSM ledger and daily net worth when the file changes"`

---

### Task 4: Items report (pure)

**Files:**
- Create: `AnotherViewer.Core/Ledger/LedgerReport.cs`
- Test: `AnotherViewer.Tests/LedgerReportTests.cs`

**Interfaces:**
- Consumes: `LedgerRecord`; `Recipe`; `ItemRow` (current realm items for recipe costs).
- Produces:
  - `public enum LedgerSourceFilter { All, Auction, Vendor, Other }`
  - `public sealed record LedgerFilter(DateTimeOffset? From, LedgerSourceFilter Source, string? Character, string Search);`
  - `public sealed record LedgerItemRow(string ItemKey, string Name, int Sold, long Revenue, int Bought, long Spend, long NetCash, long? AvgSell, long? AvgBuy, double? SellThroughPercent, DateTimeOffset? LastSale, string Sources, long? EstCraftProfit);`
  - `public sealed record LedgerTotals(long Revenue, long Spend, long NetCash, long OtherIncome, long OtherExpense, long RepairBills);`
  - `public static class LedgerReport`
    - `(IReadOnlyList<LedgerItemRow> Rows, LedgerTotals Totals) Build(IReadOnlyList<LedgerRecord> records, IReadOnlySet<string> ownCharacters, IReadOnlySet<string> factionCharacters, LedgerFilter filter, Func<string, string> nameOf, IReadOnlyDictionary<int, long>? craftCostPerItem)`
    - `IReadOnlyDictionary<int, long> CheapestCraftCost(IReadOnlyList<Recipe> recipes, IReadOnlyList<ItemRow> realmItems)` — per product id, the lowest complete material cost per product item at min buyout (`CraftingEngine.Compute` with `MaterialPriceBasis.MinBuyout`, cost ÷ `ProductCount`); products with no complete recipe absent.

Rules (from the spec): internal = `OtherPlayer` ∈ ownCharacters → excluded everywhere; a record counts when its `Player` ∈ factionCharacters or ∉ ownCharacters; sell-through uses auction sales only; `OtherIncome`/`OtherExpense` exclude `Money Transfer` whose other player is own, `RepairBills` = Σ `Repair Bill` expenses; `EstCraftProfit = Sold × (AvgSell − cost)` when the product id is in `craftCostPerItem` and `Sold > 0`.

- [ ] **Step 1: Write the failing tests** with hand-made records:
  - `Build_SumsSalesAndBuys_PerBaseItem` (variants `i:5::1` and `i:5` merge).
  - `Build_ExcludesTradesWithOwnCharacters` (sale to `Bank` ignored; `Money Transfer` between `Main` and `Bank` not in OtherIncome).
  - `Build_SellThrough_UsesAuctionSalesOnly` — 3 auction sold, 1 vendor sold, 1 expired, 0 cancelled → 75%.
  - `Build_FiltersByPeriodSourceCharacterAndSearch`.
  - `Build_EstCraftProfit_BlankWithoutACompleteRecipe`, `CheapestCraftCost_PicksTheCheapestCompleteRecipe`.
- [ ] **Step 2–4:** fail, implement, pass (`--filter FullyQualifiedName~LedgerReportTests`).
- [ ] **Step 5: Commit** — `git commit -m "feat: per-item ledger report with craft-profit estimate"`

---

### Task 5: Wealth series (pure)

**Files:**
- Create: `AnotherViewer.Core/Ledger/WealthReport.cs`
- Test: `AnotherViewer.Tests/WealthReportTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record WealthSummary(long? Gold, long? ItemsValue, long? NetWorth, long? Change7d, long? Change30d, int UnpricedCount);`
  - `public static class WealthReport`
    - `IReadOnlyList<(long Time, long Copper)> GoldSeries(IReadOnlyList<IReadOnlyList<(long Minute, long Copper)>> logs)` — union of all change times; at each, Σ of each log's last value at or before it (a log contributes 0 before its first point); times in unix seconds.
    - `WealthSummary Summarize(IReadOnlyList<NetWorthPoint> points, DateOnly today)` — newest point; changes vs the newest point at or before today−7 / today−30, null when none.

- [ ] **Step 1: Write the failing tests:** `GoldSeries_CarriesEachCharactersLastValueForward` (two logs, interleaved minutes), `Summarize_ChangesAreNullUntilThereIsHistory`, `Summarize_ComparesWithThePointAtOrBefore7DaysAgo`.
- [ ] **Step 2–4:** fail, implement, pass.
- [ ] **Step 5: Commit** — `git commit -m "feat: gold-over-time and net-worth summary"`

---

### Task 6: `LedgerViewModel`

**Files:**
- Create: `AnotherViewer.Core/ViewModels/LedgerViewModel.cs`
- Modify: `AnotherViewer.Core/ViewModels/MainViewModel.cs` (property `Ledger`; call `Ledger.UpdateAsync(realmItems, _selectedRealm)` where `RefreshAnalysis` updates Analysis and Crafting, and after a ledger import)
- Test: `AnotherViewer.Tests/LedgerViewModelTests.cs`

**Interfaces:**
- Consumes: Tasks 2, 4, 5; `TsmSavedVariables.FindFile` (only for the "where it looked" message); recipes the same way `CraftingViewModel` loads them (`Settings.RecipesCsvPath`, `RecipeCsv.Read`).
- Produces: `LedgerViewModel(HistoryStore? store, SettingsManager settings, ILogger? logger, Func<DateTimeOffset>? clock = null)` with
  - `Task UpdateAsync(IReadOnlyList<ItemRow> realmItems, string? scope)` — off the UI thread like `AnalysisViewModel.UpdateAsync`, version-guarded.
  - Items view: `Rows` (`IReadOnlyList<LedgerItemRow>`), `Totals`, `Period` (enum `LedgerPeriod { Last7Days, Last30Days, All }`, default `Last30Days`), `SourceFilter` (default `All`), `Characters` (`"All characters"` + names), `SelectedCharacter`, `SearchText` (debounced 200 ms), `SortBy(string path)` (numeric descending first, missing last, as Analysis).
  - Wealth view: `GoldSeries`, `NetWorth` (points), `Summary` (`WealthSummary`), `Locations` (`IReadOnlyList<(string Character, string Location, long Value)>` from the latest import's data, or empty).
  - `Status` — e.g. `No TradeSkillMaster.lua found under <flavour>\WTF\Account. Set it in Settings.` / `No ledger records for Normal yet.` / `N items, last import <time>`.
  - Own characters and the realm-faction's characters come from the newest parse kept by `LedgerSync` (expose `LedgerSync.LastData` as `TsmSavedData?`) or, when there is none in this process, from a fresh `TsmSavedVariables.ReadFile` of the found file.

- [ ] **Step 1: Write the failing tests:** `Update_WithoutAFile_SaysWhereItLooked`, `Update_ShowsRowsForTheSelectedRealm`, `ChangingThePeriod_RefiltersWithoutReloading` (store read count unchanged), `SortBy_NetCash_DescendingFirst`.
- [ ] **Step 2–4:** fail, implement, pass.
- [ ] **Step 5: Commit** — `git commit -m "feat: ledger view model"`

---

### Task 7: Ledger tab, Settings, README

**Files:**
- Modify: `AnotherViewer.App/MainWindow.xaml` (+ `.xaml.cs` for sort arrows and the wealth plot), `AnotherViewer.App/SettingsDialog.xaml` (+ `.xaml.cs`), `README.md`
- Create: `AnotherViewer.App/WealthPlotBuilder.cs` (mirror `HistoryPlotBuilder`: date axis, gold line and net-worth step line, prices formatted with `PriceFormatter`)

- [ ] **Step 1:** Tab **Ledger** after Watchlist with two sub-tabs **Items** and **Wealth**. Items: filter row (period, source, character, search), totals line, grid with the `LedgerItemRow` columns (prices with the existing price column/converter, the estimate column header `Est. craft profit (estimate)`), double-click opens the item (`MainViewModel.ShowItem` with the matching `ItemRow`, as Analysis does). Wealth: summary line, plot, locations table.
- [ ] **Step 2:** Settings: `TsmSavedVariablesPath` text box + Browse next to the AppData path, label "TSM SavedVariables (TradeSkillMaster.lua)", hint "empty = found automatically".
- [ ] **Step 3:** README section **Ledger**: what it reads (read-only), that prices are already after the AH cut, trades between own characters are left out, the estimate column's meaning, that history is kept in `history.db` beyond TSM's trimming, that net worth builds up from the first import on and only on days TSM wrote its file.
- [ ] **Step 4: Build and run all tests** — `dotnet build AnotherViewer.sln --nologo -v q` (0 warnings) and `dotnet test AnotherViewer.Tests --nologo -v q` (all pass).
- [ ] **Step 5: Check in the app** with the real file: `dotnet run --project AnotherViewer.App`, open Ledger: Items shows rows for Normal with the last 30 days; Wealth shows a gold line and today's net-worth point; re-opening the viewer does not change the row count.
- [ ] **Step 6: Commit** — `git commit -m "feat: Ledger tab (items and wealth)"`
