# Crafting Tab Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Crafting tab that ranks recipes by profit for the selected realm, with a search and a per-recipe material breakdown, fed by a one-time recipe download from wago.tools.

**Architecture:** Pure Core code does the work: a compact recipe file (`recipes.csv`), a converter from the wago.tools tables, a pure `CraftingEngine` joining recipes with the loaded item rows, and a `CraftingViewModel` (same async/filter/sort pattern as `AnalysisViewModel`). The WPF side is XAML plus a Settings button; no logic in code-behind.

**Tech Stack:** .NET 11, WPF, CommunityToolkit.Mvvm, xUnit. Branch from `design/crafting-tab`.

**Spec:** `docs/superpowers/specs/2026-12-09-crafting-tab-design.md`

## Global Constraints

- Tests: `dotnet test AnotherViewer.Tests --nologo -v q` (never test the solution). Build: `dotnet build AnotherViewer.sln --nologo -v q`. TDD: every behaviour has a test seen failing first.
- No static/global state: dependencies are passed in (see `SettingsManager`, `ItemTableBuilder`).
- Auction house cut: `AnalysisEngine.AuctionHouseCut` (0.05); profit rounds revenue to whole copper like `AnalysisEngine.Analyze` does.
- Network access only after an explicit Yes in a dialog; generic User-Agent (`AnotherViewer-Recipes/1.0`), no personal details; same size cap and HTML-response check as `ItemNamesDownloader`.
- Data and settings stay in `%APPDATA%\TsmViewer`.
- A missing material price never counts as cheap; a missing/damaged recipe file never breaks other tabs.
- Prices render with `PriceColumn` / `PriceText` and theme brushes (`DynamicResource`); no hard-coded colours.
- Keep each file's existing line endings (many files are CRLF). Commit messages end with `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.

## Review Focus

1. A material with no or zero price makes the recipe incomplete (flagged, hidden by default), never cheap (Task 3).
2. A missing, empty or partly damaged `recipes.csv` leaves the tab usable with a download hint and breaks nothing else (Tasks 1, 4).
3. Quantity 0 counts as 1; a spell with two create-item effects is skipped; non-profession spells get profession "Other" (Task 2).
4. A product with no value is left out of the ranking and counted in the status line (Tasks 3, 4).
5. A realm switch while a computation runs must not show the old realm's result (Task 4).

---

### Task 1: Recipe model and compact file

**Files:**
- Create: `AnotherViewer.Core/Crafting/Recipe.cs`, `AnotherViewer.Core/Crafting/RecipeCsv.cs`
- Test: `AnotherViewer.Tests/RecipeCsvTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record RecipeMaterial(int ItemId, int Count);`
  - `public sealed record Recipe(int SpellId, string Name, int ProfessionId, string Profession, int ProductItemId, int ProductCount, IReadOnlyList<RecipeMaterial> Materials);`
  - `public static class RecipeCsv { public const string Header = "spell,name,professionId,profession,product,count,materials"; public static IReadOnlyList<Recipe> Read(TextReader reader); public static int Write(TextWriter writer, IEnumerable<Recipe> recipes); }` (namespace `AnotherViewer.Core.Crafting`; `Write` returns the number of recipes written)

- [ ] **Step 1: Write the failing tests** in `RecipeCsvTests`:
  - `RoundTrip_KeepsEveryField` (names with a comma and a quote; materials `2840:2;2997:1` written as one field).
  - `Read_SkipsDamagedLines_KeepsTheGoodOnes` (non-numeric ids, fewer fields, product count < 1, no valid material, material count < 1, blank lines).
  - `Read_DuplicateSpell_FirstWins`.
  - `Read_EmptyInput_AndHeaderOnly_ReturnEmpty`.
- [ ] **Step 2: Run them** (`--filter FullyQualifiedName~RecipeCsvTests`). Expected: compile failure (types missing).
- [ ] **Step 3: Implement** both files. Read with `CsvRecordReader.Read(TextReader)`; skip a first line equal to `Header`; a line is damaged when it cannot be parsed into a valid `Recipe` (then it is skipped, never thrown). Write the header, then one line per recipe, quoting fields that contain `,` `"` or a newline.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit** `feat(crafting): recipe model and compact recipe file`.

