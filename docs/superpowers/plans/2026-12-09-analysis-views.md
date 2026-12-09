# Analysis Views Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Named "views" on the Analysis tab: one dropdown applies filters, sort and visible columns together; users save their own views; built-in examples ship; the last view is restored at launch.

**Architecture:** Pure logic (view record, column catalog, built-ins, validation/sanitising) and the view-model behaviour live in `TsmViewer.Core` and are unit-tested without WPF. Persistence goes through a small `IAnalysisViewStore` (settings.json in production, in-memory in tests). The WPF layer only maps column ids to `DataGridColumn.Visibility`, draws the controls and the name prompt.

**Tech Stack:** net11.0 / net11.0-windows, WPF, CommunityToolkit.Mvvm, System.Text.Json, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-09-analysis-views-design.md`

**Setup (before Task 1):** continue on branch `design/analysis-views` (the spec is already committed there; do not rename it). Run tests with `dotnet test TsmViewer.Tests` (never `dotnet test TsmViewer.sln`: it exits 0 without running tests). Check the app starts with `dotnet build TsmViewer.sln` and a 12 s `dotnet run --project TsmViewer.App --no-build`, then look for `Unhandled`/`Error` in `%APPDATA%\TsmViewer\logs\tsmviewer-<yyyyMMdd>.log`.

## Global Constraints

- Not in scope: several Analysis tabs, column reordering/resizing, search text/realm/selection inside a view, views for the Items tab, importing/exporting/sharing views.
- Names: 1 to 40 characters after trimming, unique ignoring case among user views, never equal (ignoring case) to a built-in name.
- `Name` is never hideable; unknown column ids, unknown sort ids and unknown classes are ignored/fall back, never throw.
- A damaged `settings.json` entry must not reset or break the other settings (a bad view is skipped on its own).
- `Settings` gains `AnalysisViews` and `LastAnalysisView`; old settings files without them keep working.
- Existing 255 tests keep passing; every task ships xUnit tests in the existing style (the view-model tests use `FakeDialogs` from `ViewModelTests.cs`).
- Persistence failures are ignored like all settings writes; views still work for the session.

## Review Focus

1. **Old or damaged `settings.json`.** No view fields; `null` entries; entries with wrong types, blank or duplicate names, unknown columns, a built-in's name. The viewer starts, the other settings are untouched, bad views are skipped. (Task 2)
2. **Restoring a view at launch before data is loaded.** A saved class filter cannot be resolved until the analysis has run; it must survive until then and not flag the view as "modified" once resolved. A class that is absent from the data falls back to "All classes" without showing "modified". (Task 3)
3. **Name edge cases.** `"  Quick FLIPS "`, an empty string, 41 characters, a built-in's name in another case, overwriting one's own view (asks first), cancelling the prompt. (Tasks 1, 3)
4. **Sort and columns interplay.** A view that hides the column it is sorted by still sorts; a view with a sort id that no longer exists falls back to Flip Profit descending; hiding every hideable column leaves Name. (Tasks 1, 3)
5. **Deleting the selected view that is also the last-used one** applies Default and stores Default as last-used; deleting is impossible for built-ins. (Task 3)

---

### Task 1: View model, column catalog, built-ins, validation

**Files:**
- Create: `TsmViewer.Core/ViewModels/AnalysisView.cs` (record `AnalysisView`, record `AnalysisColumn`, static `AnalysisColumns`, static `AnalysisViews`)
- Test: `TsmViewer.Tests/AnalysisViewsTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record AnalysisView(string Name, double MinSoldPerDay, double MinMarketGold, bool OnlyProfitable, bool HideFlagged, int? ClassId, string SortPath, bool SortDescending, IReadOnlyList<string> HiddenColumns)` with `bool SameSetup(AnalysisView other)` (every field except `Name`; `HiddenColumns` compared as a set).
  - `public sealed record AnalysisColumn(string Id, string Header)`; `public static class AnalysisColumns { IReadOnlyList<AnalysisColumn> All; bool IsKnown(string id); }`. Ids are exactly the Analysis grid's sort paths (`MinBuyout, MarketValue, DealPercent, FlipProfit, ProfitPerDay, FlipMarginPercent, RegionGapPercent, NumAuctions, SoldPerDay, SaleRate, Change24h, Change7d, Volatility, ZScore, Trend`) plus `Flags`; headers are the grid's headers (`Min Buyout, Market Value, Deal %, Flip Profit, Profit/day, Margin %, Vs Region %, Auctions, Sold/Day, Sale Rate, 24h %, 7d %, Volatility, z-score, Trend/day, Flags`). `Name` is not in the list.
  - `public static class AnalysisViews { const string DefaultName = "Default"; const int MaxNameLength = 40; IReadOnlyList<AnalysisView> BuiltIn; AnalysisView Default; bool IsBuiltIn(string name); bool ValidateName(string? raw, IEnumerable<AnalysisView> userViews, out string cleaned, out string? error); AnalysisView? Sanitize(AnalysisView? view); IReadOnlyList<AnalysisView> SanitizeAll(IEnumerable<AnalysisView?> views); }`.

- [ ] **Step 1: Write the failing tests** in `AnalysisViewsTests.cs`: `BuiltIn_ContainsDefaultQuickFlipsHighVolumeAndDips_InThatOrder` (names; `Default` is `BuiltIn[0]`, `SortPath "FlipProfit"`, `MinSoldPerDay 10`, `MinMarketGold 1`, `OnlyProfitable`, `HideFlagged`, nothing hidden); `BuiltIn_AllValid` (every built-in survives `Sanitize` unchanged: known sort path, only known hidden ids); `Dips_SortsZScoreAscending`; `SameSetup_IgnoresNameAndHiddenOrder`; `ValidateName_Trims_AndRejectsEmptyTooLongAndBuiltInsIgnoringCase` (`"  Quick FLIPS "` rejected as built-in, `"   "` rejected, 41 chars rejected, 40 chars accepted, `"  Mine "` accepted as `"Mine"`); `ValidateName_AllowsAnExistingUserNameSoTheCallerCanOfferOverwrite` (returns true; uniqueness is the caller's decision); `Sanitize_DropsUnknownColumns_FallsBackOnUnknownSort_ClampsNegatives` (hidden `["Nope","Flags","Name"]` becomes `["Flags"]`; sort `"Gone"` becomes `FlipProfit` descending; `MinSoldPerDay -5` becomes 0); `Sanitize_NullOrBadName_ReturnsNull`; `SanitizeAll_DropsNullsDuplicatesAndBuiltInNames_KeepingTheFirst`.
- [ ] **Step 2: Run** `dotnet test TsmViewer.Tests --nologo -v q`. Expected: compile errors (`AnalysisView` does not exist).
- [ ] **Step 3: Implement** the types above in `AnalysisView.cs`. Built-ins as in the spec: `Default` (10, 1, profitable, hide flagged, FlipProfit desc, none hidden); `Quick flips` (30, 1, profitable, hide flagged, ProfitPerDay desc, hidden `Change24h, Change7d, Volatility, ZScore, Trend`); `High volume` (100, 0, not profitable-only, hide flagged, SoldPerDay desc, none hidden); `Dips` (5, 1, not profitable-only, hide flagged, ZScore ascending, none hidden). `Sanitize` trims the name, validates it with `ValidateName` rules (built-in names are rejected only by `SanitizeAll`/`ValidateName`, not by `Sanitize` itself, so the built-ins themselves pass), clamps numbers to >= 0, drops unknown/duplicate hidden ids, and replaces an unknown sort path by `FlipProfit` descending (a valid sort path is any id of `AnalysisColumns` except `Flags`, or `Name`, or `ItemKey`).
- [ ] **Step 4: Run** the tests. Expected: all pass (255 + the new ones).
- [ ] **Step 5: Commit**: `git add TsmViewer.Core TsmViewer.Tests && git commit -m "feat(views): analysis view model, column catalog, built-ins and validation"`.

---

### Task 2: Persistence in settings.json

**Files:**
- Modify: `TsmViewer.Core/SettingsManager.cs` (class `Settings`: add `List<System.Text.Json.JsonElement> AnalysisViews { get; set; } = new();` and `string LastAnalysisView { get; set; } = string.Empty;`)
- Create: `TsmViewer.Core/ViewModels/IAnalysisViewStore.cs` (interface, record `AnalysisViewState`, `SettingsAnalysisViewStore`, `MemoryAnalysisViewStore`)
- Test: `TsmViewer.Tests/AnalysisViewStoreTests.cs`

**Interfaces:**
- Consumes: `AnalysisViews.SanitizeAll`, `AnalysisViews.IsBuiltIn` (Task 1).
- Produces: `public sealed record AnalysisViewState(IReadOnlyList<AnalysisView> UserViews, string? LastView)`; `public interface IAnalysisViewStore { AnalysisViewState Load(); void Save(AnalysisViewState state); }`; `public sealed class SettingsAnalysisViewStore : IAnalysisViewStore` (reads/writes `SettingsManager.CurrentSettings`, `Save` calls `SettingsManager.SaveSettings()`; a constructor taking a `Settings` plus an `Action` for the save, used by tests); `public sealed class MemoryAnalysisViewStore : IAnalysisViewStore` (public `State` property, counts `SaveCalls`).

Views are stored as `JsonElement`s so one malformed entry cannot make `JsonSerializer.Deserialize<Settings>` fail for the whole file (which resets every setting).

- [ ] **Step 1: Write the failing tests**: `Settings_FromAnOldFileWithoutViewFields_HasNoViews` (deserialise `{"TsmAppDataPath":"x"}`: path kept, views empty, last empty); `RoundTrip_KeepsUserViewsAndLastView` (save two views through `SettingsAnalysisViewStore(settings, () => saved++)`, serialise `settings` to JSON, deserialise, new store `Load()` returns the same views by value including hidden columns and a null class); `Load_SkipsBadEntriesAlone` (JSON array with: a valid view, `null`, a string, an object with `Name` a number, a view named `"default"`, a duplicate of the valid one in other case, a view with hidden `["Nope"]`: result is the valid view plus the sanitised one, other `Settings` properties intact); `Load_BlankLastView_IsNull`; `Save_CallsTheSaveAction`; `MemoryStore_RoundTrips`.
- [ ] **Step 2: Run** the tests. Expected: compile errors.
- [ ] **Step 3: Implement** the settings properties, the interface and both stores. `Load` parses each element with `JsonSerializer.Deserialize<AnalysisView>` inside its own try/catch, then `AnalysisViews.SanitizeAll`; `Save` writes `JsonSerializer.SerializeToElement(view)` per view and `LastAnalysisView = state.LastView ?? ""`.
- [ ] **Step 4: Run** the tests. Expected: all pass.
- [ ] **Step 5: Commit**: `feat(views): persist analysis views in settings.json`.

---

### Task 3: View behaviour in `AnalysisViewModel` and the name prompt

**Files:**
- Modify: `TsmViewer.Core/ViewModels/AnalysisViewModel.cs`, `TsmViewer.Core/ViewModels/MainViewModel.cs` (pass `viewStore` and `dialogs` to `new AnalysisViewModel(...)`; new optional constructor parameter `IAnalysisViewStore? analysisViewStore = null` at the end, default `new SettingsAnalysisViewStore()`), `TsmViewer.Core/ViewModels/IUserDialogs.cs`, `TsmViewer.App/WpfUserDialogs.cs`, `TsmViewer.Tests/ViewModelTests.cs` (`FakeDialogs`)
- Test: `TsmViewer.Tests/AnalysisViewModelViewsTests.cs`

**Interfaces:**
- Consumes: everything from Tasks 1 and 2.
- Produces on `AnalysisViewModel` (constructor becomes `(HistoryStore? store, ILogger? logger = null, Func<DateTimeOffset>? clock = null, IAnalysisViewStore? viewStore = null, IUserDialogs? dialogs = null)`; with no view store it uses a `MemoryAnalysisViewStore`):
  - `IReadOnlyList<AnalysisView> Views` (built-ins then user views), `AnalysisView SelectedView { get; set; }` (setting applies the view and stores it as last-used), `bool IsModified`, `bool CanDeleteView`.
  - `IReadOnlyList<ColumnChoice> ColumnChoices` where `public sealed class ColumnChoice : ObservableObject { string Id; string Header; bool IsVisible { get; set; } }`; `IReadOnlySet<string> HiddenColumns`; `event EventHandler? ColumnsChanged`.
  - `IRelayCommand SaveViewAsCommand`, `IRelayCommand DeleteViewCommand`.
  - `AnalysisView CurrentSetup(string name)`.
  - On `IUserDialogs`: `string? PromptText(string prompt, string title, string initial);` (null = cancelled). `FakeDialogs` gets `string? PromptAnswer` and `List<string> Prompts`.

Behaviour (the signatures and tests decide the rest): applying a view sets the six filter/sort fields and hidden columns, then runs `ApplyFilter` once and raises the usual property changes; `IsModified` is `!CurrentSetup.SameSetup(SelectedView)`; it is recomputed whenever a filter, the sort or a column changes; sorting by header click while on a view marks it modified. A view's class id that is not among the current `ClassChoices` stays pending while only "All classes" is loaded (no data yet) and falls back to "All classes" once real choices exist; `IsModified` ignores the class when the view's class is unavailable. At construction: load the store, build `Views`, select the last-used name or `Default`, apply it without writing the store.

- [ ] **Step 1: Write the failing tests** (`AnalysisViewModelViewsTests`, using `new AnalysisViewModel(null, null, null, store, dialogs)` with `MemoryAnalysisViewStore` and `FakeDialogs`):
  - Startup: `StartsOnDefault_WhenNothingStored`; `StartsOnTheStoredLastView_WhenItExists`; `StartsOnDefault_WhenTheLastViewIsGone`; `Construction_DoesNotWriteTheStore`.
  - Applying: `SelectingAView_AppliesFiltersSortAndHiddenColumns` (Quick flips: `MinSoldPerDay 30`, `SortPath "ProfitPerDay"` descending, `HiddenColumns` contains `ZScore`, `ColumnChoices` for `ZScore` not visible; `ColumnsChanged` raised); `SelectingAView_FiltersTheRowsOnce` (count `Rows` property-change notifications of one selection: at most one); `SelectingAView_StoresItAsLastUsed`.
  - Modified: `NothingChanged_IsNotModified`; `ChangingAFilter_Sort_OrAColumn_MarksModified`; `ChangingItBack_ClearsModified`.
  - Columns: `HidingAColumn_UpdatesHiddenColumnsAndRaisesColumnsChanged`; `HidingTheSortedColumn_StillSorts`; `NameIsNotAColumnChoice`; `EveryHideableColumnHidden_IsFine`.
  - Class: `ViewClass_ResolvedAfterTheDataLoads` (a stored user view with `ClassId 2`: before `UpdateAsync` `SelectedClass.Id == 2` and not modified; after `UpdateAsync` with items of class 2 the choice is selected); `ViewClassAbsentFromTheData_FallsBackToAll_AndIsNotModified`.
  - Save as: `SaveAs_StoresTheCurrentSetupUnderTheTypedName_AndSelectsIt` (name `"  Mine "` becomes `"Mine"`; store `UserViews` has it; `Views` ends with it; last-used `"Mine"`); `SaveAs_PromptDefaultsToTheSelectedUserViewsName_ElseEmpty`; `SaveAs_Cancelled_ChangesNothing`; `SaveAs_BuiltInName_ShowsAWarning_AndSavesNothing`; `SaveAs_EmptyOrTooLongName_ShowsAWarning`; `SaveAs_ExistingUserName_AsksBeforeOverwriting` (confirm no: unchanged; confirm yes: replaced, still one entry).
  - Delete: `Delete_IsOnlyForUserViews` (`CanDeleteView` false on a built-in); `Delete_RemovesTheView_AppliesDefault_AndStoresDefaultAsLastUsed` (including when it was the stored last-used view).
- [ ] **Step 2: Run** the tests. Expected: compile errors (`PromptText`, `SelectedView`, ... missing).
- [ ] **Step 3: Implement** `IUserDialogs.PromptText`, the `FakeDialogs` members, and the real WPF prompt in `WpfUserDialogs` (a small modal `Window` built in code like `ChooseFile`: label, `TextBox` preselected, OK/Cancel, `Owner` the main window, returns the text or null) and the `AnalysisViewModel` behaviour described above; thread `viewStore` and `dialogs` from `MainViewModel`.
- [ ] **Step 4: Run** the tests (`dotnet test TsmViewer.Tests --nologo -v q`) and `dotnet build TsmViewer.sln --nologo -v q`. Expected: all pass, build succeeds with no new warnings.
- [ ] **Step 5: Commit**: `feat(views): apply, save, delete and restore analysis views`.

---

### Task 4: UI, README and backlog

**Files:**
- Modify: `TsmViewer.App/MainWindow.xaml` (Analysis filter bar), `TsmViewer.App/MainWindow.xaml.cs`, `TsmViewer.App/MainWindow.xaml` `Window.Resources` if a style is needed, `README.md`, `BACKLOG.md`

**Interfaces:**
- Consumes: `Analysis.Views`, `Analysis.SelectedView`, `Analysis.IsModified`, `Analysis.CanDeleteView`, `Analysis.SaveViewAsCommand`, `Analysis.DeleteViewCommand`, `Analysis.ColumnChoices`, `Analysis.HiddenColumns`, `Analysis.ColumnsChanged` (Task 3).

- [ ] **Step 1: Controls** at the start of the Analysis filter `WrapPanel`: label "View:", a `ComboBox` (`ItemsSource="{Binding Analysis.Views}"`, `DisplayMemberPath="Name"`, `SelectedItem="{Binding Analysis.SelectedView}"`, width about 150), a small "modified" `TextBlock` shown while `Analysis.IsModified` (use the existing `BoolToVisibility`), buttons "Save as..." and "Delete" (`IsEnabled="{Binding Analysis.CanDeleteView}"`), and a **Columns** `Menu`/`MenuItem` (`Header="Columns ▾"`, `ItemsSource="{Binding Analysis.ColumnChoices}"`, item container style with `IsCheckable="True"`, `StaysOpenOnClick="True"`, `IsChecked="{Binding IsVisible, Mode=TwoWay}"`, `Header="{Binding Header}"`).
- [ ] **Step 2: Column visibility** in `MainWindow.xaml.cs`: `ApplyAnalysisColumnVisibility()` sets, for each `AnalysisGrid.Columns` entry, `Visibility` to `Collapsed` when its id is in `_vm.Analysis.HiddenColumns` (id = `SortMemberPath`, or `"Flags"` for the column whose header is `Flags`; the `Name` column is never collapsed). Call it once after `InitializeComponent`/`DataContext` is set and on `_vm.Analysis.ColumnsChanged`.
- [ ] **Step 3: Docs.** README: a short "Analysis views" section (what a view holds, the built-ins, Save as/Delete/Columns, stored in `settings.json`). `BACKLOG.md`: remove "Column chooser, saved filters and presets ...".
- [ ] **Step 4: Verify.** `dotnet build TsmViewer.sln --nologo -v q` succeeds; `dotnet test TsmViewer.Tests --nologo -v q` all pass; smoke-launch for 12 s and confirm no `Unhandled`/`Error` lines in the viewer log. State plainly in the final message that the controls were not clicked through.
- [ ] **Step 5: Commit**: `feat(views): view dropdown, columns menu, README`.