### Task 2: Converter, downloader and the `RecipesCsvPath` setting

**Files:**
- Create: `AnotherViewer.Core/Crafting/RecipesConverter.cs`, `AnotherViewer.Core/Crafting/RecipesDownloader.cs`
- Modify: `AnotherViewer.Core/SettingsManager.cs` (add `public string RecipesCsvPath { get; set; } = string.Empty;` to `Settings`, with a doc comment)
- Test: `AnotherViewer.Tests/RecipesConverterTests.cs`, `AnotherViewer.Tests/RecipesDownloaderTests.cs`

**Interfaces:**
- Consumes: `Recipe`, `RecipeMaterial`, `RecipeCsv.Write` (Task 1); `CsvRecordReader.Read`; `ItemNamesDownloader.BuildUri(string? buildVersion, Uri endpoint)`, `ItemNamesDownloader.ResolveBuildVersion(string? appDataPath)`, `ItemNamesDownloader.MaxBytes` (all public).
- Produces:
  - `public static class RecipesConverter { public static List<Recipe> Build(TextReader spellEffect, TextReader spellReagents, TextReader skillLineAbility, TextReader skillLine, TextReader spellName); }`
  - `public sealed record RecipesDownloadResult(int RecipeCount, string? BuildVersion, long BytesDownloaded, string Path);`
  - `public sealed class RecipesDownloader { public RecipesDownloader(HttpClient? http = null); public static string DefaultDestination { get; } /* %APPDATA%\TsmViewer\recipes.csv */ public static Uri Endpoint(string table); public Task<RecipesDownloadResult> DownloadAsync(string? buildVersion, string destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default); }`

Converter rules (columns are found by header name, so column order does not matter):
- Product: `SpellEffect` rows with `Effect` = 24, `EffectItemType` > 0, `DifficultyID` empty or 0. A `SpellID` with more than one such row is skipped. Count = `max(1, round(EffectBasePointsF))`.
- Materials: `SpellReagents` `Reagent_0..7` / `ReagentCount_0..7` pairs with item > 0 and count > 0; no pair means no recipe.
- Profession: the first `SkillLineAbility` row for the spell (`Spell`, `SkillLine`) whose `SkillLine.CategoryID` is 11 (professions) or 9 (secondary skills) and whose `DisplayName_lang` does not contain `[DNT]`; none means `ProfessionId` 0 and `Profession` "Other". A spell with no `SkillLineAbility` row at all is not a recipe.
- Name: `SpellName.Name_lang` by spell id (empty name falls back to `Spell <id>`).

- [ ] **Step 1: Write the failing converter tests** with small inline wago-shaped tables: `Build_JoinsProductMaterialsProfessionAndName`; `Build_ZeroBasePoints_CountsAsOne`; `Build_RoundsFractionalBasePoints`; `Build_SpellWithTwoCreateEffects_IsSkipped`; `Build_NonCreateEffects_AreIgnored`; `Build_NoReagents_NoRecipe`; `Build_NoSkillLineAbility_NoRecipe`; `Build_NonProfessionSkillLine_GivesOther`; `Build_DntSkillLine_IsIgnored`; `Build_ColumnOrderDoesNotMatter`; `Build_DuplicateAbilityRows_GiveOneRecipe`.
- [ ] **Step 2: Write the failing downloader tests** (copy the `FakeHandler` pattern from `ItemNamesDownloaderTests`): `Endpoint_UsesTheTableNameAndBuild` (URL `https://wago.tools/db2/SpellEffect/csv?build=1.60.1.71346`); `Download_FetchesAllFiveTables_AndWritesTheRecipeFile`; `Download_HtmlResponse_Throws_AndKeepsTheOldFile`; `Download_NoRecipesFound_Throws_AndKeepsTheOldFile`; `Download_WritesThroughAScratchFile` (no `.tmp` left after success or failure).
- [ ] **Step 3: Run them.** Expected: compile failure.
- [ ] **Step 4: Implement** `RecipesConverter.Build` and `RecipesDownloader` (tables: SpellEffect, SpellReagents, SkillLineAbility, SkillLine, SpellName; stream each into memory through a size-capped stream like `ItemNamesDownloader`'s `CountingStream` if reusable, otherwise an equivalent cap; write via `destination + ".tmp"` then `File.Move(..., overwrite: true)`). Add the `Settings.RecipesCsvPath` property.
- [ ] **Step 5: Run the tests**, then the whole suite. Expected: PASS.
- [ ] **Step 6: Commit** `feat(crafting): recipe converter, downloader and RecipesCsvPath setting`.

### Task 3: `CraftingEngine`

**Files:**
- Create: `AnotherViewer.Core/Crafting/CraftingEngine.cs`
- Test: `AnotherViewer.Tests/CraftingEngineTests.cs`

**Interfaces:**
- Consumes: `Recipe` (Task 1); `ItemRow` (`MinBuyout`, `MarketValue`, `RegionMarketValue`, `Name`, `ItemKey`); `AnalysisEngine.Analyze(IReadOnlyList<ItemRow>, string scope, HistoryStore?, DateTimeOffset)` returning `List<ItemAnalysis>`; `ItemAnalysis` (`SoldPerDay`, `Flags`, `IsHidden`, `FlagsText`); `ItemKeys.TryGetItemId`.
- Produces:
  - `public enum MaterialPriceBasis { MinBuyout, MarketValue }`
  - `public sealed record MaterialCost(int ItemId, string Name, int Count, long? UnitPrice, long? LineTotal);`
  - `public sealed record CraftResult(Recipe Recipe, string ProductName, IReadOnlyList<MaterialCost> Materials, long? Cost, long? ProductValue, long? Revenue, long? Profit, double? MarginPercent, double? SoldPerDay, double? ProfitPerDay, AnalysisFlags Flags, bool Incomplete) { public bool IsHidden { get; } /* Flags & AnalysisFlags.Untrusted */ public string FlagsText { get; } public long? ProfitPerDayCopper { get; } public string ProfessionName => Recipe.Profession; }`
  - `public sealed record CraftingRun(IReadOnlyList<CraftResult> Results, int WithoutProductValue);`
  - `public static class CraftingEngine { public static CraftingRun Compute(IReadOnlyList<Recipe> recipes, IReadOnlyList<ItemRow> realmItems, string scope, MaterialPriceBasis basis, HistoryStore? store, DateTimeOffset now); }`

Rules: item rows are matched by plain item id only (`ItemKey` equals the id text). Unit price = the basis value when `> 0`, else null. `Incomplete` = any material with a null unit price or an unknown row. `Cost` is the sum of line totals, null when incomplete. Product value = `MarketValue` when `> 0`, else `RegionMarketValue` when `> 0`, else none; a recipe whose product has no value or no row is left out of `Results` and counted in `WithoutProductValue`. `Revenue = round(ProductCount x value x (1 - AuctionHouseCut))`; `Profit = Revenue - Cost`; `MarginPercent = Profit x 100 / Cost`; `SoldPerDay`, `Flags` and `ProfitPerDay` (profit x sold per day) come from `AnalysisEngine.Analyze` run once over the product rows. Incomplete recipes keep `Profit`, margin and profit per day null. Default order of `Results`: as given (sorting is the view model's job).

- [ ] **Step 1: Write the failing tests:** `Compute_CostValueProfitAndMargin` (hand-computed numbers); `Compute_ProductCountMultipliesRevenue`; `Compute_AppliesTheFivePercentCut_RoundedToWholeCopper`; `Compute_MaterialWithoutPrice_IsIncomplete_AndHasNoProfit`; `Compute_MaterialWithZeroPrice_IsIncomplete`; `Compute_MaterialRowMissing_IsIncomplete`; `Compute_UsesMarketValueBasisWhenAsked`; `Compute_ProductFallsBackToRegionValue`; `Compute_ProductWithoutValue_IsLeftOutAndCounted`; `Compute_VariantKeyRows_AreNotMatched` (a row keyed `i:123::i1` is not item 123); `Compute_ProfitPerDayUsesRegionSalesPerDay`; `Compute_ThinProductMarket_IsFlagged_AndIsHidden`; `Compute_MaterialLinesCarryNamesCountsAndTotals`.
- [ ] **Step 2: Run them.** Expected: compile failure.
- [ ] **Step 3: Implement** `CraftingEngine.Compute` and the record helpers per the rules above.
- [ ] **Step 4: Run the tests.** Expected: PASS.
- [ ] **Step 5: Commit** `feat(crafting): crafting engine`.

### Task 4: `CraftingViewModel` and wiring

**Files:**
- Create: `AnotherViewer.Core/ViewModels/CraftingViewModel.cs`
- Modify: `AnotherViewer.Core/ViewModels/MainViewModel.cs` (create `Crafting`, call it from `RefreshAnalysis()`, expose it, dispose it)
- Test: `AnotherViewer.Tests/CraftingViewModelTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 3 types; `SettingsManager.Current.RecipesCsvPath`; the `AnalysisViewModel` patterns (`_version` supersede check, `Debouncer`, `SortBy`, `IsBusy`, `Status`).
- Produces: `public sealed class CraftingViewModel : ObservableObject, IDisposable` with constructor `CraftingViewModel(SettingsManager settings, HistoryStore? store, ILogger? logger = null, Func<DateTimeOffset>? clock = null)` and members: `Task UpdateAsync(IReadOnlyList<ItemRow> realmItems, string? scope)`; `IReadOnlyList<CraftResult> Rows`; `CraftResult? SelectedRecipe` (settable); `string Status`; `bool IsBusy`; `bool HasRecipes`; filters `string SearchText`, `double MinSoldPerDay` (10), `bool OnlyProfitable` (true), `bool HideFlagged` (true), `bool HideIncomplete` (true), `MaterialPriceBasis PriceBasis` (MinBuyout), `ProfessionChoice SelectedProfession`, `IReadOnlyList<ProfessionChoice> ProfessionChoices`; `string? SortPath`, `bool SortDescending`, `bool SortBy(string path)` (paths: `Name`, `Profession`, `Cost`, `ProductValue`, `Profit`, `MarginPercent`, `ProfitPerDay`, `SoldPerDay`); `public sealed record ProfessionChoice(int? Id, string Name)` with `static ProfessionChoice All`.
- `MainViewModel` gains `public CraftingViewModel Crafting { get; }`, built with its existing `_settings` and `store`.

Behaviour: recipes are read from `RecipesCsvPath` on each `UpdateAsync` (small file, off the UI thread); no path, a missing file or no valid recipes sets `HasRecipes` false and `Status` to a hint ("No recipe data yet. Download it in Settings."); a read failure is logged and treated the same. Search matches (case-insensitive substring) the recipe name, product name or any material name, or an exact item id typed as digits. `OnlyProfitable` keeps complete recipes with `Profit > 0`; incomplete recipes (profit unknown) are shown only when `HideIncomplete` is off, and then regardless of `OnlyProfitable`. `MinSoldPerDay` drops recipes whose product `SoldPerDay` is below the value (null sold/day is dropped). `HideFlagged` drops `IsHidden`. Missing sort values always last. A newer `UpdateAsync` supersedes an older one. Selecting a recipe needs nothing else: the view binds `SelectedRecipe.Materials` for the breakdown.

- [ ] **Step 1: Write the failing tests** (build the file in a temp dir through `RecipeCsv.Write`, use `new SettingsManager(null)` and set `Current.RecipesCsvPath`): `NoRecipeFile_ShowsTheDownloadHint_AndNoRows`; `DamagedRecipeFile_KeepsTheGoodLines`; `UnreadableFile_IsHandled_NotThrown`; `Update_ComputesRowsForTheRealm`; `Search_MatchesRecipeProductAndMaterialNames_AndItemId`; `Filter_OnlyProfitable`; `Filter_MinSoldPerDay`; `Filter_HideFlagged`; `Filter_HideIncomplete_ShowsThemWhenOff`; `Filter_Profession`; `PriceBasis_ChangeRecomputes`; `SortBy_ProfitDescendingFirst_MissingLast_AndToggles`; `SortBy_UnknownPath_ReturnsFalse`; `Status_CountsRecipesPricedAndLeftOut`; `NewerUpdate_SupersedesAnOlderOne` (the stale result must not appear, same technique as the Analysis tests); `SelectedRecipe_IsClearedWhenItIsFilteredOut`; `MainViewModel_RefreshesCraftingWhenTheRealmChanges`.
- [ ] **Step 2: Run them.** Expected: compile failure.
- [ ] **Step 3: Implement** `CraftingViewModel` and wire it into `MainViewModel` (`RefreshAnalysis` calls `Crafting.UpdateAsync(realmItems, _selectedRealm)`; `Dispose` disposes it).
- [ ] **Step 4: Run the tests**, then the whole suite. Expected: PASS.
- [ ] **Step 5: Commit** `feat(crafting): crafting view model`.

### Task 5: The tab, the Settings button, docs

**Files:**
- Modify: `AnotherViewer.App/MainWindow.xaml` (a `TabItem Header="Crafting"` after Analysis), `AnotherViewer.App/SettingsDialog.xaml` and `.xaml.cs` (a "Download recipes..." button with confirmation and progress, mirroring `DownloadNames_Click`; the dialog also shows and edits `RecipesCsvPath`), `README.md`, `BACKLOG.md` (remove the crafting item)
- Test: `AnotherViewer.Tests` guard tests where a structure check is possible (for example the grid's bound columns exist as `CraftResult` members)

**Interfaces:**
- Consumes: `MainViewModel.Crafting`, `CraftingViewModel` (Task 4), `RecipesDownloader`, `ItemNamesDownloader.ResolveBuildVersion`, `PriceColumn`, `PriceText`, existing filter-bar and grid styles of the Analysis tab.

Layout: filter bar (Search, Profession, Material price, Min region sold/day, Only profitable, Hide flagged, Hide incomplete; label+box pairs grouped in `StackPanel`s so they wrap together); status line; grid (columns Recipe, Profession, Cost, Value, Profit, Margin, Profit/day, Sold/day, Flags; price columns use `local:PriceColumn` with the Analysis tab's width/MinWidth rules; profit and margin use `SignBrushConverter`; sortable via the same header-click handler pattern as the Analysis grid); the breakdown panel under the grid bound to `SelectedRecipe` (materials list with count, unit price, line total; then Cost, Product value, 5% cut, Profit; an "unpriced" note on missing prices). The tab shows the hint instead of an empty grid when `HasRecipes` is false.

- [ ] **Step 1: Add the XAML and the sort/selection plumbing** (no logic beyond forwarding to the view model).
- [ ] **Step 2: Add the Settings download button**: a Yes/No `MessageBox` naming the five tables, the destination and the build line (as the item-names one does), cancellable, with the progress text; on success set `RecipesCsvPath`.
- [ ] **Step 3: Build and run the whole suite.** Expected: build succeeds, all tests pass.
- [ ] **Step 4: Look at the real window** in dark and light themes: open the Crafting tab with no recipe file (hint shows), download the recipes through Settings, check the ranked list, the search, a recipe's breakdown, and spot-check the product quantity of a few well-known recipes (ammunition, a multi-output recipe) against the game; if a group is wrong, adjust `RecipesConverter` only. Back up and restore `%APPDATA%\TsmViewer\settings.json` around the check (the dialog saves it).
- [ ] **Step 5: Update README** (a Crafting section: what it shows, how to download, the price basis, the limits) and remove the backlog item.
- [ ] **Step 6: Commit** `feat(crafting): the Crafting tab and recipe download`.
